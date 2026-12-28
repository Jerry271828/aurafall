using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// Puts right the names of coding tools, which speech recognition writes as ordinary words: "tell clawed code to…", "open chat GPT".
/// Only for what was spoken; typed words stay as they are.
public static class HeardNames
{
    /// What no other word looks like, and what is only Claude when it's someone to talk to: "clone", "claws", but not the Clock app, "close" or someone called Cloe.
    private const string Claude = "cl(?:aw|au|oa|ou|o)(?:e?d|de|sed|t|g)", MaybeClaude = @"cl(?!ose\b|ock|oe\b|over\b)(?:aw|au|oa|ou|o)\w{0,4}";
    /// Where a word like "cloud" or "codecs" can only be the name of someone to talk to or an app to open.
    private const string Before = @"((?:^in|\b(?:ask|tell|have|let|use|open(?:\s+up)?|launch|start|quit|close|into|(?:switch|go|back|over)\s+to|(?:ChatGPT|Codex|Cursor|Claude)\s+(?:and|or)))\s+)";
    private const string After = @"(?=\s*(?:$|[.,;:?!])|\s+(?:and|or|then|to|app|about|what|why|how|if|for|the\s+same|review|check|fix|write|explain|look|do)\b)";

    private static readonly (Regex Pattern, string Name)[] names = new (string, string)[]
    {
        (@"\bopen(?=chat\s?gpt)", "$0 "),
        (@"\b(?:ch|sh)\w{1,2}[td]\s*G\.?\s?[PBFT]\.?\s?[TDP]\b", "ChatGPT"),
        ($@"\b(?:{Claude}|claw|clothes?)[\s-]?code\b", "Claude Code"),
        ($@"{Before}(?:{MaybeClaude}|clock|close|plot|cold|cord|code)\s+code\b", "$1Claude Code"),
        (@"\bversus\s+code\b", "VS Code"),
        ($@"{Before}code?(?:cs|ks|x|\sx)\b{After}", "$1Codex"),
        ($@"{Before}{MaybeClaude}\b{After}", "$1Claude"),
        (@"\b(?:git|jit|get)[\s-]?hub\b", "GitHub"),
        (@"\bver(?:s[aei]l{1,2}e?|cell)\b", "Vercel"),
        (@"(\bdeploy\w*\s+(?:on|to|in)\s+)vess?el\b", "$1Vercel"),
        (@"\b[sz](?:u|oo)p(?:er|a|o)\s?base\b", "Supabase"),
        (@"\bpool(?=\s+requests?\b)", "pull"),
        (@"\b(?:note|no)\s+pad\b", "Notepad"),   // Windows' own editor, which small speech models take for two words
        (@"\blocal\s+host\b", "localhost"),
    }.Select(n => (new Regex(n.Item1, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled), n.Item2)).ToArray();

    public static string Correct(string heard) => names.Aggregate(heard, (text, n) => n.Pattern.Replace(text, n.Name));
}
