import SwiftUI

@main struct JarvisApp: App {
    @Environment(\.scenePhase) private var scenePhase
    private let phone = Phone.shared

    init() {
        TalkIntent.talk = { await Phone.shared.pressOutside() }
        StopIntent.stop = { await Phone.shared.stopOutside() }
    }

    var body: some Scene {
        WindowGroup { Root().environment(phone) }
            .onChange(of: scenePhase, initial: true) { phone.isInFront = scenePhase != .background }
    }
}

private struct Root: View {
    @Environment(Phone.self) private var phone
    @State private var link: PairingLink?   // waits for a yes
    @State private var isConnecting = false
    @State private var problem: String?

    var body: some View {
        Group {
            if phone.ui.macName != nil { TalkScreen() } else { PairScreen(isConnecting: isConnecting, problem: problem, ask: { link = $0 }, connect: connect) }
        }
        .animation(.smooth, value: phone.ui.macName == nil)
        .sensoryFeedback(.success, trigger: phone.ui.macName) { old, new in old == nil && new != nil }
        .onOpenURL { link = PairingLink(in: $0.absoluteString) }
        // Any web page can open a link, so connecting takes a yes.
        .alert("Connect to Your Mac?", isPresented: .init { link != nil } set: { if !$0 { link = nil } }, presenting: link) { link in
            Button("Cancel", role: .cancel) {}
            Button("Connect") { connect(link) }
        } message: { link in
            if let old = phone.ui.macName { Text("This connects to \(link.host) instead of \(old). Only go on if you made this code yourself just now.") } else {
                Text("This connects to \(link.host). Only go on if you made this code yourself just now.")
            }
        }
        .alert("Couldn’t Connect", isPresented: .init { problem != nil && phone.ui.macName != nil } set: { if !$0 { problem = nil } }) {} message: { Text(problem ?? "") }
    }

    private func connect(_ link: PairingLink) {
        guard !isConnecting else { return }
        isConnecting = true
        problem = nil
        Task {
            problem = await phone.pair(link)
            isConnecting = false
        }
    }
}
