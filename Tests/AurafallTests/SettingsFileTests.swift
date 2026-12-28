import SwiftUI
import Testing
@testable import Aurafall

/// They use the one shared store, so they take turns with the others.
extension SharedAgentTests {
    /// Puts everything back afterwards, and never takes the real shortcut.
    @MainActor private func withCleanSettings(_ work: (AppSettings, Teaching, SettingsImport) throws -> Void) rethrows {
        let settings = AppSettings.shared, teaching = Teaching.shared, importing = SettingsImport()
        let before = (settings.shortcutRaw, settings.speedTierRaw, settings.actionSpeedRaw, settings.mouseSpeed, settings.voiceAutoSend, settings.wakeName)
        let look = (settings.speakReplies, settings.voiceID, settings.understandChinese, settings.replyBackgroundHex, settings.replyTextHex, settings.barAnchor)
        let notes = (settings.customInstructions, settings.memory)
        teaching.forgetAll()
        importing.tell = { _ in }
        defer {
            (settings.shortcutRaw, settings.speedTierRaw, settings.actionSpeedRaw, settings.mouseSpeed, settings.voiceAutoSend, settings.wakeName) = before
            (settings.speakReplies, settings.voiceID, settings.understandChinese, settings.replyBackgroundHex, settings.replyTextHex, settings.barAnchor) = look
            (settings.customInstructions, settings.memory) = notes
            _ = teaching.replace(corrections: [])
            teaching.forgetAll()
        }
        try work(settings, teaching, importing)
    }

    @MainActor private func fill(_ settings: AppSettings, _ teaching: Teaching) {
        (settings.shortcutRaw, settings.speedTierRaw, settings.actionSpeedRaw, settings.mouseSpeed, settings.voiceAutoSend, settings.wakeName) = ("⌥Space", "Smartest", "Deliberate", 0.25, false, "小雅")
        (settings.speakReplies, settings.voiceID, settings.understandChinese, settings.replyBackgroundHex, settings.replyTextHex, settings.barAnchor) = (false, NaturalVoice.voices[1].id, true, "black", "#FFCC00", "left")
        (settings.customInstructions, settings.memory) = ("Use Google Docs 👩‍💻", "- Sam is a colleague\n")
        teaching.answer(Situation.all[0], "")
        teaching.answer(Situation.all[3], "Fixed, and here is why.")
        teaching.correct("Too long", request: "Open the budget", reply: "I opened the budget.")
        (settings.reportGuide, settings.briefReplies) = ("Be brief.\nName the numbers.", "silent")
    }

    @MainActor private func empty(_ settings: AppSettings, _ teaching: Teaching) {
        (settings.shortcutRaw, settings.speedTierRaw, settings.actionSpeedRaw, settings.mouseSpeed, settings.voiceAutoSend, settings.wakeName) = ("⌃Space", "Default", "Fast", 0.85, true, "Jarvis")
        (settings.speakReplies, settings.voiceID, settings.understandChinese, settings.replyBackgroundHex, settings.replyTextHex, settings.barAnchor) = (true, "", false, "", "", "center")
        (settings.customInstructions, settings.memory) = ("", "")
        teaching.forgetAll()
    }

