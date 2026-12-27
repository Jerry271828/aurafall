import AVFoundation
import Foundation
import Testing
@testable import Aurafall

/// Point AURAFALL_BOUNDARIES at a folder of LibriSpeech speaker directories (16 kHz mono).
/// Enrollment and requests use disjoint clips. Score the first live endpoint, not a later correction.
@MainActor @Test(.enabled(if: ProcessInfo.processInfo.environment["AURAFALL_BOUNDARIES"] != nil))
func recordedSpeakerBoundaries() async throws {
    let root = URL(fileURLWithPath: try #require(ProcessInfo.processInfo.environment["AURAFALL_BOUNDARIES"]))
    let files = FileManager.default
    let folders = try files.contentsOfDirectory(at: root, includingPropertiesForKeys: nil).filter(\.hasDirectoryPath).sorted { $0.path < $1.path }
    try #require(folders.count >= 2)
    let clips = try folders.map { folder -> [[Float]] in
        let paths = try #require(files.enumerator(at: folder, includingPropertiesForKeys: nil))
        var clips: [[Float]] = []
        for url in paths.compactMap({ $0 as? URL }).filter({ $0.pathExtension == "flac" }).sorted(by: { $0.path < $1.path }) {
            let file = try AVAudioFile(forReading: url)
            try #require(file.processingFormat.sampleRate == 16000 && file.processingFormat.channelCount == 1)
            let buffer = try #require(AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: AVAudioFrameCount(file.length)))
            try file.read(into: buffer)
            let samples = Array(UnsafeBufferPointer(start: buffer.floatChannelData![0], count: Int(buffer.frameLength)))
            guard let start = VoiceCheck.stretches(in: samples).first?.lowerBound, samples.count - start >= 48000 else { continue }
            clips.append(Array(samples[start..<start + 48000]))
            if clips.count == 8 { break }
        }
        try #require(clips.count == 8)
        return clips
    }
    let temp = files.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    defer { try? files.removeItem(at: temp) }
    let check = VoiceCheck(folder: temp)
    try #require(await check.load())
    var total = 0, accepted = 0, ended = 0, falseEnds = 0, lost = 0, leaked = 0, target = 0, foreign = 0
    var delays: [Double] = []
    for i in folders.indices {
        for profile in check.profiles { try check.forget(profile) }
        try await check.learn(Array(clips[i].prefix(4)), microphone: "Mac")
        for (j, gap) in [1600, 9600, 0, 6400].enumerated() {
            let control = j == 3
            let own = Array(clips[i][4 + j].prefix([40000, 28800, 36800, 32000][j]))
            let other = clips[control ? i : (i + 1) % clips.count][4 + (j + 1) % 4]
            let next = own.count + gap
            let samples = own + [Float](repeating: 0, count: gap) + other
            let ear = OwnWords(check)
            var heard = OwnWords.Heard(), stop = samples.count
            for end in Array(stride(from: 6400, to: samples.count, by: 6400)) + [samples.count] {
                heard = await ear.listen(to: Array(samples.prefix(end)))
                if heard.isOver { stop = end; break }
            }
            if control {
                if heard.isOver || heard.who != .owner { falseEnds += 1 }
                continue
            }
            total += 1
            if heard.who == .owner { accepted += 1 }
            if heard.isOver {
                ended += 1
                delays.append(Double(stop - next) / 16000)
            }
            let levels = AudioTap.levels(samples), kept = AudioTap.levels(heard.shares.first?.sound ?? [])
            let loud = VoiceCheck.loud(samples)
            for frame in levels.indices where levels[frame] > loud {
                let retained = kept.indices.contains(frame) && kept[frame] > levels[frame] / 3
                if frame * AudioTap.frame < own.count { target += 1; if !retained { lost += 1 } }
                if frame * AudioTap.frame >= next { foreign += 1; if retained { leaked += 1 } }
            }
            #expect(stop >= next, "Premature cutoff for speaker \(i), recording \(j)")
            print("TURN", i, j, heard.who, heard.isOver ? Double(stop - next) / 16000 : -1)
        }
    }
    #expect(target > 0 && foreign > 0)
    print("BOUNDARIES accepted \(accepted)/\(total), detected \(ended), same-speaker errors \(falseEnds)/\(clips.count), owner frames lost \(lost)/\(target), other frames kept \(leaked)/\(foreign), delays \(delays.sorted())")
}

@MainActor @Test func aHandoffNeedsSustainedEvidenceOnBothSides() {
    let loud = [Float](repeating: 1, count: 50), quiet = [Float](repeating: 0, count: 20)
    let suppressed = [Float](repeating: 0.1, count: loud.count)
    let input = loud + quiet + loud
    #expect(OwnWords.handoff(original: input, filtered: loud + quiet + suppressed, loud: 0.2) == 55 * AudioTap.frame)
    #expect(OwnWords.handoff(original: input, filtered: input, loud: 0.2) == nil)
    #expect(OwnWords.handoff(original: loud, filtered: suppressed, loud: 0.2) == nil)
    #expect(OwnWords.handoff(original: loud + loud + loud, filtered: loud + suppressed + loud, loud: 0.2) == nil)
    #expect(OwnWords.handoff(original: loud + loud, filtered: loud + Array(suppressed.prefix(40)) + Array(loud.prefix(10)), loud: 0.2) == nil)
    #expect(OwnWords.handoff(original: loud, filtered: Array(loud.prefix(40)) + Array(suppressed.prefix(10)), loud: 0.2) == nil)
}

@MainActor @Test func aPauseAloneCannotEndASpeakerTurn() {
    let speech = [Float](repeating: 1, count: 75)
    let pause = [Float](repeating: 0, count: 6)
    #expect(OwnWords.pauseBoundary(speech + pause, loud: 0.2) == nil)
    #expect(OwnWords.pauseBoundary(speech + pause + Array(speech.prefix(10)), loud: 0.2) == nil)
    #expect(OwnWords.pauseBoundary(speech + pause + speech, loud: 0.2) == 78 * AudioTap.frame)
}

@MainActor @Test func ambiguousClipsRequireAConsistentSpeakerChange() {
    #expect(OwnWords.changedSpeaker(before: 0.65, after: 0.2, similarity: 0.18, suppressed: false, duration: 1.2))
    #expect(!OwnWords.changedSpeaker(before: 0.65, after: 0.2, similarity: 0.18, suppressed: false, duration: 0.5))
    #expect(!OwnWords.changedSpeaker(before: 0.65, after: 0.2, similarity: 0.6, suppressed: true, duration: 1.2))
    #expect(!OwnWords.changedSpeaker(before: 0.4, after: 0.2, similarity: 0.18, suppressed: false, duration: 1.2))
}
