import SwiftUI

/// Settings › Tasks: what is waiting for its time or its condition, and what came of the rest.
struct TaskSettings: View {
    @ObservedObject var scheduler = TaskScheduler.shared
    @State private var draft: TaskDraft?
    @State private var problem: String?

    var body: some View {
        let waiting = scheduler.waiting, over = scheduler.tasks.filter(\.state.isOver).reversed()
        Form {
            Section {
                HStack {
                    if let problem { Text(problem).font(.caption).foregroundStyle(.red) } else if waiting.isEmpty { Text("Nothing is waiting.").foregroundStyle(.secondary) } else { Text("\(waiting.count) waiting") }
                    Spacer()
                    Button("New task") { draft = TaskDraft() }.buttonStyle(.glassProminent)
                }
                .controlSize(.large)
                if let why = scheduler.letsSleep, waiting.contains(where: \.keepsAwake) { Hint("Your Mac may sleep now, because \(why).", icon: "exclamationmark.triangle") }
            } footer: {
                Hint("Done once, at a set time or when something happens. Or say it: “When my GPT usage has reset, send Continue in my ChatGPT chat.”",
                     more: "It works from your phone too. If something is missing, \(AppName.current) asks, and nothing starts before you have said yes to all of it. You can also ask “what are you waiting for?” or say “give it another hour”.\n\nYour Mac has to be unlocked and \(AppName.current) open. With the lid closed, turn on Stay awake too.")
            }
            ForEach(waiting) { task in
                Section { TaskRow(task: task, scheduler: scheduler, edit: { edit(task) }, run: { run(task) }) }
            }
            if !over.isEmpty {
                Section("Finished") {
                    ForEach(Array(over)) { task in
                        HStack(alignment: .firstTextBaseline) {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(task.action).lineLimit(2)
                                Text([task.state.label, task.ended?.formatted(date: .abbreviated, time: .shortened), task.result].compactMap { $0 }.joined(separator: " · ")).font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer()
                            Button("Again…") { edit(task, asNew: true) }
                            Button { scheduler.remove(task.id) } label: { Image(systemName: "trash") }.help("Remove from this list").accessibilityLabel("Remove")
                        }
                        .buttonStyle(.borderless)
                    }
                }
            }
        }
        .settingsPage("Tasks")
        .sheet(item: $draft, onDismiss: { scheduler.editing = nil }) { draft in TaskEditor(draft: draft, scheduler: scheduler) { self.draft = nil } }
    }

    private func edit(_ task: ScheduledTask, asNew: Bool = false) {
        problem = nil
        if !asNew { scheduler.editing = task.id }   // no checks and no start until this is saved or closed
        draft = TaskDraft(task, asNew: asNew)
    }

    private func run(_ task: ScheduledTask) {
        do { try scheduler.runNow(task.id); problem = nil } catch { problem = (error as? ToolError)?.message ?? error.localizedDescription }
    }
}

extension ScheduledTask.State {
    var label: String {
        switch self {
        case .waiting: "Waiting"
        case .acting: "Running"
        case .following: "Running: an agent is still working"
        case .done: "Done"
        case .expired: "Expired"
        case .failed: "Didn't work"
        case .stopped: "Stopped"
        }
    }
}

private struct TaskRow: View {
    let task: ScheduledTask
    @ObservedObject var scheduler: TaskScheduler
    let edit: () -> Void, run: () -> Void

    var body: some View {
        LabeledContent("When") { Text(task.condition ?? task.at.map { ScheduledTask.clock($0) } ?? "Right away").multilineTextAlignment(.trailing) }
        LabeledContent("Then") {
            VStack(alignment: .trailing, spacing: 2) {
                Text(task.action)
                if let message = task.message { Text("Sends “\(message.text)” to “\(message.chat)” in \(message.app)").font(.caption) }
            }
            .multilineTextAlignment(.trailing)
        }
        if let every = task.every { LabeledContent("Check") { Text("every \(every == 1 ? "minute" : StayAwakeRequest.spoken(every, inChinese: false))\(task.place.map { ", in \($0.name)" } ?? "")") } }
        LabeledContent("Give up") { Text(ScheduledTask.clock(task.giveUp)) }
        HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text(scheduler.looking == task.id ? "Checking…" : task.state.label).fontWeight(.semibold).foregroundStyle(task.state == .waiting ? AnyShapeStyle(.primary) : AnyShapeStyle(Brand.coral))
                if task.state == .waiting, let last = task.lastLook {
                    Text("Last check \(ScheduledTask.clock(last)): \(task.problem ?? task.seen ?? "not yet")\(task.nextLook.map { ". Next \(ScheduledTask.clock($0))" } ?? "")").font(.caption).foregroundStyle(.secondary)
                }
            }
            Spacer()
            if task.state == .waiting {
                Button("Edit", action: edit)
                Button("Run now", action: run)
            }
            Button(task.state == .waiting ? "Cancel" : "Stop", role: .destructive) { scheduler.cancel(task.id) }
        }
        .controlSize(.small)
    }
}

