import SwiftUI

/// Lets the owner's voice unlock this Mac, and keeps the password that takes.
struct UnlockSettings: View {
    @ObservedObject var unlock = Unlock.shared
    @ObservedObject private var voice = VoiceCheck.shared
    @EnvironmentObject private var settings: AppSettings
    @State private var password = ""
    @State private var isBusy = false
    @State private var news: (text: String, isGood: Bool)?

    var body: some View {
        Section("Unlock with my voice") {
            if unlock.isOn, unlock.knowsVoice || !voice.isOn {
                HStack {
                    Label("Password saved", systemImage: "lock.open")
                    Spacer()
                    if isBusy { ProgressView().controlSize(.small) }
                    Button("Try it") { run { await unlock.tryOut() } done: { "It works: your Mac was locked and unlocked again." } }
                    Button("Remove", role: .destructive) { run { try await unlock.save(""); return nil } done: { "Removed." } }
                }
                .disabled(isBusy)
            } else if voice.isOn {
                if unlock.isOn { Text(Unlock.newVoice).font(.caption).foregroundStyle(Brand.ember) }
                HStack {
                    SecureField("Password of this Mac", text: $password, prompt: Text("Type it here")).onSubmit(save)
                    Button("Save", action: save).disabled(password.isEmpty)
                }
                .disabled(isBusy)
            } else { Text("Choose Only me above and record your voice first.").font(.caption).foregroundStyle(.secondary) }
            if let news { Text(news.text).font(.caption).foregroundStyle(news.isGood ? AnyShapeStyle(.green) : AnyShapeStyle(.red)) }
            if unlock.isOn, !voice.isOn { Text("Choose Only me or People I add above. Until then nothing unlocks this Mac.").font(.caption).foregroundStyle(Brand.ember) }
            if unlock.isOn || voice.isOn {
                Text("Say “Hey \(settings.wakeName), unlock my Mac” in one breath, into your paired phone or at the Mac\(settings.wakeByName ? "" : " (that needs Listen for its name in General)"). **Try it** locks the screen and unlocks it a few seconds later, so have your password at hand the first time.")
                    .font(.caption).foregroundStyle(.secondary)
                Text("A good recording or an AI copy of your voice can unlock it too. The password stays in this Mac's Keychain, is only typed on the lock screen, and never goes to an AI. After a restart you have to sign in yourself once.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private func save() {
        guard !password.isEmpty else { return }
        let new = password
        password = ""
        run { try await unlock.save(new); return nil } done: { "Saved. Now try it." }
    }

    /// `work` returns what went wrong, or nil.
    private func run(_ work: @escaping () async throws -> String?, done: @escaping () -> String) {
        (isBusy, news) = (true, nil)
        Task {
            let problem: String?
            do { problem = try await work() } catch { problem = (error as? ToolError)?.message ?? error.localizedDescription }
            (isBusy, news) = (false, (problem ?? done(), problem == nil))
        }
    }
}