    @MainActor private func json(_ data: Data) throws -> [String: Any] { try #require(try JSONSerialization.jsonObject(with: data) as? [String: Any]) }
    private func file(_ parts: [String: Any], version: Any = 1) throws -> Data {
        try JSONSerialization.data(withJSONObject: ["kind": "aurafall-settings", "version": version].merging(parts) { $1 })
    }

    @MainActor @Test func exportThenImportGivesTheSameSettingsAndUndoTakesThemBack() throws {
        try withCleanSettings { settings, teaching, importing in
            fill(settings, teaching)
            let saved = try SettingsFile.export(withNotes: true), lessons = teaching.lessons, corrections = teaching.corrections
            empty(settings, teaching)
            let blank = try json(SettingsFile.export(withNotes: true))["settings"] as? NSDictionary

            let found = try SettingsFile.read(saved)
            #expect(found.skipped.isEmpty && found.changes.count == 18, "\(found.changes.map(\.title)) \(found.skipped)")
            #expect(settings.shortcutRaw == "⌃Space" && teaching.lessons.isEmpty)   // looking changes nothing
            var told: [Set<SettingsFile.Effect>] = []
            importing.tell = { told.append($0) }
            try importing.make(found)
            let again = try json(SettingsFile.export(withNotes: true)).filter { $0.key != "saved" }, first = try json(saved).filter { $0.key != "saved" }
            #expect(again as NSDictionary == first as NSDictionary)
            #expect(teaching.lessons == lessons && teaching.corrections == corrections && settings.memory == "- Sam is a colleague\n" && settings.customInstructions == "Use Google Docs 👩‍💻")
            #expect(try SettingsFile.read(saved).changes.isEmpty)

            try importing.undo?()
            let undone = try json(SettingsFile.export(withNotes: true))["settings"] as? NSDictionary
            #expect(blank != nil && undone == blank)
            #expect(teaching.lessons.isEmpty && teaching.corrections.isEmpty && settings.memory.isEmpty && settings.customInstructions.isEmpty)
            #expect(settings.reportGuide.isEmpty && settings.briefReplies == "full" && importing.undo == nil)
            #expect(told == Array(repeating: [.shortcut, .voice, .chinese, .bar, .claude], count: 2))
        }
    }

    @MainActor @Test func aSettingsFileHoldsOnlyWhatItSays() throws {
        try withCleanSettings { settings, teaching, _ in
            fill(settings, teaching)
            let kept = (settings.serviceAddress, settings.serviceModel, settings.claudePath)
            defer { (settings.serviceAddress, settings.serviceModel, settings.claudePath) = kept }
            (settings.serviceAddress, settings.serviceModel, settings.claudePath) = ("https://secret.example", "secret-model", "/secret/claude")
            let plain = try SettingsFile.export(withNotes: false), text = String(decoding: plain, as: UTF8.self)
            let all = try json(plain), values = try #require(all["settings"] as? [String: Any]), withNotes = String(decoding: try SettingsFile.export(withNotes: true), as: UTF8.self)
            #expect(Set(all.keys) == ["kind", "version", "saved", "settings", "teach"])
            #expect(Set(values.keys) == ["shortcut", "model", "actionSpeed", "mouseSpeed", "sendVoiceWhenIPause", "listeningSounds", "name", "sayHiBack", "readRepliesAloud", "voice", "mandarinVoice", "speechSpeed", "understandChinese", "replyBackground", "replyText", "barPosition"])
            for word in ["secret", "Google Docs", "Sam", "budget", "Too long"] { #expect(!text.contains(word), "\(word)") }
            #expect(!withNotes.contains("secret") && withNotes.contains("Google Docs"))
        }
        // A Mac that was never taught must not wipe what another one learned.
        try withCleanSettings { _, _, _ in
            let file = try json(SettingsFile.export(withNotes: false))
            #expect(file["teach"] == nil)
        }
    }

    @MainActor @Test func aBadSettingsFileChangesNothing() throws {
        let good = try SettingsFile.export(withNotes: true)
        for data in [Data(), Data("hello".utf8), Data("[1]".utf8), Data("{}".utf8), good.dropLast(20), Data(#"{"kind":"other","version":1}"#.utf8),
                     try file([:], version: 2), try file([:], version: 0), try file([:], version: true), try file([:], version: "1"), Data(count: SettingsFile.maxBytes + 1)] {
            #expect(throws: ToolError.self) { try SettingsFile.read(Data(data)) }
        }
        #expect(throws: (any Error).self) { try SettingsFile.read(URL(fileURLWithPath: "/nowhere/settings.json")) }
    }

    @MainActor @Test func badValuesAreLeftOutAndListed() throws {
        try withCleanSettings { settings, teaching, importing in
            let found = try SettingsFile.read(file(["settings": ["shortcut": "⌘Q", "model": 3, "mouseSpeed": 7, "readRepliesAloud": 1, "voice": "com.nobody", "replyText": "nocolor", "barPosition": "bottom", "name": "a\nb",
                                                                 "confirmSeconds": 0, "phoneLink": true, "actionSpeed": "Balanced"],
                                                    "teach": ["answers": [["situation": 1, "wanted": "Done."], ["situation": 1, "wanted": "Twice"], ["situation": 99, "wanted": "x"], "junk", ["situation": 2, "wanted": String(repeating: "x", count: 401)]],
                                                              "guide": 5, "briefReplies": "shout"],
                                                    "notes": "none"]))
            #expect(found.changes.map(\.title) == ["Action speed", "Teach answers"])
            #expect(found.skipped.count == 13 && found.skipped.contains("Voice: not on this Mac") && found.skipped.contains("2 settings that can't be imported"), "\(found.skipped)")
            let confirm = settings.confirmSeconds, link = settings.phoneLink
            try importing.make(found)
            #expect(settings.confirmSeconds == confirm && settings.phoneLink == link && settings.actionSpeedRaw == "Balanced" && settings.shortcutRaw == "⌃Space")
            // The question is the app's own, whatever the file says.
            #expect(teaching.lessons == [.init(id: 1, request: "Open Chrome", facts: "Chrome opened.", wanted: "Done.")])
        }
    }

    /// What becomes part of Claude's instructions is shown exactly as it will be saved, without anything that can't be seen.
    @MainActor @Test func instructionsAreShownInFull() throws {
        try withCleanSettings { settings, teaching, importing in
            let hidden = "Be brief.\u{E0041}\u{E0042}\u{202E}\u{200B}\u{7}", long = String(repeating: "word ", count: 1500)
            let found = try SettingsFile.read(file(["teach": ["guide": hidden, "answers": [["situation": 4, "wanted": "Mine\u{200B}"]]], "notes": ["customInstructions": long, "memory": String(repeating: "x", count: 4001)]]))
            #expect(found.changes.filter(\.isInstruction).map(\.title) == ["Teach answers", "What Teach learned", "Custom instructions"])
            #expect(found.changes[0].new.hasSuffix("→ Mine") && found.changes[1].new == "Be brief." && found.changes[2].new == long && found.skipped == ["Memory: not text, or too long"])
            try importing.make(found)
            #expect(settings.reportGuide == "Be brief." && settings.customInstructions == long && settings.memory.isEmpty)
        }
    }

    @MainActor @Test func nothingIsImportedWhileItLearns() async throws {
        let teaching = Teaching.shared, settings = AppSettings.shared, importing = SettingsImport()
        defer { teaching.forgetAll() }
        teaching.forgetAll()
        importing.tell = { _ in }
        for situation in Situation.all.prefix(10) { teaching.answer(situation, situation.choices[0]) }
        let found = try SettingsFile.read(file(["teach": ["guide": "Imported"]]))
        var refusals = 0
        await teaching.learn { @MainActor _ in
            do { try importing.make(found) } catch { refusals += 1 }
            return "Learned"
        }
        #expect(refusals > 0)
        #expect(settings.reportGuide == "Learned" && importing.undo == nil)
        try importing.make(found)
        #expect(settings.reportGuide == "Imported" && teaching.fit == nil)
        try importing.undo?()
        #expect(settings.reportGuide == "Learned" && teaching.fit != nil)
    }
}

/// Draws the pages into files, to look at. Opt-in: AURAFALL_DRAW=/tmp swift test --filter drawsBackup
@MainActor @Test(.enabled(if: ProcessInfo.processInfo.environment["AURAFALL_DRAW"] != nil)) func drawsBackup() throws {
    let folder = URL(fileURLWithPath: ProcessInfo.processInfo.environment["AURAFALL_DRAW"]!)
    let data = try JSONSerialization.data(withJSONObject: ["kind": "aurafall-settings", "version": 1, "settings": ["shortcut": "⌥Space", "mouseSpeed": 0.5, "voice": "nobody", "confirmSeconds": 1],
                                                           "teach": ["guide": "Keep it to one short sentence and name the numbers.", "answers": [["situation": 4, "wanted": "Fixed, and here is why."]]]])
    let preview = ImportPreview(name: "test.json", contents: try SettingsFile.read(data)) { _ in }
    for (name, page, height) in [("backup", AnyView(Form { BackupSettings() }.settingsPage("Backup")), 260.0), ("import", AnyView(preview), 900)] {
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: height), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = NSHostingView(rootView: page.frame(height: height).environmentObject(AppSettings.shared).tint(Brand.coral))
        window.layoutIfNeeded()
        RunLoop.main.run(until: Date() + 0.5)
        let view = window.contentView!, picture = try #require(view.bitmapImageRepForCachingDisplay(in: view.bounds))
        view.cacheDisplay(in: view.bounds, to: picture)
        try #require(picture.representation(using: .png, properties: [:])).write(to: folder.appendingPathComponent("\(name).png"))
    }
}
