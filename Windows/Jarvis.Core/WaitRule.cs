using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// What a wait looks for in a window's text.
public static class WaitRule
{
    /// `until` for "the command just typed has finished".
    public const string Prompt = "prompt";

    /// Splits a terminal's text at the last place `typed` appears: the prompt in front of it, and everything after it. Null if it isn't there.
    public static (string Prompt, string Output)? Echo(string typed, string text)
    {
        var command = typed.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "";
        if (command.Length is 0 or > 2000) return null;
        // Terminals may break a long command over several lines.
        var pattern = string.Join(@"\r?\n?", command.Select(c => c == ' ' ? @"\s+" : Regex.Escape(c.ToString())));
        Match match;
        try { match = Regex.Match(text, pattern, RegexOptions.RightToLeft | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(300)); } catch (RegexMatchTimeoutException) { return null; }
        if (!match.Success) return null;
        int line = text.LastIndexOf('\n', Math.Max(0, match.Index - 1)) + 1;
        return (match.Index == 0 ? "" : text[Math.Min(line, match.Index)..match.Index].Trim(), text[(match.Index + match.Length)..]);
    }

    /// Whether the last line is the prompt again. It can change with the folder, so sharing its beginning is enough.
    public static bool IsPromptBack((string Prompt, string Output) echo)
    {
        var last = echo.Output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        if (last is null || echo.Prompt.Length == 0) return false;
        if (last == echo.Prompt) return true;
        // PowerShell: "PS C:\Users\sam>", cmd: "C:\Users\sam>".
        return echo.Prompt.EndsWith('>') && last.EndsWith('>') && last.Split(' ', '\\')[0] == echo.Prompt.Split(' ', '\\')[0];
    }

    public static bool Has(string until, string text) =>
        until.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(part => text.Contains(part, StringComparison.CurrentCultureIgnoreCase));
}