/// What is being filled in. Nothing counts before Start or Save.
struct TaskDraft: Identifiable {
    enum Kind: Hashable { case condition, time }
    enum Where: Hashable { case usage, app, page, folder }

    let id = UUID()
    var old: ScheduledTask?
    var kind = Kind.condition, condition = "", at = Date() + 3600
    var action = "", every: Int?, giveUp: Date?
    var place = Where.app, placeText = "", reload = false
    var sends = false, message = "", messageApp = "", chat = ""
    var keepsAwake = true

    init() {}
    init(_ task: ScheduledTask, asNew: Bool) {
        old = asNew ? nil : task
        (action, every, keepsAwake) = (task.action, task.every, task.keepsAwake)
        giveUp = task.giveUp > Date() ? task.giveUp : nil
        if let date = task.at { (kind, at) = (.time, max(date, Date() + 60)) } else if task.trigger == .now { (kind, at) = (.time, Date() + 60) } else { condition = task.condition ?? "" }
        switch task.place {
        case .usage: place = .usage
        case .app(let name): (place, placeText) = (.app, name)
        case .page(let url, let reload): (place, placeText, self.reload) = (.page, url, reload)
        case .folder(let path): (place, placeText) = (.folder, path)
        case nil: break
        }
        if let sent = task.message { (sends, message, messageApp, chat) = (true, sent.text, sent.app, sent.chat) }
    }

    /// Nil while something is missing.
    var task: ScheduledTask? {
        guard let giveUp else { return nil }
        let words = placeText.trimmingCharacters(in: .whitespacesAndNewlines)
        var task = old ?? ScheduledTask(id: 0, trigger: .at(at), action: action, giveUp: giveUp)
        (task.action, task.giveUp, task.keepsAwake) = (action.trimmingCharacters(in: .whitespacesAndNewlines), giveUp, keepsAwake)
        if kind == .time { (task.trigger, task.every, task.place) = (.at(at), nil, nil) } else {
            guard place == .usage || !words.isEmpty else { return nil }
            (task.trigger, task.every) = (.condition(condition.trimmingCharacters(in: .whitespacesAndNewlines)), every)
            task.place = switch place { case .usage: .usage; case .app: .app(words); case .page: .page(words, reload: reload); case .folder: .folder(words) }
        }
        task.message = sends ? .init(text: message, app: messageApp.trimmingCharacters(in: .whitespaces), chat: chat.trimmingCharacters(in: .whitespaces)) : nil
        if old == nil { task.language = Language.of(task.action) }
        return task
    }

    /// What is still in the way of starting it.
    func problem(now: Date = Date()) -> String? {
        if kind == .condition, condition.isEmpty { return "Say when to do it." }
        if action.isEmpty { return "Say what to do." }
        if kind == .condition, place == .page, !placeText.hasPrefix("http") { return "The page needs its whole address, starting with https." }
        if kind == .condition, place != .usage, placeText.isEmpty { return "Choose where to look." }
        if kind == .condition, every == nil { return "Choose how often to check." }
        if giveUp == nil { return "Choose when to give up." }
        return task?.problem(now: now) ?? (task == nil ? "Something is missing." : nil)
    }
}

struct TaskEditor: View {
    @State var draft: TaskDraft
    @ObservedObject var scheduler: TaskScheduler
    let onDone: () -> Void
    @State private var problem: String?
    @State private var isStarting = false

    private static let checks = [1, 2, 5, 10, 15, 30, 60]
    private static let spans = [30, 60, 120, 240, 480, 1440]

