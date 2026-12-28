using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// A request Claude carried out with one fixed list of steps, so that the same words can be done again at once, without Claude.
public sealed record Routine(string Words, string Steps, string Say, string? Front = null)
{
    public JsonArray List() => JsonNode.Parse(Steps) as JsonArray ?? [];
}

/// The requests that can be repeated. They hold what the user asked and are kept beside the settings, on this PC only.
/// A repeated step passes the same checks as any other: what needs a yes is refused, and then Claude does the request as usual.
public sealed partial class Routines
{
    private const int Limit = 40;
    private static readonly HashSet<string> openers = ["open_app", "open_url", "browser_navigate", "window_action"];
    private static readonly HashSet<string> repeatable = [.. openers, "press_keys", "type_text", "wait", "set_status"];

    /// Words that point at something said or shown just then, which will be something else next time.
    [GeneratedRegex(@"\b(?:this|that|these|those|here|same|again|another|other|instead)\b|[这那再又另呢嗰]|头先|啱啱|同样|一样|其他|其它|别的|刚才|上次", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pointing();
    /// Things Claude should look at every time.
    [GeneratedRegex(@"\b(?:rm|del|rd|rmdir|erase|remove-item|format|diskpart|sudo|runas|delete|drop|reset|commit|push|publish|deploy|merge|kill|taskkill|stop-process|shutdown|send|submit|pay|buy)\b|删|提交|推送|发布|部署|合并|重置|发送|发俾|发畀|寄|支付|购买", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Risky();
    [GeneratedRegex(@"^(?:(?:um+|uh+|ok(?:ay)?|hey|jarvis|now|so|please|just|(?:can|could|would|will)\s+you|i\s+want(?:\s+you)?\s+to|i\s+need\s+you\s+to|let'?s)[\s,]+)+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Lead();
    [GeneratedRegex(@"(?:[\s,]+(?:please|for\s+me|now|thanks|thank\s+you))*[\s,.!?]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Trail();
    [GeneratedRegex(@"^\W*(?:no|nope|wrong|not|undo|that'?s\s+(?:not|wrong)|that\s+(?:is\s+(?:not|wrong)|didn'?t))\b|^(?:不对|不是|错了|撤销|搞错)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Complaint();
    public static bool IsComplaint(string text) => Complaint().IsMatch(text);

    private readonly string? file;
    private List<Routine> saved = [];
    public Routines(string? folder)
    {
        if (folder is null) return;
        file = Path.Combine(folder, "routines.json");
        try { saved = JsonSerializer.Deserialize<List<Routine>>(File.ReadAllText(file)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }
    public int Count => saved.Count;

    /// The request without the "hey, can you" and "please" around it.
    public static string Core(string request) => Trail().Replace(Lead().Replace(request.Trim(), ""), "");
    /// Letters and digits only, so that punctuation and "please" don't matter.
    private static string Plain(string request) =>
        string.Join(' ', new string([.. Core(request).ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// Claude judges whether steps can be repeated; these rules catch what it may overlook.
    public static bool IsSafe(string request, JsonArray steps)
    {
        if (steps.Count is 0 or > Tools.MostSteps || Pointing().IsMatch(request)) return false;
        List<(string Name, JsonObject Arguments)> list;
        try { list = [.. steps.Select(ToolCatalog.Step)]; } catch (ToolException) { return false; }
        // Otherwise it would act on whatever happens to be in front.
        if (!openers.Contains(list[0].Name) || !list.All(s => repeatable.Contains(s.Name))) return false;
        if (list.Any(s => s.Name == "window_action" && s.Arguments.Text("action") is "close")) return false;
        return !list.Any(s => s.Arguments.Any(a => a.Value is JsonValue v && v.TryGetValue(out string? text) && Risky().IsMatch(text)));
    }

    /// Steps without a target of their own only make sense in the app they were made for.
    private static bool DependsOnFront(JsonArray steps)
    {
        foreach (var (name, arguments) in steps.Select(ToolCatalog.Step))
            switch (name)
            {
                case "open_app": return false;
                case "window_action": return string.IsNullOrEmpty(arguments.Text("app"));
                case "browser_navigate" or "open_url": return true;
            }
        return false;
    }

    public Routine? Find(string request, string? front)
    {
        var words = Plain(request);
        if (words.Length == 0 || saved.FirstOrDefault(r => r.Words == words) is not { } found) return null;
        JsonArray steps;
        try { steps = found.List(); } catch (JsonException) { return null; }
        // Looked at again: the rules may have become stricter since.
        if (!IsSafe(request, steps)) return null;
        return DependsOnFront(steps) && (front is null || PasswordApps.Has(front) || !front.Equals(found.Front, StringComparison.OrdinalIgnoreCase)) ? null : found;
    }

    public void Learn(string request, JsonArray steps, string say, string? front)
    {
        var words = Plain(request);
        if (words.Length == 0 || !IsSafe(request, steps)) return;
        bool depends = DependsOnFront(steps);
        if (depends && (front is null || PasswordApps.Has(front))) return;
        saved = [.. saved.Where(r => r.Words != words).Append(new(words, steps.ToJsonString(), say, depends ? front : null)).TakeLast(Limit)];
        Save();
    }

    public void Forget(string request)
    {
        var words = Plain(request);
        if (saved.RemoveAll(r => r.Words == words) > 0) Save();
    }
    public void ForgetAll() { saved = []; Save(); }

    private void Save()
    {
        if (file is null) return;
        try
        {
            if (saved.Count == 0) { File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".new", JsonSerializer.Serialize(saved));
            File.Move(file + ".new", file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // then it is only known until Jarvis is closed
    }
}
