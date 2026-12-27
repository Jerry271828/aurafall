import ServiceManagement
import SwiftUI

/// How the time that is left is written.
enum AwakeTime {
    /// 1:42:10, for something that counts down.
    static func clock(_ left: TimeInterval) -> String {
        let seconds = Int(left.rounded(.up))
        return seconds >= 3600 ? String(format: "%d:%02d:%02d", seconds / 3600, seconds / 60 % 60, seconds % 60) : String(format: "%d:%02d", seconds / 60, seconds % 60)
    }
    /// 1 h 43 min, for a menu that doesn't.
    static func short(_ left: TimeInterval) -> String {
        let minutes = max(1, Int((left / 60).rounded(.up)))
        return [minutes >= 60 ? "\(minutes / 60) h" : nil, minutes % 60 > 0 ? "\(minutes % 60) min" : nil].compactMap { $0 }.joined(separator: " ")
    }
}

/// The time that is left, counting down.
private struct Countdown: View {
    @ObservedObject var away: Away

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { _ in
            Text(away.timeLeft.map { "\(AwakeTime.clock($0)) left" } ?? "No time limit").monospacedDigit()
        }
    }
}

struct StayAwakeSettings: View {
    @EnvironmentObject var settings: AppSettings
    @ObservedObject var away = Away.shared
    @ObservedObject var check = AwayCheck.shared
    @State private var problem: String?
    @State private var isCustom = false

    static let times = [30, 60, 120, 240, 480, 0]

    var body: some View {
        Form {
            Section {
                Text("Your Mac and its screen stay on, so nothing stops and it doesn't lock by itself.").foregroundStyle(.secondary)
                Group {
                    Picker("For", selection: Binding(get: { isCustom || !Self.times.contains(settings.awakeMinutes) ? -1 : settings.awakeMinutes }, set: { choose($0) })) {
                        ForEach(Self.times, id: \.self) { Text($0 == 0 ? "No limit" : StayAwakeRequest.spoken($0, inChinese: false)).tag($0) }
                        Text("Custom").tag(-1)
                    }
                    if isCustom || !Self.times.contains(settings.awakeMinutes) {
                        LabeledContent("Custom time") {
                            HStack(spacing: 4) {
                                TextField("Hours", value: part(\.hours), format: .number).frame(width: 44).labelsHidden().accessibilityLabel("Hours")
                                Text("h")
                                TextField("Minutes", value: part(\.minutes), format: .number).frame(width: 44).labelsHidden().accessibilityLabel("Minutes")
                                Text("min")
                            }
                            .multilineTextAlignment(.trailing)
                        }
                    }
                    Toggle(isOn: $settings.awakeWithLidClosed) {
                        Text("Keep running when I close the lid")
                        Text("It locks when someone opens the lid. Don't put it in a bag like this, as it can overheat.")
                    }
                    Toggle(isOn: $settings.awakeBlackScreen) {
                        Text("Black screen when I leave")
                        Text("After \(Int(Away.walkedOff / 60)) minutes without a touch, or when you click Leave now. Then it locks as soon as someone touches it.")
                    }
                }
                .disabled(away.isOn)
                HStack {
                    if away.isOn {
                        Countdown(away: away).font(.title3.weight(.semibold))
                        Spacer()
                        if away.timeLeft != nil { Button("+30 min") { away.extend(minutes: 30) } }
                        if away.plan.blackScreen { Button("Leave now") { away.leave() }.help("The screen goes black now. After that, any touch locks your Mac.") }
                        Button("Stop") { away.end() }.buttonStyle(.borderedProminent)
                    } else {
                        Spacer()
                        Button("Start") { turnOn() }.buttonStyle(.borderedProminent).disabled(check.isRunning)
                    }
                }
                .controlSize(.large)
                if let problem, !away.isOn { Text(problem).font(.caption).foregroundStyle(.red) }
                if let ended = away.ended, !away.isOn {
                    Text("Last ended \(ended.at.formatted(date: .abbreviated, time: .shortened)) because \(ended.why.text).").font(.caption).foregroundStyle(.secondary)
                }
            }
            Section("Stops early") {
                Picker("Without a charger, when the battery is at", selection: $settings.awayBattery) {
                    ForEach([10, 20, 30, 50], id: \.self) { Text("\($0)%").tag($0) }
                }
                Text("Also when your Mac gets too hot, which happens sooner with the lid closed, and when you quit \(AppName.current).").font(.caption).foregroundStyle(.secondary)
            }
            Section("Say it") {
                Text("“Keep my Mac awake for two hours”, “with the lid closed”, “let my Mac sleep”. It works from your phone too. For work that goes on while you're out, say “turn on away mode”: that is both switches together.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section("Try it with the lid closed") { AwayCheckView(check: check, isOn: away.isOn) }
        }
        .formStyle(.grouped)
    }

    private func choose(_ minutes: Int) {
        isCustom = minutes == -1
        if !isCustom { settings.awakeMinutes = minutes } else if settings.awakeMinutes == 0 { settings.awakeMinutes = 90 }
    }

    private struct Parts { var hours, minutes: Int }
    private func part(_ path: WritableKeyPath<Parts, Int>) -> Binding<Int> {
        func parts() -> Parts { Parts(hours: settings.awakeMinutes / 60, minutes: settings.awakeMinutes % 60) }
        return Binding(get: { parts()[keyPath: path] }, set: { new in
            var changed = parts()
            changed[keyPath: path] = max(0, new)
            settings.awakeMinutes = min(StayAwakeRequest.longest, max(1, changed.hours * 60 + changed.minutes))
        })
    }

    private func turnOn() {
        do { try away.start(.chosen); problem = nil } catch { problem = (error as? ToolError)?.message ?? error.localizedDescription }
    }
}

struct AwayCheckView: View {
    @ObservedObject var check: AwayCheck
    let isOn: Bool

    var body: some View {
        switch check.step {
        case .closeLid:
            Label("Close the lid now, count to 30, then open it and sign in.", systemImage: "laptopcomputer").font(.headline)
        case .closed:
            Text("The lid is closed. Open it after about 30 seconds.")
        case .done(let lines):
            ForEach(lines, id: \.text) { line in
                Label { Text(line.text) } icon: {
                    Image(systemName: line.good ? "checkmark.circle.fill" : "xmark.circle.fill").foregroundStyle(line.good ? .green : .red)
                        .accessibilityLabel(line.good ? "Good" : "Problem")
                }
            }
            button("Try again")
        case .failed(let why):
            Text(why)
            button("Try again")
        case .ready:
            Text("MacBooks differ, so test yours once: close the lid for 30 seconds, open it, sign in, and read here what happened. It takes two screenshots and keeps neither.")
                .font(.caption).foregroundStyle(.secondary)
            button("Try it")
        }
    }

    private func button(_ title: String) -> some View {
        Button(title) { Task { await check.run() } }.disabled(isOn)
    }
}

struct LoginItem: View {
    @State private var status = SMAppService.mainApp.status
    @State private var problem: String?

    var body: some View {
        Toggle("Start \(AppName.current) at login", isOn: Binding(get: { status == .enabled || status == .requiresApproval }, set: set))
            .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in status = SMAppService.mainApp.status }
        if status == .requiresApproval {
            HStack {
                Text("Waiting for your OK: switch on \(AppName.current) in System Settings › General › Login Items.").font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("Open") { SMAppService.openSystemSettingsLoginItems() }
            }
        }
        if let problem { Text(problem).font(.caption).foregroundStyle(.red) }
    }

    private func set(_ on: Bool) {
        do {
            try on ? SMAppService.mainApp.register() : SMAppService.mainApp.unregister()
            problem = nil
        } catch { problem = "macOS didn't change it: \(error.localizedDescription)" }
        status = SMAppService.mainApp.status
    }
}

/// The small sign in the bar: it stays awake for so long, or that ended while nobody was looking.
struct AwaySign: View {
    @ObservedObject var away = Away.shared
    @State private var seen: Away.Ended?

