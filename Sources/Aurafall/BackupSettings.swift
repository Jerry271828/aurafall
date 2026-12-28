import SwiftUI
import UniformTypeIdentifiers

/// Saves the settings and what Teach learned in a file, and reads one back.
struct BackupSettings: View {
    @ObservedObject private var importing = SettingsImport.shared
    @State private var withNotes = false
    @State private var found: Found?
    @State private var news: (text: String, isGood: Bool)?

    struct Found: Identifiable {
        let id = UUID()
        let name: String, contents: SettingsFile.Import
    }

    var body: some View {
        Section {
            Toggle("Include private notes", isOn: $withNotes)
            if withNotes {
                Text("Adds your custom instructions, memory and comments on replies. The file isn't encrypted, so anyone who gets it can read them.")
                    .font(.caption).foregroundStyle(Brand.ember)
            }
            HStack {
                Button("Export…", action: export)
                Button("Import…", action: choose)
                if importing.undo != nil {
                    Spacer()
                    Button("Undo import") { attempt("Your earlier settings are back.") { try importing.undo?() } }
                }
            }
            if let news { Text(news.text).font(.caption).foregroundStyle(news.isGood ? AnyShapeStyle(.green) : AnyShapeStyle(.red)) }
        } footer: {
            Hint("Your settings, Teach answers and shortcuts as a file, to keep or to take to another Mac.",
                 more: "Passwords, keys, paired phones, your voice and safety settings are never in it.")
        }
        .sheet(item: $found) { found in
            ImportPreview(name: found.name, contents: found.contents) { isWanted in
                self.found = nil
                if isWanted { attempt("Imported. You can undo it until you quit \(AppName.current).") { try importing.make(found.contents) } }
            }
        }
    }

    private func export() {
        let panel = NSSavePanel()
        (panel.nameFieldStringValue, panel.allowedContentTypes) = (SettingsFile.name(), [.json])
        guard panel.runModal() == .OK, let url = panel.url else { return }
        attempt("Saved as \(url.lastPathComponent).") { try SettingsFile.export(withNotes: withNotes).write(to: url, options: .atomic) }
    }

    private func choose() {
        let panel = NSOpenPanel()
        (panel.allowedContentTypes, panel.allowsMultipleSelection, panel.canChooseDirectories) = ([.json], false, false)
        guard panel.runModal() == .OK, let url = panel.url else { return }
        attempt(nil) { found = Found(name: url.lastPathComponent, contents: try SettingsFile.read(url)) }
    }

    private func attempt(_ done: String?, _ work: () throws -> Void) {
        do {
            try work()
            news = done.map { ($0, true) }
        } catch { news = ((error as? ToolError)?.message ?? error.localizedDescription, false) }
    }
}

/// Everything an import would change, before it does.
struct ImportPreview: View {
    let name: String, contents: SettingsFile.Import
    let onDone: (Bool) -> Void

    var body: some View {
        let texts = contents.changes.filter(\.isInstruction), values = contents.changes.filter { !$0.isInstruction }
        VStack(spacing: 0) {
            Form {
                Section(contents.changes.isEmpty ? "Nothing to change" : "This will change") {
                    if contents.changes.isEmpty { Text("Everything usable in \(name) is already set on this Mac.") }
                    ForEach(values, id: \.title) { change in
                        LabeledContent(change.title) { Text("\(change.old) → \(change.new)") }
                    }
                    if values.isEmpty, !texts.isEmpty { Text("Only the text below.") }
                }
                if !texts.isEmpty {
                    Section("Text Claude will follow") {
                        Text("This replaces what is there now and becomes part of Claude's instructions. Only import it if you know who wrote it.").font(.caption).foregroundStyle(Brand.ember)
                    }
                    ForEach(texts, id: \.title) { change in
                        Section(change.title + (change.old.isEmpty ? "" : " (replaces yours)")) {
                            Text(verbatim: change.new).font(.system(size: 12)).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                        }
                    }
                }
                if !contents.skipped.isEmpty {
                    Section("Left out") { ForEach(contents.skipped, id: \.self) { Text(verbatim: $0).foregroundStyle(.secondary) } }
                }
            }
            .formStyle(.grouped)
            HStack {
                Spacer()
                Button(contents.changes.isEmpty ? "Close" : "Cancel") { onDone(false) }.keyboardShortcut(.cancelAction)
                if !contents.changes.isEmpty { Button("Import") { onDone(true) } }
            }
            .padding()
        }
        .frame(width: 480, height: 440)
    }
}
