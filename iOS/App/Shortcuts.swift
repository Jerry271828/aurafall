import AppIntents

struct Shortcuts: AppShortcutsProvider {
    static let shortcutTileColor = ShortcutTileColor.orange
    static var appShortcuts: [AppShortcut] {
        AppShortcut(intent: TalkIntent(), phrases: ["Talk to \(.applicationName)", "Ask \(.applicationName)"], shortTitle: "Talk to Mac", systemImageName: "mic.fill")
    }
}
