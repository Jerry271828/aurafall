import Foundation

/// Learns how long replies should be from what the user says about them. For each request it picks a length, mostly the one that has done best, sometimes a neighbour,
/// and notes how likely that pick was. Only the user's own words teach it, read by rules, never anything Claude wrote or judged. The worst it can do is a reply that is a bit too long or short.
@MainActor
final class ReplyLength {
    static let shared = ReplyLength()

    enum Length: Int, Codable, CaseIterable { case short, normal, detailed }
    /// People want different things after "open Safari" and after "why is it slow?".
    enum Situation: String, Codable, CaseIterable { case task, question }
    /// Which side of the comparison a reply is on, once something other than today's length is preferred.
    enum Side: String, Codable { case learned, before }

    struct Choice: Codable, Equatable {
        let situation: Situation, length: Length
        /// How likely this pick was, without which the log couldn't be used to judge another way of picking.
        let chance: Double
        /// The length preferred at the time, and the side if that wasn't today's.
        let preferred: Length
        var side: Side?
        var policy = "length-1"
    }

    /// 1 in 10 while today's length is preferred. After that 1 in 4 stay as they were, until it is clear whether the change was for the better.
    static let tryOut = 0.1, keepAsBefore = 0.25
    /// Replies needed on each side before anything is said about which is better.
    static let enough: [Side: Int] = [.learned: 300, .before: 100]

    var random: () -> Double = { Double.random(in: 0..<1) }   // tests decide
    var entries: () -> [ReactionLog.Entry] = { ReactionLog.shared.entries }
    var rules: () -> [String] = { ReactionLog.shared.lessons.filter { !$0.isOff }.map(\.text) + Teaching.shared.corrections.map(\.comment) + [AppSettings.shared.customInstructions, AppSettings.shared.memory].flatMap { $0.components(separatedBy: "\n") } }

    var isOn: Bool { AppSettings.shared.logReactions && AppSettings.shared.learnReplyLength }

    // MARK: Picking

    /// Nil if the user has already said how long replies should be, in general or for this one: then that counts and nothing is tried.
    func choose(for request: String) -> Choice? {
        guard isOn, !Self.mentionsLength(request), !isTold else { return nil }
        let situation = Self.situation(of: request), best = preferred(situation), chances = Self.chances(best, isSettled: comparison(situation) == .better)
        var left = random()
        let length = Length.allCases.first { left -= chances[$0] ?? 0; return left < 0 } ?? best
        return Choice(situation: situation, length: length, chance: chances[length] ?? 0, preferred: best, side: best == .normal ? nil : length == .normal ? .before : .learned)
    }

    /// The user has said how long replies should be.
    var isTold: Bool { rules().contains(where: Self.isInstruction) }

    static func chances(_ best: Length, isSettled: Bool) -> [Length: Double] {
        guard best != .normal else { return [.short: tryOut / 2, .normal: 1 - tryOut, .detailed: tryOut / 2] }
        let others = isSettled ? tryOut : keepAsBefore
        return [best: 1 - others, .normal: others]   // never from short straight to detailed
    }

    /// Added to the request. Nothing for today's length, so that stays exactly as it is.
    static func note(_ choice: Choice?) -> String? {
        let how: String
        switch (choice?.length, choice?.situation) {
        case (.short, .task): how = "at most six words, just how it turned out"
        case (.short, _): how = "only the answer itself, at most twelve words"
        case (.detailed, .task): how = "two or three sentences, with the details worth knowing"
        case (.detailed, _): how = "three or four sentences, with the reason or background that helps"
        default: return nil
        }
        return "[Length of your final reply or `say` this time: \(how). It changes nothing else: do the task as usual, tell them fully if something failed or needs their decision, and never mention this.]"
    }

