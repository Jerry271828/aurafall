import ActivityKit
import Foundation

/// Keeps what the Lock Screen and the Dynamic Island show up to date. iOS wants something there for as long as an app records without being open.
final class Island {
    private nonisolated(unsafe) var activity: Activity<TalkActivity>?   // can be used from anywhere, only its type doesn't say so
    private let (states, coming) = AsyncStream<TalkActivity.ContentState?>.makeStream(bufferingPolicy: .bufferingNewest(1))

    init() {
        Task {
            for old in Activity<TalkActivity>.activities where old.id != activity?.id { await old.end(nil, dismissalPolicy: .immediate) }   // from before iOS closed the app
            for await state in states {
                if let state { await activity?.update(Self.content(state)) } else {
                    nonisolated(unsafe) let ended = activity
                    activity = nil
                    await ended?.end(nil, dismissalPolicy: .immediate)
                }
            }
        }
    }

    var isAllowed: Bool { ActivityAuthorizationInfo().areActivitiesEnabled }

    /// Only possible while the app is open, or for someone who pressed a button elsewhere.
    func appear(_ state: TalkActivity.ContentState) {
        if let old = activity?.activityState, old != .dismissed, old != .ended { return }   // people can swipe it away
        activity = try? Activity.request(attributes: TalkActivity(), content: Self.content(state))
    }

    /// Nil takes it away.
    func show(_ state: TalkActivity.ContentState?) { coming.yield(state) }

    private static func content(_ state: TalkActivity.ContentState) -> ActivityContent<TalkActivity.ContentState> { .init(state: state, staleDate: .now + Phone.patience) }
}
