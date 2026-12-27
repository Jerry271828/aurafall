import Foundation
import Testing
@testable import Aurafall

@Test func byeInAnyLanguage() {
    let jarvis = WakeName("Jarvis")
    for text in ["拜拜", "拜拜！", "再见。", "再見", "拜拜 Jarvis", "拜拜，贾维斯。", "拜拜加维斯", "好的，拜拜", "谢谢，再见！", "拜拜啦", "Bye Jarvis"] { #expect(jarvis.isGoodbye(text), "\(text)") }
    for text in ["跟小明说拜拜", "再见面的时候提醒我", "写一封再见的邮件", "拜托", "你好", "贾维斯", "Jarvis", "", "好的", "谢谢"] { #expect(!jarvis.isGoodbye(text), "\(text)") }
    #expect(WakeName("Nova").isGoodbye("拜拜 Nova") && !WakeName("Nova").isGoodbye("拜拜 Tom"))
}

@Test func theNameAloneIsEnoughOnceAGreetingWasHeard() {
    let jarvis = WakeName("Jarvis")
    for text in ["Say Jarvis.", "Niha Jarvis", "Hi Jarvis", "Jervis", "Hey, jar vis"] { #expect(jarvis.isIn(text), "\(text)") }
    for text in ["The jar is high", "Hi Travis", "High jars of jam", "", "Hi Charlie", "Okay."] { #expect(!jarvis.isIn(text), "\(text)") }
}

extension SharedAgentTests {
    @MainActor @Test func oldHandsFreeRequestsAreRejected() async throws {
        let scene = try await PhoneScene()
        defer { scene.end() }
        let phone = try scene.pair()
        let wav = Wave.encode([0.1, 0.1], rate: 16_000)
        let headers = ["X-Request-ID": UUID().uuidString, "Content-Type": "audio/wav", "X-Name-Ends": "850"]
        let answer = try await scene.ask("POST", "/v1/say", phone.token, headers, wav)
        #expect(answer.status == 410)
        #expect(scene.requests.isEmpty)
    }

    /// Anybody near a locked phone can say "Hi Jarvis", but not yes. A no is harmless.
    @MainActor @Test func aLockedPhoneCantSayYes() async throws {
        for (words, status, isDone) in [("yes", "locked", false), ("go ahead", "locked", false), ("no", "accepted", true)] {
            let scene = try await PhoneScene()
            defer { scene.end() }
            let phone = try scene.pair()
            scene.link.origin = phone.id
            let waiting = Task { await scene.session.confirm("Send this to Sam", seconds: 4) }
            while scene.session.confirmID == nil { try await Task.sleep(for: .milliseconds(5)) }
            scene.link.hear = { _ in words }
            let answer = try await scene.ask("POST", "/v1/say", phone.token, ["X-Request-ID": UUID().uuidString, "Content-Type": "audio/wav", "X-Locked": "1"], Wave.encode([0.1, 0.1], rate: 16_000))
            #expect(answer.json["status"] as? String == status, "\(words)")
            #expect((scene.session.confirmID == nil) == isDone, "\(words)")
            if !isDone { scene.session.resolveConfirm(false) }
            #expect(await waiting.value == false)
        }
    }
}

/// Whether the Mac agrees with the phone about the name, on recordings that the phone's model took for it. Lines: file, ms, wake or near, voice, words.
/// Opt-in: AURAFALL_NAMED=list.tsv swift test --filter e2eNameIsHeardAgain
@MainActor @Test(.enabled(if: ProcessInfo.processInfo.environment["AURAFALL_NAMED"] != nil))
func e2eNameIsHeardAgain() async throws {
    #expect(await Dictation.shared.load())
    let list = try String(contentsOfFile: ProcessInfo.processInfo.environment["AURAFALL_NAMED"]!, encoding: .utf8)
    var right = [String: (Int, Int)]()
    for line in list.split(separator: "\n") {
        let p = line.split(separator: "\t").map(String.init), samples = try #require(Wave.decode(Data(contentsOf: URL(filePath: p[0]))))
        let end = min((Int(p[1])! + 150) * 16, samples.count), text = await Dictation.shared.transcribe(Array(samples[..<end])) ?? ""
        let isName = WakeName("Jarvis").isIn(text) && !WakeName("Jarvis").isGoodbye(text), group = p[2] + " " + p[4]
        right[group, default: (0, 0)].0 += isName ? 1 : 0
        right[group, default: (0, 0)].1 += 1
        if isName != (p[2] == "wake") { print("NAMED\t\(p[2])\t\(p[3])\t\(p[4])\t→\t\(text)") }
    }
    for (group, count) in right.sorted(by: { $0.key < $1.key }) { print("COUNT\t\(group)\t\(count.0)/\(count.1) taken for the name") }
}