    static func situation(of request: String) -> Situation {
        let text = request.trimmingCharacters(in: .whitespacesAndNewlines)
        return matches(#"[?？]$|^(?:(?:hey|hi|ok|okay|so|and|jarvis)[\s,]+)*(?:what|why|how|which|where|when|who|whose|is|are|was|were|does|do|did|has|have|explain|tell me (?:about|why|how|what)|(?:can|could) you (?:explain|tell me))\b|什么|为什么|怎么|怎样|多少|几[点个天号次月]|哪|谁|解释|[吗呢]$"#, text) ? .question : .task
    }

    // MARK: What the user said about it

    enum Verdict { case tooLong, tooShort }
    /// "Too long": a judgement of this reply. "Next time say less" is an instruction instead, and isn't learned from but followed.
    nonisolated static func verdict(_ text: String) -> Verdict? {
        guard Teaching.isCorrection(text), !matches(#"\b(?:next time|from now on|future)\b|以后|下次"#, text) else { return nil }
        if matches(#"\btoo (?:short|vague)\b|(?:太|有点)(?:短|简单)"#, text) { return .tooShort }
        return matches(#"\btoo (?:long|wordy|detailed|much)\b|(?:太|有点)(?:长|啰嗦|详细)"#, text) ? .tooLong : nil
    }

    nonisolated private static let words = #"\b(?:brief(?:ly|er)?|short(?:er|ly)?|concise(?:ly)?|terse|succinct|wordy|long(?:er)?|length|detail(?:s|ed)?|in depth|(?:one|two|three|four|five|a few|\d+) (?:short )?(?:words?|sentences?|lines?|paragraphs?))\b|简短|简单(?:地|点)?(?:说|讲|回答)|简洁|详细|具体(?:一?点|说)|短一?[点些]|长一?[点些]|[一两二三四五几\d]+(?:句|个字|段)"#
    /// "Explain it in detail": how long this one should be.
    nonisolated static func mentionsLength(_ request: String) -> Bool { matches(words, request) }
    /// A lasting rule on how long replies are in general. "Email summaries: one sentence" is about some of them only, and "too long" was about one.
    nonisolated static func isInstruction(_ line: String) -> Bool {
        let rule = line.trimmingCharacters(in: CharacterSet(charactersIn: "-•* \t"))   // what is remembered is kept as a list
        return verdict(rule) == nil && matches(words, rule) && !matches(#"^[^,.，。]{1,40}[:：]|^(?:when|if|for|in|after) (?!general|the future|future|all|every)|^(?:当|如果)"#, rule)
            && matches(#"\b(?:repl(?:y|ies)|answers?|respon(?:d|ses?)|say|tell|talk|speak|be|keep it|from now on|next time|always)\b|回复|回答|说|讲|以后|下次"#, rule)
    }

    nonisolated private static func matches(_ pattern: String, _ text: String) -> Bool { text.range(of: pattern, options: [.regularExpression, .caseInsensitive]) != nil }

    /// The latest judgement of the reply that still counts. "Wrong" is about what was done, not about how it was told.
    static func judged(_ entry: ReactionLog.Entry) -> (verdict: Verdict?, praise: Double)? {
        for said in entry.said.reversed() where said.isValid && said.isUndone != true && said.by == "rules" {
            if said.reaction.kind == .manner, let verdict = verdict(said.words) { return (verdict, 0) }
            if said.reaction.kind == .praise { return (nil, praiseCounts * said.reaction.sure) }
        }
        return nil
    }
    /// "Perfect" is mostly about what was done.
    private static let praiseCounts = 0.3

    private func relevant(_ situation: Situation) -> [(choice: Choice, entry: ReactionLog.Entry)] {
        let since = Date(timeIntervalSince1970: AppSettings.shared.replyLengthSince)
        return entries().compactMap { entry in entry.reply.flatMap { $0.situation == situation && entry.time > since ? ($0, entry) : nil } }
    }

    /// How well each length has done, from 0 to 1. Worked out afresh from the log each time, so what is deleted or taken back there is gone here too.
    func scores(_ situation: Situation) -> [Length: Double] {
        // Today's length starts ahead: it takes two clear words to prefer another, never one.
        var good: [Length: Double] = [.short: 2, .normal: 4, .detailed: 2], bad: [Length: Double] = [.short: 2, .normal: 1, .detailed: 2]
        for (choice, entry) in relevant(situation) {
            guard let (verdict, praise) = Self.judged(entry) else { continue }
            good[choice.length]! += praise
            guard let verdict else { continue }
            // What is too long now would be so even more if it were longer, and the next shorter one may be right.
            let step = verdict == .tooLong ? -1 : 1
            for length in Length.allCases where (length.rawValue - choice.length.rawValue) * step <= 0 { bad[length]! += 1 }
            if let next = Length(rawValue: choice.length.rawValue + step) { good[next]! += 1 }
        }
        return Dictionary(uniqueKeysWithValues: Length.allCases.map { ($0, good[$0]! / (good[$0]! + bad[$0]!)) })
    }

    func preferred(_ situation: Situation) -> Length {
        let scores = scores(situation), best = Length.allCases.max { (scores[$0]!, $0 == .normal ? 1 : 0) < (scores[$1]!, $1 == .normal ? 1 : 0) }!
        return best != .normal && result(situation, best) == .worse ? .normal : best
    }

    /// How many reactions it has to go by.
    func reactions(_ situation: Situation) -> Int { relevant(situation).count { Self.judged($0.entry) != nil } }

    // MARK: Is it any better?

    enum Comparison: Equatable { case tooEarly(learned: Int, before: Int), better, worse, noDifference }

    /// Nil while today's length is preferred, as there is nothing to compare.
    func comparison(_ situation: Situation) -> Comparison? {
        let best = preferred(situation)
        return best == .normal ? nil : result(situation, best)
    }

    /// Complaints about length per reply, with the learned length and with today's, at the same time and by chance, so nothing else explains a difference.
    private func result(_ situation: Situation, _ length: Length) -> Comparison {
        func shown(_ side: Side) -> Int { AppSettings.shared.replyLengthShown.reduce(0) { $0 + ($1.key.hasSuffix(Self.key(situation, length, side)) ? $1.value : 0) } }
        let learned = shown(.learned), before = shown(.before)
        guard learned >= Self.enough[.learned]!, before >= Self.enough[.before]! else { return .tooEarly(learned: learned, before: before) }
        func complaints(_ side: Side) -> Double { Double(relevant(situation).count { $0.choice.preferred == length && $0.choice.side == side && Self.judged($0.entry)?.verdict != nil }) }
        let (n, m) = (Double(learned), Double(before)), (p, q) = (min(1, complaints(.learned) / n), min(1, complaints(.before) / m)), all = (p * n + q * m) / (n + m)
        let spread = (all * (1 - all) * (1 / n + 1 / m)).squareRoot()
        guard spread > 0 else { return .noDifference }
        // Strict, because it is looked at again and again.
        let z = (q - p) / spread
        return z > 2.33 ? .better : z < -2.33 ? .worse : .noDifference
    }

    private static func key(_ situation: Situation, _ length: Length, _ side: Side) -> String { "|\(situation.rawValue)|\(length.rawValue)|\(side.rawValue)" }

    /// A reply was given. Only counted, whether or not anything is said about it, and forgotten after as long as the log is kept.
    func gave(_ choice: Choice, on day: String, keeping first: String) {
        guard let side = choice.side else { return }
        AppSettings.shared.replyLengthShown = AppSettings.shared.replyLengthShown.filter { $0.key.prefix(10) >= first }.merging([day + Self.key(choice.situation, choice.preferred, side): 1], uniquingKeysWith: +)
    }

    func startAgain() {
        AppSettings.shared.replyLengthSince = Date().timeIntervalSince1970
        AppSettings.shared.replyLengthShown = [:]
    }
}