    var body: some View {
        if away.isOn {
            HStack(spacing: 6) {
                Image(systemName: "cup.and.saucer.fill").foregroundStyle(Brand.coral)
                Text("Awake").lineLimit(1)
                Countdown(away: away).lineLimit(1)
                if away.timeLeft != nil { Button("+30") { away.extend(minutes: 30) }.help("30 minutes more").accessibilityLabel("30 minutes more") }
                if away.plan.blackScreen { Button("Leave now") { away.leave() }.help("The screen goes black now. After that, any touch locks your Mac.") }
                Button { away.end() } label: { Image(systemName: "xmark").font(.system(size: 8, weight: .bold)) }
                    .help("Let your Mac sleep as usual").accessibilityLabel("Stop staying awake")
            }
            .modifier(AwayChip())
        } else if let ended = away.ended, ended != seen, ended.why.isNews {
            HStack(spacing: 6) {
                Text("Stay awake ended at \(ended.at.formatted(date: .omitted, time: .shortened)) because \(ended.why.text).\(ended.locked ? " Your Mac was locked then, so \(AppName.current) couldn't use your apps." : "")")
                Button { seen = ended } label: { Image(systemName: "xmark").font(.system(size: 8, weight: .bold)) }.help("Clear").accessibilityLabel("Clear")
            }
            .modifier(AwayChip())
        }
    }
}

private struct AwayChip: ViewModifier {
    func body(content: Content) -> some View {
        content
            .buttonStyle(.plain)
            .font(.system(size: 10))
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
            .padding(.horizontal, 8).padding(.vertical, 3)
            .frame(maxWidth: 290)
            .glassEffect(.regular, in: .rect(cornerRadius: 12))
    }
}

extension Away.Reason {
    /// Endings the user didn't cause themselves.
    var isNews: Bool { switch self { case .turnedOff, .opened, .closed, .touched, .locked: false; default: true } }
}
