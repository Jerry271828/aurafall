import SwiftUI

/// Use the actual confirmation parser without pairing or running a command.
struct Practice: View {
    @Environment(\.dismiss) private var dismiss
    @State private var words = ""
    @State private var result: LocalizedStringKey?

    var body: some View {
        NavigationStack {
            Form {
                Section("Offline practice") {
                    Text("Try a reply to a sample request. Nothing is sent or executed.")
                    Text("Send “I’m running late” to Sam?")
                    TextField("Try yes, no or maybe", text: $words)
                        .onChange(of: words) { result = nil }
                    Button("Check reply") {
                        switch yesOrNo(words) {
                        case true: result = "Approved in practice. No message sent."
                        case false: result = "Declined. No message sent."
                        default: result = "Unclear. Try a clear yes or no."
                        }
                    }.disabled(words.isEmpty)
                    if let result { Text(result).fontWeight(.medium) }
                }
            }
            .navigationTitle("Practice confirmations")
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button(role: .close) { dismiss() } } }
        }
    }
}
