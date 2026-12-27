import AppKit
import ScreenCaptureKit
import CoreImage

/// Keep one surface. Never enqueue images on the main actor or encode unrequested frames.
final class LiveFrames: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
    struct Key: Equatable {
        let display: CGDirectDisplayID
        let bounds: CGRect
        let width: Int, height: Int
        let apps: Set<pid_t>
    }

    struct Frame: @unchecked Sendable {
        let buffer: CVPixelBuffer
        let at: Double
        let revision: UInt64
    }

    static func fresh(at: Double, after: Double, now: Double) -> Bool {
        at >= after && now >= at && now - at <= 0.125
    }

    let key: Key
    private let lock = NSLock()
    private var frame: Frame?
    private var closed = false
    private var revision: UInt64 = 0
    private var stream: SCStream?
    private let queue = DispatchQueue(label: "aurafall.frames", qos: .userInitiated)
    static var now: Double { CMClockGetTime(CMClockGetHostTimeClock()).seconds }

    @MainActor init(key: Key, filter: SCContentFilter) throws {
        self.key = key
        super.init()
        let config = SCStreamConfiguration()
        config.width = key.width
        config.height = key.height
        config.pixelFormat = kCVPixelFormatType_32BGRA
        config.minimumFrameInterval = CMTime(value: 1, timescale: 12)
        config.queueDepth = 3
        config.showsCursor = true
        let stream = SCStream(filter: filter, configuration: config, delegate: self)
        try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
        self.stream = stream
        stream.startCapture { [weak self] error in
            if error != nil { self?.invalidate() }
        }
    }

    @MainActor func stop() {
        invalidate()
        stream?.stopCapture(completionHandler: nil)
        stream = nil
    }

    private func invalidate() { lock.withLock { closed = true; frame = nil } }
    func stream(_ stream: SCStream, didStopWithError error: Error) { invalidate() }

    func latest(after: Double) -> Frame? {
        lock.withLock {
            guard let frame, Self.fresh(at: frame.at, after: after, now: Self.now) else { return nil }
            return frame
        }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen, sample.isValid,
              let info = (CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]])?.first,
              let raw = info[.status] as? Int, let status = SCFrameStatus(rawValue: raw) else { return }
        lock.withLock {
            guard !closed else { return }
            let at = sample.presentationTimeStamp.seconds
            guard status == .complete, let buffer = sample.imageBuffer,
                  CVPixelBufferGetWidth(buffer) == key.width, CVPixelBufferGetHeight(buffer) == key.height else {
                if status != .idle { frame = nil }
                return
            }
            // Missing metadata is a full update. Changes accumulate even between requests.
            if frame == nil || (info[.dirtyRects] as? NSArray)?.count != 0 { revision &+= 1 }
            frame = Frame(buffer: buffer, at: at, revision: revision)
        }
    }
}

enum ScreenJPEG {
    private static let context = CIContext(options: [.cacheIntermediates: false])
    static func encode(_ image: CGImage, quality: Double) throws -> Data {
        guard let data = NSBitmapImageRep(cgImage: image).representation(using: .jpeg, properties: [.compressionFactor: quality]) else {
            throw ToolError.failed("Could not encode screenshot")
        }
        return data
    }
    static func encode(_ frame: LiveFrames.Frame, quality: Double) throws -> Data {
        let input = CIImage(cvPixelBuffer: frame.buffer)
        guard let image = context.createCGImage(input, from: input.extent) else { throw ToolError.failed("No screen image") }
        return try encode(image, quality: quality)
    }
}
