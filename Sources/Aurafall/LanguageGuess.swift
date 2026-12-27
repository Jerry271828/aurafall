import Foundation

/// The Mandarin speech recognizer's transcript and confidence.
struct Heard: Sendable { var text = "", confidence = 0.0 }

enum LanguageGuess {
    /// The Mandarin model writes English in Latin letters. Those recordings go to the English recognizer.
    static func pick(mandarin: Heard) -> Language {
        if mandarin.confidence >= 0.25, mandarin.text.unicodeScalars.contains(where: { $0.properties.isIdeographic }) { return .zh }
        return .en
    }

    /// App names in Latin letters are common in Mandarin requests.
    static func typed(_ text: String, last: Language) -> Language {
        let startsChinese = text.first(where: \.isLetter).map { $0.unicodeScalars.contains { $0.properties.isIdeographic } } ?? false
        return Language.of(text, expecting: startsChinese ? .zh : last)
    }
}
