import SwiftUI

/// Settings › My voice: whose requests count, reading a few sentences aloud so their voices are known, and trying it out.
struct VoiceCheckSettings: View {
    @EnvironmentObject var settings: AppSettings
    @ObservedObject private var check = VoiceCheck.shared
    @State private var listening: Task<Void, Never>?
    @State private var step: Step?
    @State private var newName = ""
    @State private var result: (text: String, icon: String)?

    private enum Step: Equatable { case reading(Int), learning, trying }
    private enum Who { case everyone, me, people }

    static let sentences = ["The morning train was late again, so we walked along the river.", "Please bring three warm jackets and a bottle of water.",
                            "Could you tell me which bus goes to the museum?", "Fresh bread, green apples and a little cheese would be perfect."]

    var body: some View {
        Form {
            Section {
                Picker("Listen to", selection: who) {
                    Text("Everyone").tag(Who.everyone)
                    Text("Only me").tag(Who.me)
                    Text("People I add").tag(Who.people)
                }
                .pickerStyle(.segmented)
                switch who.wrappedValue {
                case .everyone: note("Anyone in the room can ask for something.")
                case .me: note("Leaves out what other people say, even while you talk. “Stop” still works for everyone.")
                case .people: note("Also listens to the people you add, and knows who says what. Everyone else is left out, but “stop” still works for them.")
                }
                if settings.onlyMyVoice { status }
            }
            if settings.onlyMyVoice, check.state == .ready {
                Section("Voices") {
                    if listening != nil { reading } else { voices }
                    if let result { Label(result.text, systemImage: result.icon).fixedSize(horizontal: false, vertical: true) }
                }
            }
            UnlockSettings()
        }
        .formStyle(.grouped)
        .onAppear { if settings.onlyMyVoice { Task { await check.load() } } }
        .onDisappear { listening?.cancel() }
    }

    private var who: Binding<Who> {
        Binding { !settings.onlyMyVoice ? .everyone : settings.alsoGuests ? .people : .me } set: { new in
            (settings.onlyMyVoice, settings.alsoGuests, result) = (new != .everyone, new == .people, nil)
            listening?.cancel()
            if new != .everyone { Task { await check.load() } }
        }
    }

    private func note(_ text: String) -> some View { Text(text).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }

    @ViewBuilder private var status: some View {
        switch check.state {
        case .ready: if !check.isOn { note("Record your voice to start. Until then \(AppName.current) listens to everyone.") }
        case .failed:
            HStack {
                note("Couldn't get ready, so \(AppName.current) listens to everyone.")
                Spacer()
                Button("Try again") { Task { await check.load() } }
            }
        case .idle, .loading:
            HStack { ProgressView().controlSize(.small); note("Getting ready…") }
        }
    }

    // MARK: Whose voices are known

    @ViewBuilder private var voices: some View {
        row(for: nil)
        if settings.alsoGuests {
            ForEach(check.guests, id: \.self) { row(for: $0) }
            HStack {
                TextField("Add a person", text: $newName, prompt: Text("Name")).onSubmit(addPerson)
                Button("Record", action: addPerson).disabled(VoiceCheck.name(from: newName) == nil)
            }
        }
        HStack {
            note("Takes about 20 seconds of reading aloud, once for each microphone you use. The voice stays on this Mac, with three seconds of its sound. A recording, an AI copy or a very similar voice can still get through.")
            if check.isOn { Spacer(); Button("Try it") { listen(tryIt) } }
        }
    }

    private func row(for guest: String?) -> some View {
        let known = check.profiles.filter { $0.guest == guest }, name = guest ?? "You"
        return LabeledContent {
            Button(known.isEmpty ? "Record" : "Record again") { record(guest) }
            if !known.isEmpty {
                Button("Delete", systemImage: "trash", role: .destructive) { delete(guest) }
                    .labelStyle(.iconOnly).help("Delete this voice").accessibilityLabel("Delete the voice of \(name)")
            }
        } label: {
            Text(name)
            if !known.isEmpty {
                Text(known.map(\.microphone).joined(separator: ", "))
                if known.allSatisfy({ $0.sample == nil }) { Text("Record again, so \(guest ?? "you") can be heard while others talk.").foregroundStyle(Brand.ember) }
            }
        }
    }

    private func addPerson() {
        guard let name = VoiceCheck.name(from: newName) else { return }
        newName = ""
        record(name)
    }