    var body: some View {
        VStack(spacing: 0) {
            Form {
                Section("When") {
                    Picker("Start", selection: $draft.kind) {
                        Text("When something happens").tag(TaskDraft.Kind.condition)
                        Text("At a set time").tag(TaskDraft.Kind.time)
                    }
                    if draft.kind == .time {
                        DatePicker("Time", selection: $draft.at, in: Date()...)
                    } else {
                        TextField("Condition", text: $draft.condition, prompt: Text("My GPT usage has reset"), axis: .vertical)
                        Picker("Look in", selection: $draft.place) {
                            Text("An app").tag(TaskDraft.Where.app)
                            Text("A web page").tag(TaskDraft.Where.page)
                            Text("A folder").tag(TaskDraft.Where.folder)
                            Text("ChatGPT and Codex usage").tag(TaskDraft.Where.usage)
                        }
                        switch draft.place {
                        case .app: TextField("App", text: $draft.placeText, prompt: Text("Terminal"))
                        case .page:
                            TextField("Address", text: $draft.placeText, prompt: Text(verbatim: "https://"))
                            Toggle("Load it again for every check", isOn: $draft.reload)
                            Hint("Keep the page open in a tab.")
                        case .folder: TextField("Folder", text: $draft.placeText, prompt: Text(verbatim: "~/Downloads"))
                        case .usage: EmptyView()
                        }
                    }
                }
                Section("Then") {
                    TextField("Do this", text: $draft.action, prompt: Text("Send “Continue” in my ChatGPT chat"), axis: .vertical)
                    Toggle("Send a message, word for word", isOn: $draft.sends)
                    if draft.sends {
                        TextField("Exact words", text: $draft.message, axis: .vertical)
                        TextField("In the app", text: $draft.messageApp, prompt: Text("ChatGPT"))
                        TextField("Chat or person", text: $draft.chat, prompt: Text("Its name, as shown there"))
                        Hint("Only these words, in this chat, once. If it can't be sent there, it is skipped and you are told.")
                    }
                }
                Section(draft.kind == .condition ? "Check and give up" : "Give up") {
                    if draft.kind == .condition {
                        Picker("Check every", selection: $draft.every) {
                            Text("Choose").tag(Int?.none)
                            ForEach(Self.checks + (draft.every.map { Self.checks.contains($0) ? [] : [$0] } ?? []), id: \.self) { Text(StayAwakeRequest.spoken($0, inChinese: false)).tag(Int?.some($0)) }
                        }
                    }
                    LabeledContent("Give up") {
                        HStack {
                            if let giveUp = draft.giveUp { DatePicker("Give up", selection: Binding(get: { giveUp }, set: { draft.giveUp = $0 }), in: Date()...).labelsHidden() }
                            Menu(draft.giveUp == nil ? "Choose" : "After…") {
                                ForEach(Self.spans, id: \.self) { span in
                                    Button("\(StayAwakeRequest.spoken(span, inChinese: false))\(draft.kind == .time ? " later" : "")") { draft.giveUp = (draft.kind == .time ? draft.at : Date()) + Double(span) * 60 }
                                }
                            }
                            .fixedSize()
                        }
                    }
                    Toggle("Keep my Mac awake until it's done", isOn: $draft.keepsAwake)
                }
            }
            .formStyle(.grouped).scrollContentBackground(.hidden)
            HStack {
                Text(problem ?? draft.problem() ?? "").font(.caption).foregroundStyle(problem == nil ? AnyShapeStyle(.secondary) : AnyShapeStyle(.red))
                Spacer()
                if isStarting { ProgressView().controlSize(.small) }
                Button("Cancel", action: onDone).buttonStyle(.glass).keyboardShortcut(.cancelAction)
                Button(draft.old == nil ? "Start" : "Save", action: start).buttonStyle(.glassProminent).disabled(draft.problem() != nil || isStarting)
            }
            .padding()
        }
        .frame(width: 520, height: 460)
        .onDisappear { scheduler.editing = nil }   // or it would wait for ever
    }

    private func start() {
        guard let task = draft.task else { return }
        (isStarting, problem) = (true, nil)
        Task {
            defer { isStarting = false }
            do {
                try scheduler.add(try await scheduler.prepared(task))
                onDone()
            } catch { problem = (error as? ToolError)?.message ?? error.localizedDescription }
        }
    }
}
