import AVFoundation

/// Reads replies aloud with Kokoro, or one of the Mac's own voices. Nothing leaves the computer.
@MainActor
final class Speaker: NSObject, AVSpeechSynthesizerDelegate {
    static let shared = Speaker()
    private static let echoTail: Duration = .milliseconds(250)   // the room keeps sounding briefly after speech ends
    nonisolated static let deviceSettles: Duration = .milliseconds(300)   // a new sound device isn't usable at once

    private let synthesizer = AVSpeechSynthesizer()
    private var playback: Task<Void, Never>?
    private var script: Script?
    private var onSaid: ((ObjectIdentifier) -> Void)?
    var isSpeaking: Bool { playback != nil }

    override private init() {
        super.init()
        synthesizer.delegate = self
    }

    /// `here` is for the Mac itself, even if a phone asked last.
    func say(_ text: String?, here: Bool = false, language: Language? = nil) {
        if !here, PhoneLink.shared.origin != nil { return PhoneLink.shared.say(text) }
        guard maySpeak, let text = text?.plainText, !text.isEmpty else { return }
        read(Script(text), in: language ?? Language.of(text))
    }

    private var maySpeak: Bool {
        AppSettings.shared.speakReplies && !Away.isUserGone() && !(Session.shared.micOn && !Session.shared.input.isEmpty)   // never talk over the user
    }

    /// Starts on a reply that is still being written. Add the rest to what this returns, then `finish` it. Nil if nobody is to hear it now.
    func begin(_ text: String) -> Script? {
        if PhoneLink.shared.origin != nil { return PhoneLink.shared.begin(text.plainText) }
        let text = text.plainText
        guard maySpeak, !text.isEmpty else { return nil }
        let script = Script()
        script.add(text)
        read(script, in: Language.of(text))
        script.onMore = { [weak script] in if let script { Voice.shared.replyGoesOn(script.text) } }
        return script
    }

    func isReading(_ script: Script) -> Bool { self.script === script }

    func finish(_ script: Script, with rest: String, whole: String) {
        script.add(rest.plainText)
        script.end()
        PhoneLink.shared.replyIsWhole(whole.plainText, script)
    }

    private func read(_ script: Script, in language: Language) {
        stop()
        self.script = script
        guard language == .en, let voice = NaturalVoice.id(chosen: AppSettings.shared.voiceID), NaturalVoice.shared.state == .ready else { return readWithMacVoice(script, in: language) }
        Voice.shared.setMuted(true, saying: script.text)
        playback = Task {
            do {
                try await NaturalVoice.shared.play(script, voice: voice)
                try await Task.sleep(for: Self.echoTail)
                await Voice.shared.heardOut()
            } catch {
                guard !Task.isCancelled else { return }
                NSLog("Aurafall voice: Kokoro failed, using the Mac's voice: \(error)")
                return readWithMacVoice(script, in: language)
            }
            guard !Task.isCancelled else { return }   // stopped, or a newer reply is playing
            playback = nil
            Voice.shared.setMuted(false)
        }
    }

    private func readWithMacVoice(_ script: Script, in language: Language) {
        Voice.shared.setMuted(true)   // shortcut: its sound isn't known here, so it can't be talked over. Play it through `NaturalVoice` if people use these voices.
        let voice = (language.isChinese ? ChineseVoice.macVoice : nil) ?? Self.voice(chosen: AppSettings.shared.voiceID)   // an English voice can't read Chinese
        let (said, tell) = AsyncStream<ObjectIdentifier>.makeStream()
        onSaid = { tell.yield($0) }
        playback = Task {
            var left: [AVSpeechUtterance] = [], count = 0
            while let text = await script.part(count) {
                guard !Task.isCancelled else { return }
                let utterance = AVSpeechUtterance(string: text)
                utterance.voice = voice
                left.append(utterance)
                synthesizer.speak(utterance)   // right after the one before
                count += 1
            }
            for await id in said {
                left.removeAll { ObjectIdentifier($0) == id }
                if left.isEmpty { break }
            }
            try? await Task.sleep(for: Self.echoTail)
            guard !Task.isCancelled else { return }   // stopped, or a newer reply is playing
            playback = nil
            Voice.shared.setMuted(false)
        }
    }

    func stop() {
        guard isSpeaking else { return }
        playback?.cancel()
        playback = nil
        script?.end()   // or the reading would wait for more
        script = nil
        synthesizer.stopSpeaking(at: .immediate)
        Voice.shared.setMuted(false)
    }

    /// Gets the chosen voice ready; otherwise the first reply starts late.
    func warmUp() {
        guard AppSettings.shared.speakReplies else { return }
        if NaturalVoice.id(chosen: AppSettings.shared.voiceID) != nil { Task { await NaturalVoice.shared.load() } }
        let utterance = AVSpeechUtterance(string: "Ready")
        utterance.voice = Self.voice(chosen: AppSettings.shared.voiceID)
        synthesizer.write(utterance) { _ in }
    }

    nonisolated func speechSynthesizer(_ synthesizer: AVSpeechSynthesizer, didFinish utterance: AVSpeechUtterance) {
        let finished = ObjectIdentifier(utterance)
        Task { @MainActor in self.onSaid?(finished) }
    }

    // MARK: Voices

    /// English voices apps may use, best first. macOS also lists Siri voices but won't load them, hence the check.
    static func voices() -> [AVSpeechSynthesisVoice] {
        AVSpeechSynthesisVoice.speechVoices()
            .filter { $0.language.hasPrefix("en") && !$0.voiceTraits.contains(.isNoveltyVoice) && AVSpeechSynthesisVoice(identifier: $0.identifier) != nil }
            .sorted { rank($0.quality, $0.language, $0.name) > rank($1.quality, $1.language, $1.name) }
    }

    /// Quality first, then US English, then Samantha, the clearest of the basic voices.
    nonisolated static func rank(_ quality: AVSpeechSynthesisVoiceQuality, _ language: String, _ name: String) -> Int {
        quality.rawValue * 4 + (language == "en-US" ? 2 : 0) + (name == "Samantha" ? 1 : 0)
    }

    static func voice(chosen id: String) -> AVSpeechSynthesisVoice? {
        (id.isEmpty ? nil : AVSpeechSynthesisVoice(identifier: id)) ?? voices().first
    }

    static func label(_ voice: AVSpeechSynthesisVoice) -> String {
        let quality = switch voice.quality { case .premium: ", premium"; case .enhanced: ", enhanced"; default: "" }
        return "\(voice.name) (\(voice.language)\(quality))"
    }
}
