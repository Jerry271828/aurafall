using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// The user's own Claude Code: where it is, and whether it is signed in.
public static class ClaudeCode
{
    public enum State { Missing, SignedOut, Ready, Unknown }

    public const string InstallPage = "https://code.claude.com/docs/en/setup";
    public const string Missing = "Jarvis needs Claude Code, and it isn't on this PC yet. Install it, open it once and sign in. Then ask again.";
    public const string SignedOut = "Claude Code isn't signed in. Open a terminal, type claude, and sign in there. Then ask again.";
    public const string Offline = "I can't reach Claude. Check your internet connection, then ask again.";

    /// Where the installers put it. Only programs: a script would have to go through cmd.exe, which reads some characters as commands.
    public static IEnumerable<string> Places(Func<string, string?> variable, bool isWindows)
    {
        string name = isWindows ? "claude.exe" : "claude";
        if (variable(isWindows ? "USERPROFILE" : "HOME") is { Length: > 0 } home) yield return Path.Combine(home, ".local", "bin", name);
        var path = (variable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => f.Trim('"')).Where(Path.IsPathFullyQualified).ToList();
        foreach (var folder in path) yield return Path.Combine(folder, name);
        if (variable("LOCALAPPDATA") is { Length: > 0 } local) yield return Path.Combine(local, "Microsoft", "WinGet", "Links", name);
        // npm only puts scripts beside the folder that has the program.
        var npm = variable("APPDATA") is { Length: > 0 } roaming ? path.Append(Path.Combine(roaming, "npm")) : path;
        foreach (var folder in npm) yield return Path.Combine(folder, "node_modules", "@anthropic-ai", "claude-code", "bin", name);
    }

    /// `chosen`: the path from the settings, if there is one. Then only that counts.
    public static string? Find(string chosen = "")
    {
        if (chosen.Length > 0) return File.Exists(chosen) ? chosen : null;
        return Places(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows()).FirstOrDefault(File.Exists);
    }

    /// Asks Claude Code itself. Nothing about the account is kept or passed on.
    public static async Task<State> Check(string? path, CancellationToken stop = default)
    {
        if (path is null) return State.Missing;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { ArgumentList = { "auth", "status" }, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true })!;
            process.StandardInput.Close();
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
            patience.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                var errors = process.StandardError.ReadToEndAsync(patience.Token);
                var output = await process.StandardOutput.ReadToEndAsync(patience.Token);
                await errors;
                await process.WaitForExitAsync(patience.Token);
                return (JsonNode.Parse(output) as JsonObject)?["loggedIn"] is JsonValue v && v.TryGetValue(out bool isIn) ? isIn ? State.Ready : State.SignedOut : State.Unknown;
            }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); return State.Unknown; }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or JsonException or IOException or InvalidOperationException) { return State.Unknown; }
    }

    /// What went wrong, in words the user can do something with.
    public static string Explain(string problem, string? apiError = null)
    {
        bool Has(params string[] parts) => parts.Any(p => problem.Contains(p, StringComparison.OrdinalIgnoreCase));
        if (apiError is "no_response" or "connection_failed" || Has("unable to connect", "connection error", "ENOTFOUND", "ECONNREFUSED", "ETIMEDOUT", "fetch failed")) return Offline;
        if (Has("not logged in", "/login", "oauth token", "authentication_error", "invalid api key", "invalid bearer")) return SignedOut;
        if (Has("usage limit", "limit reached", "hit your limit", "out of extra usage")) return "Your Claude usage is used up for now. " + FirstLine(problem);
        return FirstLine(problem) is { Length: > 0 } line ? line : "Claude stopped without saying why. Please ask again.";
    }

    /// Claude Code ended in the middle of a request. Nothing it was doing goes on; the next request starts a new one.
    public static string Ended(string problem)
    {
        var known = Explain(problem);
        if (known is Offline or SignedOut || known.StartsWith("Your Claude usage", StringComparison.Ordinal)) return known;
        return FirstLine(problem) is { Length: > 0 } line
            ? $"Claude Code stopped unexpectedly ({line}), so I stopped too. You can ask again. If it keeps happening, open a terminal and type claude to see what is wrong."
            : "Claude Code stopped unexpectedly, so I stopped too. You can ask again.";
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 300 ? line[..300] + "…" : line;
    }
}