    @ViewBuilder private var reading: some View {
        switch step {
        case .reading(let n):
            ProgressView(value: Double(n), total: Double(Self.sentences.count)) { Text("Read this aloud, then pause (\(n + 1) of \(Self.sentences.count))").font(.caption) }
            Text(Self.sentences[n]).font(.title3).fixedSize(horizontal: false, vertical: true)
        case .learning: Text("Getting to know the voice…")
        case .trying, nil: Text("Say anything for a few seconds, then pause.")
        }
        HStack {
            if step == .learning { ProgressView().controlSize(.small) } else {
                Image(systemName: "waveform").symbolEffect(.variableColor.iterative).foregroundStyle(Brand.coral).accessibilityLabel("Listening")
            }
            Spacer()
            Button("Cancel") { listening?.cancel() }
        }
    }

    // MARK: Listening

    private func record(_ guest: String?) {
        listen {
            var heard: [[Float]] = []
            for i in Self.sentences.indices {
                step = .reading(i)
                heard.append(try await VoiceCheck.nextSentence(from: Voice.shared.tap))
            }
            step = .learning
            try await check.learn(heard, microphone: check.microphone ?? "this microphone", guest: guest)
            result = ("Done. \(AppName.current) now knows \(guest.map { "\($0)'s" } ?? "your") voice.", "checkmark.circle")
        }
    }

    private func tryIt() async throws {
        step = .trying
        result = switch await OwnWords(check).listen(to: try await VoiceCheck.nextSentence(from: Voice.shared.tap)).who {
        case .owner: ("That's you.", "checkmark.circle")
        case .guest(let name): ("That's \(name).", "checkmark.circle")
        case .several(let people): ("That's \(people.map { $0 ?? "you" }.formatted(.list(type: .and))).", "checkmark.circle")
        case .unsure, .someoneElse: ("That didn't sound like \(settings.alsoGuests && !check.guests.isEmpty ? "anyone I know" : "you"). If it should, record that voice again with this microphone.", "person.fill.xmark")
        case .off: ("Something went wrong. Please try again.", "exclamationmark.triangle")
        }
    }

    /// Borrows the microphone from requests and waking by name, and gives it back.
    private func listen(_ use: @escaping () async throws -> Void) {
        guard listening == nil else { return }
        (result, step) = (nil, nil)
        listening = Task {
            defer { listening = nil }
            guard await Voice.requestAuthorization() else {
                result = ("\(AppName.current) needs Microphone access in System Settings › Privacy & Security.", "mic.slash")
                return
            }
            Voice.shared.stop()
            defer { if !Session.shared.micOn { Voice.shared.stop() } }
            do {
                try Voice.shared.openMicrophone()
                Voice.shared.tap.onVoice = nil
                try await use()
            } catch is CancellationError {} catch {
                result = ((error as? ToolError)?.message ?? error.localizedDescription, "exclamationmark.triangle")
            }
        }
    }

    private func delete(_ guest: String?) {
        do { try check.save(check.profiles.filter { $0.guest != guest }); result = nil } catch { result = ("Couldn't delete it: \(error.localizedDescription)", "exclamationmark.triangle") }
    }
}

extension VoiceCheck {
    /// It goes in front of what they say, so it has to be one short line that can't be taken for somebody else's.
    nonisolated static func name(from typed: String) -> String? {
        let name = String(typed.filter { $0.isLetter || $0.isNumber || " -'’.".contains($0) }.trimmingCharacters(in: .whitespaces).prefix(30))
        return name.isEmpty || ["me", "you"].contains(name.lowercased()) ? nil : name
    }

    /// The next thing said for a second and a half or more, once there is a pause. Gives way when the user starts a request instead.
    static func nextSentence(from tap: AudioTap, giveUpAfter limit: TimeInterval = 20) async throws -> [Float] {
        _ = tap.takeSamples()
        let began = Date()
        while Date().timeIntervalSince(began) < limit {
            try await Task.sleep(for: .milliseconds(100))
            if Session.shared.micOn { throw CancellationError() }
            guard tap.lastLoud > began, tap.quietTime > 0.7 else { continue }
            let said = tap.samplesSoFar()
            if Double(stretches(in: said).reduce(0) { $0 + $1.count }) >= 1.5 * Dictation.sampleRate { return said }
        }
        throw ToolError.failed("I couldn't hear a whole sentence. Check the microphone in System Settings › Sound, then try again.")
    }
}
