import SwiftUI

/// How far somebody has come in reading a few sentences aloud, going by the live text of what they say.
struct ReadAlong {
    let id = UUID()   // live text may still arrive for an earlier recording
    let sentences: [[String]]
    /// How many words have been read, counted over all sentences.
    private(set) var read = 0
    private var heard: [String] = []
    private var start = (word: 0, heard: 0)   // where to begin comparing
    private var isLost = true   // the last word heard isn't one of these

    /// This many words may be misheard or left out, and more once other words that don't fit were heard.
    private static let reach = 3

    init(_ sentences: [String]) { self.sentences = sentences.map { $0.split(separator: " ").map(String.init) } }

    private var ends: [Int] { sentences.indices.map { sentences[...$0].reduce(0) { $0 + $1.count } } }
    var total: Int { ends.last ?? 0 }
    /// How many sentences are done. The last word of one may have been misheard.
    var finished: Int { ends.count { read >= $0 - 1 } }
    /// Whether a short pause now ends a sentence, when `done` were over before. If what was said last wasn't understood, nobody can tell, so it does.
    func endsWithPause(after done: Int) -> Bool { isLost || finished > done && ends.contains { read == $0 || read == $0 - 1 } }
    func read(in sentence: Int) -> Int { min(sentences[sentence].count, max(0, read - ends[sentence] + sentences[sentence].count)) }

    /// `text` is everything heard so far. What was said last may still change, but a word that was read stays read.
    func hearing(_ text: String) -> ReadAlong {
        let words = sentences.joined().map(Self.plain), ends = ends
        var new = self, at = start.word, missed = 0
        new.heard = text.split(separator: " ").map(Self.plain).filter { !$0.isEmpty }
        for word in new.heard.dropFirst(start.heard) {
            let end = ends.first { $0 > at } ?? words.count
            let near = at..<min(words.count, at + Self.reach + missed, end + Self.reach)   // "the" is in most sentences
            if let found = words[near].firstIndex(of: word) { (at, missed) = (found + 1, 0) } else { missed += 1 }
        }
        (new.read, new.isLost) = (max(read, at), missed > 0 || new.heard.count <= start.heard)
        return new
    }

    /// After a pause that ended these sentences, whatever was understood of them.
    func finishing(_ count: Int) -> ReadAlong {
        guard count > 0, read < ends[count - 1] else { return self }
        var new = self
        (new.read, new.isLost) = (ends[count - 1], true)
        new.start = (new.read, heard.count)
        return new
    }

    private static func plain(_ word: some StringProtocol) -> String { word.lowercased().filter { $0.isLetter || $0.isNumber } }
}

/// The sentences to read. Color runs through each word as it is said.
struct ReadAlongView: View {
    let reading: ReadAlong
    @State private var shown = 0.0
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            ForEach(reading.sentences.indices, id: \.self) { n in
                let isDone = reading.read(in: n) == reading.sentences[n].count
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Image(systemName: isDone ? "checkmark.circle.fill" : "circle")
                        .foregroundStyle(isDone ? AnyShapeStyle(Brand.coral) : AnyShapeStyle(.tertiary))
                        .contentTransition(.symbolEffect(.replace)).animation(.default, value: isDone)
                        .accessibilityLabel(isDone ? "Read" : "Not read yet")
                    ReadAlongLine(words: reading.sentences[n], first: reading.sentences[..<n].reduce(0) { $0 + $1.count }, read: shown, moves: !reduceMotion)
                }
            }
        }
        .onChange(of: reading.read, initial: true) { _, new in
            // Live text may bring several words at once; this lets them light up one after the other.
            let seconds = min(1, 0.2 + 0.1 * abs(Double(new) - shown))
            withAnimation(reduceMotion ? nil : .easeOut(duration: seconds)) { shown = Double(new) }
        }
    }
}

private struct ReadAlongLine: View {
    let words: [String], first: Int, read: Double, moves: Bool
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        ZStack(alignment: .topLeading) {
            text.foregroundStyle(.secondary).textRenderer(WordSweep(read: read, isColor: false, moves: moves))
            text.foregroundStyle(scheme == .dark ? Brand.coral : Brand.ember).textRenderer(WordSweep(read: read, isColor: true, moves: moves)).accessibilityHidden(true)
        }
        .font(.title3.weight(.medium))
        .fixedSize(horizontal: false, vertical: true)
    }

    private var text: Text {
        words.enumerated().reduce(Text(verbatim: "")) { line, word in
            Text("\(line)\(Text(verbatim: word.element).customAttribute(WordNumber(value: first + word.offset))) ")
        }
    }
}

private struct WordNumber: TextAttribute { let value: Int }

/// Draws either the color or what it covers, letter by letter up to `read` words, counted over all sentences. A letter hops and glows as the color reaches it.
private struct WordSweep: TextRenderer {
    var read: Double
    let isColor: Bool, moves: Bool
    private static let edge = 0.5, hop = 3.0, glow = 5.0   // the edge is in words, the others in points
    var animatableData: Double { get { read } set { read = newValue } }

    func draw(layout: Text.Layout, in context: inout GraphicsContext) {
        for line in layout {
            for run in line {
                guard let word = run[WordNumber.self]?.value else { continue }   // a space
                let share = min(1, max(0, read - Double(word)))
                for (i, letter) in run.enumerated() {
                    let color = min(1, max(0, (share * (1 + Self.edge) - Double(i) / Double(run.count)) / Self.edge))
                    var letterContext = context
                    letterContext.opacity = isColor ? color : 1 - color
                    if moves, color > 0, color < 1 {
                        let wave = sin(.pi * color)
                        letterContext.translateBy(x: 0, y: -Self.hop * wave)
                        if isColor { letterContext.addFilter(.shadow(color: Brand.peach.opacity(wave), radius: Self.glow)) }
                    }
                    letterContext.draw(letter)
                }
            }
        }
    }
}
