import AVFoundation
import Foundation
import Testing
@testable import Aurafall

@Test func hearsItsName() {
    #expect(WakeName("Story").rest(of: "History repeats itself") == nil)
    let jarvis = WakeName("Jarvis")
    for (heard, rest) in [("Hi Jarvis.", ""), ("Hey, Jarvis, open Chrome.", "open Chrome"), ("High Jervis", ""), ("Hello Jarvus scroll down", "scroll down"), ("Hi Jar vis, what's on my screen?", "what's on my screen"),
                          ("So I told them. Okay Jarvis open Notes", "open Notes"), ("Hi Jarvis. Hi Jarvis, undo that", "undo that")] {
        #expect(jarvis.rest(of: heard) == rest, "\(heard)")
    }
    for text in ["Jarvis is a film character", "Hi Travis", "Hey Marvin, lunch?", "Okay, jobs are done", "Hey drivers", "Hi James", "Okay, the service is down", "Hi there", "", "I said hi"] { #expect(jarvis.rest(of: text) == nil, "\(text)") }
    for (heard, rest) in [("Hijaravis.", ""), ("A Jarvis, open Cursor", "open Cursor"), ("I Jarvis.", ""), ("Ha Javis", ""), ("K. Jarvis", ""), ("I'm Jarvis", ""), ("Hey Jivas, open cursor.", "open cursor"), ("Hey Jivers.", ""), ("Hi Jabis", ""), ("Hajabis.", ""), ("Faye Jarvis.", "")] { #expect(jarvis.rest(of: heard) == rest, "\(heard)") }   // what some voices come out as
    #expect(WakeName("Nova").rest(of: "ANOVA, open cursor") == "open cursor" && WakeName("Friday").rest(of: "A Friday, open Cursor") == "open Cursor")
    for (name, text) in [("Friday", "A Friday would work"), ("Friday", "It was a Friday, I think"), ("Computer", "A computer is on the desk"), ("Max", "IMAX."), ("Jarvis", "A service, please"), ("Jarvis", "He drives.")] {
        #expect(WakeName(name).rest(of: text) == nil, "\(text)")
    }
    #expect(WakeName("Iron Man").rest(of: "hey iron man, open Slack") == "open Slack" && WakeName("Max").rest(of: "hi Mac") == nil && WakeName("Max").rest(of: "hi Max") == "")
    #expect(WakeName("  ").rest(of: "hi jarvis") == "" && WakeName("민지").rest(of: "hi 민지") == "")
}

@Test func byeIsOnlyGoodbye() {
    let jarvis = WakeName("Jarvis")
    for text in ["Bye.", "bye bye", "Goodbye, Jarvis!", "Okay, thanks, bye", "Bye Jervis", "Thank you so much, bye for now", "By.", "Buy Jarvis"] { #expect(jarvis.isGoodbye(text), "\(text)") }
    for text in ["Say bye to Maya", "Buy now", "Write goodbye in the note", "By the way", "Buy milk", "Jarvis", "Okay", "Thank you", "Buy that one", ""] { #expect(!jarvis.isGoodbye(text), "\(text)") }
    // Its name makes it clear, whatever else is said around it.
    for text in ["Bye Jarvis. So what were you saying?", "Okay thanks, bye Jarvis, I need to go", "Bye. Okay. Holy", "Goodbye Jervis", "Bye, Jeremy.", "Okay, bye Javit"] { #expect(jarvis.isGoodbye(text), "\(text)") }
    for text in ["Open Notes, bye Jarvis", "I think that was everything, goodbye Jarvis."] { #expect(!jarvis.isGoodbye(text) && jarvis.bye(in: text).isLast, "\(text)") }   // done first
    for text in ["Say bye to Jarvis", "Write bye Jarvis in the note", "Buy Jarvis a coffee", "It was made by Jarvis", "Bye Maya. Open Notes", "Say goodbye", "Hi Jarvis"] {
        #expect(!jarvis.isGoodbye(text) && !jarvis.bye(in: text).isLast, "\(text)")
    }
}

@Test func theNearestVoiceIsFoundAmongOthers() {
    func tone(_ seconds: Double, _ level: Float) -> [Float] { (0..<Int(seconds * Dictation.sampleRate)).map { level * sin(Float($0) * 0.3) } }
    let far = tone(2, 0.01), near = AudioTap.nearVoice(in: far + tone(0.5, 0.2) + tone(0.3, 0.01), latest: true)
    #expect(abs(Double(near.start) / Dictation.sampleRate - 1.9) < 0.05)   // a tenth of a second before it
    #expect(near.samples.first == 0 && near.samples.suffix(4000).allSatisfy { $0 == 0 })
    let twoParts = tone(0.5, 0.2) + tone(0.6, 0) + tone(0.4, 0.2)
    #expect(AudioTap.nearVoice(in: twoParts).start == 0 && AudioTap.nearVoice(in: twoParts, latest: true).start > 15_000)
    #expect(AudioTap.nearVoice(in: []).samples.isEmpty)
}

@Test func theMacsOwnMicrophoneCanBeChosen() throws {
    guard let own = Microphone.builtIn() else { return }   // a Mac mini has none
    let engine = AVAudioEngine()
    try engine.inputNode.auAudioUnit.setDeviceID(own)
    #expect(engine.inputNode.auAudioUnit.deviceID == own)
    #expect(Microphone.name(of: own)?.isEmpty == false && Microphone.name(of: nil) == AVCaptureDevice.default(for: .audio)?.localizedName)
}

/// "Hi Jarvis" to "bye" without a button, through the live pipeline, by several speakers. Without Claude. Opt-in: AURAFALL_E2E=1 swift test --filter e2eWakeByName
@MainActor @Test(.enabled(if: ProcessInfo.processInfo.environment["AURAFALL_E2E"] == "1"))
func e2eWakeByName() async throws {
    let session = Session.shared, voice = Voice.shared, settings = AppSettings.shared, path = settings.claudePath, silentClaude = try makeSilentClaude()
    (Agent.sharesScreen, settings.speakReplies, settings.claudePath, settings.wakeByName) = (false, false, silentClaude.path, true)
    let mac = PretendMac()
    Tools.standIn = { await mac.run($0, $1) }
    session.phase = .idle
    await Dictation.shared.load()
    Voice.isScreenLocked = { false }
    #expect(await voice.prepare())   // as the app does at launch
    voice.stop()
    voice.waitForName()
    defer {
        settings.wakeByName = false
        voice.updateStandby(); voice.stop(); Agent.shared.interrupt()
        (Tools.standIn, settings.speakReplies, settings.claudePath, settings.wakeName, session.phase) = (nil, true, path, WakeName.standard, .idle)
        try? FileManager.default.removeItem(at: silentClaude)
    }
    let format = AVAudioFormat(standardFormatWithSampleRate: 24_000, channels: 1)!, frames = 512
    /// Plays it with room noise in real time; returns when `isDone` first held, in seconds after the voice ended.
    /// The microphone also hears the sounds that Aurafall makes when it starts and stops listening.
    func say(_ parts: [(String, silence: Double)], by speaker: String, peak: Float? = nil, until isDone: () -> Bool) async throws -> Double? {
        let (samples, voiceEnd) = try audio(parts, by: speaker), began = Date()
        let gain = peak.map { $0 / max(0.001, samples.map { abs($0) }.max() ?? 0) } ?? 1
        var at: Double?, wasOn = session.micOn, chime: ArraySlice<Float> = []
        for n in 0..<samples.count / frames {
            let buffer = try #require(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(frames)))
            buffer.frameLength = AVAudioFrameCount(frames)
            if session.micOn != wasOn { (wasOn, chime) = (session.micOn, Chime.samples(session.micOn ? Chime.rising : Chime.falling, rate: 24_000)[...]) }
            for i in 0..<frames { buffer.floatChannelData![0][i] = samples[n * frames + i] * gain + (chime.popFirst() ?? 0) + Float.random(in: -0.002...0.002) }
            voice.tap.ingest(buffer)
            if at == nil, isDone() { at = Date().timeIntervalSince(began) - voiceEnd }
            try await Task.sleep(for: .seconds(max(0.001, Double((n + 1) * frames) / 24_000 - Date().timeIntervalSince(began))))
        }
        return at
    }
    func shown(_ time: Double?) -> String { time.map { String(format: "%+.2f", $0) } ?? "never" }
    // A loud conversation, a soft wake phrase, and a softer dismissal. Don't
    // let a missed wake count as a successful dismissal on a closed mic.
    if ProcessInfo.processInfo.environment["AURAFALL_SOFT_WAKE"] == "1" {
        settings.wakeName = "Jarvis"
        for speaker in ["Samantha", "Daniel", "Karen", "Junior"] {
            let chat = try await say([("We should meet on Tuesday", silence: 1.2)], by: speaker, peak: 0.8) { session.micOn }
            #expect(chat == nil)
            if session.micOn { voice.stop() }
            let woke = try await say([("Hi Jarvis", silence: 1.5)], by: speaker, peak: 0.055) { session.micOn }
            #expect(woke != nil, "Quiet wake by \(speaker)")
            if !session.micOn {
                _ = try await say([("Hi Jarvis", silence: 1.5)], by: speaker, peak: 0.7) { session.micOn }
            }
            try #require(session.micOn)
            let left = try await say([("Bye Jarvis", silence: 1.5)], by: speaker, peak: 0.035) { !session.micOn }
            #expect(left != nil, "Quiet dismissal by \(speaker)")
            print("SOFT", speaker, "hi", shown(woke), "bye", shown(left))
            if session.micOn { voice.stop() }
        }
        return
    }
    var misses = 0
    for (name, speakers) in [("Jarvis", ["Samantha", "Daniel", "Karen", "Junior"]), ("Friday", ["Rishi"])] {
        settings.wakeName = name
        for speaker in speakers {
            #expect(!session.micOn)
            let asked = session.transcript.filter { $0.hasPrefix("You:") }.count
            let chat = try await say([("we should meet on Tuesday and talk about the budget", silence: 1.2)], by: speaker) { session.micOn }
            let woke = try await say([("Hi \(name)", silence: 1.5)], by: speaker) { session.micOn }
            var before = mac.log.count
            let did = try await say([("scroll down", silence: 1.2)], by: speaker) { mac.log.count > before }
            let left = try await say([("bye", silence: 1.5)], by: speaker) { !session.micOn }
            before = mac.log.count
            let both = try await say([("Hey \(name), open Cursor", silence: 1.5)], by: speaker) { mac.log.count > before }   // in one breath
            let again = try await say([("okay thanks, bye \(name)", silence: 1.5)], by: speaker) { !session.micOn }
            print("WAKE\t\(name)\t\(speaker)\tchat \(shown(chat))\thi \(shown(woke))\tscroll \(shown(did))\tbye \(shown(left))\tin one breath \(shown(both))\tbye again \(shown(again))")
            misses += [woke, did, left, both, again].filter { $0 == nil }.count + (chat == nil ? 0 : 1)
            if session.micOn { voice.stop() }
            #expect(session.transcript.filter { $0.hasPrefix("You:") }.count == asked + 2, "\(session.transcript.suffix(6))")   // its own sounds are no requests
        }
    }
    #expect(misses == 0)
    // Dismiss by name alone, then wake again without pressing a button.
    settings.wakeName = "Jarvis"
    for speaker in ["Samantha", "Daniel"] {
        #expect(try await say([("Hi Jarvis", silence: 1.5)], by: speaker) { session.micOn } != nil)
        #expect(try await say([("Bye Jarvis", silence: 1.5)], by: speaker) { !session.micOn } != nil)
    }
    settings.wakeName = "Friday"
    // Locked while someone is talking to it: that isn't done any more, and it stops listening.
    #expect(try await say([("Hi Friday", silence: 1.5)], by: "Rishi") { session.micOn } != nil)
    let before = mac.log.count, asked = session.transcript.count
    Voice.isScreenLocked = { true }
    _ = try await say([("scroll down", silence: 1.5)], by: "Rishi") { false }
    #expect(mac.log.count == before && session.transcript.count == asked && !session.micOn)
    // A locked Mac doesn't listen to anyone, nor does one whose user has left.
    let isUserGone = Away.isUserGone
    defer { Away.isUserGone = isUserGone }
    for (locked, gone) in [(true, false), (false, true)] {
        (Voice.isScreenLocked, Away.isUserGone) = ({ locked }, { gone })
        #expect(try await say([("Hi Friday", silence: 1.5)], by: "Rishi") { session.micOn } == nil)
    }
}

/// A video or people across the room keep talking. Opt-in: AURAFALL_E2E=1 swift test --filter e2eOthersInTheRoom
@MainActor @Test(.enabled(if: ProcessInfo.processInfo.environment["AURAFALL_E2E"] == "1"))
func e2eOthersInTheRoom() async throws {
    let session = Session.shared, voice = Voice.shared, settings = AppSettings.shared, path = settings.claudePath, silentClaude = try makeSilentClaude()
    (Agent.sharesScreen, settings.speakReplies, settings.claudePath, settings.wakeByName, session.phase) = (false, false, silentClaude.path, true, .idle)
    let mac = PretendMac()
    Tools.standIn = { await mac.run($0, $1) }
    await Dictation.shared.load()
    Voice.isScreenLocked = { false }
    #expect(await voice.prepare())   // as the app does at launch
    voice.stop()
    voice.waitForName()
    defer {
        settings.wakeByName = false
        voice.updateStandby(); voice.stop(); Agent.shared.interrupt()
        (Tools.standIn, settings.speakReplies, settings.claudePath, session.phase) = (nil, true, path, .idle)
        try? FileManager.default.removeItem(at: silentClaude)
    }
    let far = try audio([("So the series isn't really about the war, it is about something more fundamental. Open Safari and look it up. Okay, thanks. Bye. And then she went home.", silence: 0.6),
                         ("The weather will stay dry until Thursday, and temperatures go up again at the weekend.", silence: 0.6)], by: "Daniel").samples
    let format = AVAudioFormat(standardFormatWithSampleRate: 24_000, channels: 1)!, frames = 512
    var right = 0
    for speaker in ["Samantha", "Karen", "Junior"] {
        let sent = session.transcript.count, near = try audio([("Hi Jarvis", silence: 4), ("scroll down", silence: 5), ("make the text on this page bigger", silence: 5), ("bye", silence: 2)], by: speaker).samples, began = Date()
        var wasOn = 0.0
        for n in 0..<near.count / frames {
            let buffer = try #require(AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(frames)))
            buffer.frameLength = AVAudioFrameCount(frames)
            for i in 0..<frames { let at = n * frames + i; buffer.floatChannelData![0][i] = near[at] + far[at % far.count] * 0.1 + Float.random(in: -0.001...0.001) }
            voice.tap.ingest(buffer)
            if session.micOn { wasOn = Double(n * frames) / 24_000 }
            if !session.isFree, n % 40 == 0 { Agent.shared.interrupt(); session.phase = .idle }   // this Claude never answers
            try await Task.sleep(for: .seconds(max(0.001, Double((n + 1) * frames) / 24_000 - Date().timeIntervalSince(began))))
        }
        let requests = session.transcript.dropFirst(sent).filter { $0.hasPrefix("You:") }.map { $0.dropFirst(4).trimmingCharacters(in: .whitespaces.union(.punctuationCharacters)).lowercased() }
        print("ROOM\t\(speaker)\t\(requests)\tlistened until \(String(format: "%.1f", wasOn)) of \(near.count / 24_000) s")
        #expect(!requests.contains { $0.contains("safari") || $0.contains("series") || $0.contains("weather") })
        right += ["scroll down", "make the text on this page bigger"].filter(requests.contains).count + (!session.micOn && wasOn > 13 ? 1 : 0)
        if session.micOn { voice.stop() }
    }
    print("ROOM right \(right) of 9")
    #expect(right >= 6)   // over other people's words a few get lost
}

/// How often is the name recognised, and does anything else ever sound like it? Opt-in: AURAFALL_E2E=1 swift test --filter e2eNameIsRecognized
@MainActor @Test(.enabled(if: ProcessInfo.processInfo.environment["AURAFALL_E2E"] == "1"))
func e2eNameIsRecognized() async throws {
    let speakers = ["Samantha", "Junior", "Grandpa (English (US))", "Daniel", "Karen", "Moira", "Tessa", "Rishi", "Tara", "Eddy (English (US))", "Flo (English (UK))", "Reed (English (US))", "Shelley (English (US))", "Kathy"]
    let names = ["Jarvis", "Friday", "Nova", "Computer"], talk = Said.all.map(\.words) + ["bye"]
    #expect(await Dictation.shared.load())
    await record(speakers.flatMap { speaker in (names.flatMap { ["Hi \($0)", "Hey \($0), open Cursor"] } + ["bye"]).map { (speaker, 175, $0) } })
    for name in names {
        var right = 0, all = 0
        for speaker in speakers {
            for (words, rest) in [("Hi \(name)", ""), ("Hey \(name), open Cursor", "open cursor")] {
                let heard = await Dictation.shared.transcribe(try spoken(words, by: speaker)) ?? ""
                all += 1
                if WakeName(name).rest(of: heard)?.lowercased() == rest { right += 1 } else { print("NAME missed\t\(speaker)\t\(words)\t→\t\(heard)") }
            }
        }
        print("NAME\t\(name)\t\(right)/\(all)")
        #expect(right * 10 >= all * 8, "\(name)")
    }
    var byes = 0
    for speaker in speakers {
        for words in talk {
            let heard = await Dictation.shared.transcribe(try spoken(words, by: speaker)) ?? ""
            for name in names where WakeName(name).rest(of: heard) != nil { Issue.record("\(name) heard in: \(heard)") }
            if WakeName("Jarvis").isGoodbye(heard) != (words == "bye") { print("BYE wrong\t\(speaker)\t\(words)\t→\t\(heard)") } else if words == "bye" { byes += 1 }
        }
    }
    print("BYE\t\(byes)/\(speakers.count)")
}

@Test func theSecondReadRequiresADirectAddress() {
    let name = WakeName("Jarvis")
    #expect(name.rest(of: "HiJarvis open Notes") == "open Notes")
    for phrase in ["ByeJarvis!", "GoodbyeJarvis", "Bye Jarvis", "Good bye Jervis", "Thanks, bye Jarvis"] {
        #expect(name.isNamedGoodbye(phrase), "\(phrase)")
    }
    for phrase in ["Bye", "Hi Jarvis", "Bye Travis", "write ByeJarvis in the note", "Buy Jarvis coffee", "By Jarvis I mean", "Open Notes, bye Jarvis"] {
        #expect(!name.isNamedGoodbye(phrase), "\(phrase)")
    }
}

@Test func aQuietNameHasHeadroomAndSilenceAroundIt() throws {
    let quiet = [Float](repeating: 0.0005, count: 16000)
    let name = (0..<12000).map { sin(Float($0) * 0.1) * 0.035 }
    let clear = try #require(AudioTap.clearName(in: quiet + name + quiet))
    #expect(clear.first == 0 && clear.last == 0)
    let peak = clear.map { abs($0) }.max() ?? 0
    #expect(peak > 0.3 && peak <= 0.66)
    let loud = name.map { $0 * 15 }
    let retry = try #require(AudioTap.nameRetry(in: loud + quiet + name + quiet))
    #expect(retry.start > loud.count)
    #expect(retry.samples.map { abs($0) }.max() == peak)
    #expect(AudioTap.nameRetry(in: loud + quiet.prefix(3000) + name) == nil)
    #expect(AudioTap.clearName(in: quiet) == nil)
    #expect(AudioTap.clearName(in: [0.5] + quiet) == nil)
    #expect(AudioTap.clearName(in: name + name + name) == nil)
}

@Test func aJoinedDismissalRequiresCorroboration() {
    let name = WakeName("Jarvis")
    #expect(name.confirmsFusedGoodbye("Bajabas.", retry: "Bajadas"))
    #expect(name.confirmsFusedGoodbye("Bijarvis", retry: "Bijarvis."))
    #expect(name.confirmsFusedGoodbye("Vajavas", retry: "Bajabas."))
    #expect(!name.confirmsFusedGoodbye("Vajavas", retry: "Vajavas."))
    for other in ["Bye", "Hi Jarvis", "Bajabas please", "Buy jeans", "Bad Jarvis", ""] {
        #expect(!name.confirmsFusedGoodbye("Bajabas", retry: other))
    }
    #expect(!name.confirmsFusedGoodbye("Bajadas", retry: "Bajadas"))
    #expect(!WakeName("Friday").confirmsFusedGoodbye("Bijarvis", retry: "Bijarvis"))
}

@Test func aQuietDismissalCanUseAnEarlierReadingOfTheSamePause() {
    let name = WakeName("Jarvis")
    #expect(name.confirmsQuietGoodbye(["Baja this", nil, "Bajabas"], retry: "Bajadas"))
    #expect(name.confirmsQuietGoodbye(["Vajavas", "Bajabas", nil], retry: "Vajavas"))
    #expect(!name.confirmsQuietGoodbye(["Bajabas", nil, "Bajabas"], retry: "Buy jeans"))
    #expect(!name.confirmsQuietGoodbye(["Bajadas", nil, nil], retry: "Bajadas"))
}
