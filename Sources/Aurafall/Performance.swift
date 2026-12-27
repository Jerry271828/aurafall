import AppKit
import os

/// Only fixed event names and durations reach Instruments. No user data.
enum Performance {
    static let trace = OSSignposter(subsystem: "app.aurafall", category: "Latency")
    static func span(_ name: StaticString) -> () -> Void {
        let state = trace.beginInterval(name, id: trace.makeSignpostID())
        return { trace.endInterval(name, state) }
    }
}

/// Wake on accessibility events, with bounded polling for apps that omit them.
@MainActor
enum Readiness {
    static func wait(for app: NSRunningApplication, seconds: Double, until ready: () -> Bool) async -> Bool {
        if ready() { return true }
        let pid = app.processIdentifier
        var observer: AXObserver?
        let (events, sink) = AsyncStream<Void>.makeStream(bufferingPolicy: .bufferingNewest(1))
        let token = Wake(sink)
        guard AXIsProcessTrusted(), AXObserverCreate(pid, { _, _, _, pointer in
            if let pointer { Unmanaged<Wake>.fromOpaque(pointer).takeUnretainedValue().sink.yield() }
        }, &observer) == .success, let observer else {
            return await AppControl.waitUntil(seconds, ready)
        }
        let source = AXObserverGetRunLoopSource(observer)
        let element = AX.app(pid, timeout: 0.05)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        for event in [kAXApplicationActivatedNotification, kAXFocusedWindowChangedNotification, kAXWindowCreatedNotification, kAXFocusedUIElementChangedNotification] {
            AXObserverAddNotification(observer, element, event as CFString, Unmanaged.passUnretained(token).toOpaque())
        }
        let deadline = ContinuousClock.now + .seconds(seconds)
        let timer = Task {
            while !Task.isCancelled {
                try await Task.sleep(for: .milliseconds(30))
                sink.yield()
            }
        }
        defer {
            timer.cancel()
            CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes)
            sink.finish()
            withExtendedLifetime((observer, token)) {}
        }
        sink.yield()
        for await _ in events {
            if Task.isCancelled || Tools.isStopped { return false }
            if ready() { return true }
            if ContinuousClock.now >= deadline { break }
        }
        return false
    }

    private final class Wake {
        let sink: AsyncStream<Void>.Continuation
        init(_ sink: AsyncStream<Void>.Continuation) { self.sink = sink }
    }
}
