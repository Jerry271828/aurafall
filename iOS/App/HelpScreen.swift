import AppIntents
import SwiftUI

struct HelpScreen: View {
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            List {
                Section("Talking") {
                    Text("Hold the button while you talk and let go to send. Or tap it and just talk: it sends when you pause, or when you tap again.")
                }
                Section("Without Opening the App") {
                    Text("Add the Talk control to Control Center or your Lock Screen, or choose it for the Action button. Two soft notes mean it’s listening. It also works while your iPhone is locked, so anyone who holds it can use it.")
                    SiriTipView(intent: TalkIntent()).siriTipViewStyle(.automatic)
                    ShortcutsLink().shortcutsLinkStyle(.automatic)
                }
                Section("English or Chinese") {
                    Text("Choose the language you speak in the More menu. It stays that way until you change it. On your Mac, switch on Understand Chinese in Aurafall’s settings first.")
                }
                Section("If It Can’t Find Your Mac") {
                    Text("Tailscale has to be on, here and on the Mac. The Mac has to be awake, with Aurafall open.")
                }
                Section("Privacy Policy") {
                    Text(Root.disclosure)
                    Text("The camera scans codes locally. The microphone records when you start Talk, including from the Lock Screen. Replies and screen previews come from your Mac. The pairing key stays in Keychain until removal. Remove this phone on the Mac too if offline. Mac history and provider records are separate. Manage them on the Mac and with those services. Close private windows first. Reopen Jarvis if a long reply pauses in the background.")
                }
                Section("About") {
                    Text("Jarvis is based on Aurafall by Eunchan (Daniel) Hwang, which is open source under the MIT license.")
                    NavigationLink("License") { ScrollView { Text(license).font(.footnote).scenePadding() }.navigationTitle("License") }
                }
            }
            .navigationTitle("Help")
            .toolbarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button(role: .close) { dismiss() } } }
        }
    }

    private var license: String { Bundle.main.url(forResource: "LICENSE", withExtension: nil).flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? "" }
}
