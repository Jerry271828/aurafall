import AppKit

/// A request Claude carried out with one fixed list of steps, so the same words can be done again at once, without Claude.
struct Routine {
    let request: String, steps: [[String: Any]], say: String

    private static let key = "routines", limit = 40
    private static let openers: Set<String> = ["open_app", "activate_app", "open_url", "browser_navigate", "window_action"]
    private static let repeatable = openers.union(["press_keys", "type_text", "wait", "set_status"])
    /// Words that point at something said or shown just then, which will be something else next time.
    private static let pointing = #"\b(?:this|that|these|those|here|same|again|another|other|instead)\b|[这那再又另呢嗰]|头先|啱啱|同样|一样|其他|其它|别的|刚才|上次"#
    /// Things Claude should look at every time.
    private static let risky = #"\b(?:rm|sudo|delete|drop|reset|commit|push|publish|deploy|merge|kill)\b|删|提交|推送|发布|部署|合并|重置|发送|发俾|发畀|寄"#

    init(request: String, steps: [[String: Any]], say: String) { (self.request, self.steps, self.say) = (request, steps, say) }

    /// Claude judges whether steps can be repeated; these rules catch what it may overlook.
    @MainActor var isSafe: Bool {
        let tools = steps.map { $0["tool"] as? String ?? "" }
        guard let first = tools.first, tools.allSatisfy(Self.repeatable.contains), !Self.matches(Self.pointing, request) else { return false }
        // Otherwise it would act on whatever happens to be in front.
        guard Self.openers.contains(first) || QuickRoute.firstApp(in: request, appNamed: AppControl.installedName) != nil else { return false }
        return !steps.contains { step in
            (step["args"] as? [String: Any] ?? [:]).values.contains { ($0 as? String).map { Self.matches(Self.risky, $0) } ?? false }
        }
    }

    /// Without opening the sites that Aurafall opens itself for this request, which would leave two tabs.
    func steps(besides opened: [QuickRoute]) -> [[String: Any]] {
        func bare(_ url: String) -> String { url.lowercased().trimmingCharacters(in: ["/"]) }
        let sites = opened.compactMap { if case .openURL(let url) = $0 { bare(url.absoluteString) } else { nil } }
        return steps.filter { $0["tool"] as? String != "open_url" || !sites.contains(bare(($0["args"] as? [String: Any])?["url"] as? String ?? "")) }
    }

    /// In a chat that sends, in a terminal it runs.
    var pressesReturn: Bool {
        steps.contains { step in
            let args = step["args"] as? [String: Any] ?? [:]
            return (args["text"] as? String)?.contains(where: \.isNewline) == true || (args["keys"] as? String).map(QuickRoute.isReturn) == true
        }
    }

    private static func matches(_ pattern: String, _ text: String) -> Bool {
        text.range(of: pattern, options: [.regularExpression, .caseInsensitive]) != nil
    }

    /// Letters and digits only, so punctuation and "please" don't matter.
    private static func words(_ request: String) -> String {
        QuickRoute.core(request).lowercased().split { !$0.isLetter && !$0.isNumber }.joined(separator: " ")
    }

    // MARK: Kept between launches

    private static var saved: [[String: String]] {
        get { UserDefaults.app.array(forKey: key) as? [[String: String]] ?? [] }
        set { UserDefaults.app.set(newValue, forKey: key) }
    }
    static var count: Int { saved.count }

    static func find(_ request: String) -> Routine? {
        let said = words(request)
        guard !said.isEmpty, let match = saved.first(where: { $0["words"] == said }), let json = match["steps"], let say = match["say"],
              let steps = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [[String: Any]] else { return nil }
        return Routine(request: request, steps: steps, say: say)
    }

    /// Window and browser operations with implicit targets are only valid in
    /// the same foreground app. Revalidate old records against today's rules.
    var dependsOnFront: Bool {
        for step in steps {
            let args = step["args"] as? [String: Any]
            switch step["tool"] as? String {
            case "open_app", "activate_app": return false
            case "window_action": return (args?["app"] as? String)?.isEmpty != false
            case "browser_navigate": return (args?["browser"] as? String)?.isEmpty != false
            case "open_url": return true
            default: continue
            }
        }
        return false
    }

    @MainActor static func replay(_ request: String) -> Routine? {
        let said = words(request)
        guard !said.isEmpty, let match = saved.first(where: { $0["words"] == said }),
              let json = match["steps"], let say = match["say"],
              let steps = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [[String: Any]] else { return nil }
        let routine = Routine(request: request, steps: steps, say: say)
        guard routine.isSafe, routine.steps.count <= Tools.maxSteps else { return nil }
        if routine.dependsOnFront {
            guard let front = NSWorkspace.shared.frontmostApplication?.bundleIdentifier,
                  !PasswordApps.matches(front),
                  match["front"] == front else { return nil }
        }
        return routine
    }

    @MainActor static func learn(_ routine: Routine, front: String? = nil) {
        guard routine.isSafe, let json = try? JSONSerialization.data(withJSONObject: routine.steps) else { return }
        var entry = ["words": words(routine.request), "steps": String(decoding: json, as: UTF8.self), "say": routine.say]
        if routine.dependsOnFront {
            guard let front, !PasswordApps.matches(front) else { return }
            entry["front"] = front
        }
        forget(routine.request)
        saved = (saved + [entry]).suffix(limit)
    }

    static func forget(_ request: String) { saved = saved.filter { $0["words"] != words(request) } }
    static func forgetAll() { saved = [] }
}
