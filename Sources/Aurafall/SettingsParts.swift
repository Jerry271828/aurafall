import SwiftUI

/// A few words about a setting. Whoever wants the rest finds it behind the “i”.
struct Hint: View {
    let text: LocalizedStringKey, more: LocalizedStringKey?, icon: String?
    @State private var isOpen = false

    init(_ text: LocalizedStringKey, more: LocalizedStringKey? = nil, icon: String? = nil) { (self.text, self.more, self.icon) = (text, more, icon) }

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 5) {
            if let icon { Image(systemName: icon).foregroundStyle(Brand.ember).accessibilityHidden(true) }
            Text(text).fixedSize(horizontal: false, vertical: true)
            if let more {
                Button { isOpen.toggle() } label: { Image(systemName: "info.circle") }
                    .buttonStyle(.plain).foregroundStyle(Brand.coral).help("More about this").accessibilityLabel("More about this")
                    .popover(isPresented: $isOpen, arrowEdge: .bottom) {
                        Text(more).font(.callout).fixedSize(horizontal: false, vertical: true).frame(width: 280, alignment: .leading).padding(14)
                    }
            }
        }
        .font(.caption).foregroundStyle(.secondary)
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

extension View {
    /// One page of the Settings window: cards and buttons of glass, with the window's own glass showing between them.
    func settingsPage(_ title: String) -> some View {
        formStyle(.grouped).scrollContentBackground(.hidden).buttonStyle(.glass).navigationTitle(title)
    }
}
