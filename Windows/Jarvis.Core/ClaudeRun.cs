using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Jarvis.Core;

/// A Claude Code that gets one task and ends with its answer, apart from the one that answers in the bar.
public static class ClaudeRun
{
    /// A plain question. It has no tools, so whatever stands in the text can't make it do anything.
    public static readonly string[] Question = ["-p", "--setting-sources", "project", "--strict-mcp-config", "--disable-slash-commands", "--no-session-persistence",
        "--model", "sonnet", "--effort", "low", "--tools", "", "--system-prompt", "Answer directly and briefly in plain text."];
    /// The same, for the small model.
    public static readonly string[] SmallQuestion = [.. Question.Select(a => a == "sonnet" ? "haiku" : a)];
    /// Works on code in a folder. "auto" lets it run tests but still blocks risky commands.
    public static readonly string[] Coding = ["-p", "--setting-sources", "project", "--strict-mcp-config", "--model", "sonnet", "--effort", "medium", "--permission-mode", "auto"];

    public sealed record Outcome(bool IsOk, string Output, string Errors);

    public static ProcessStartInfo Prepared(string path, IEnumerable<string> arguments, string folder, Settings settings, IKeyStore keys)
    {
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        Service.Prepare(start.Environment, settings, keys);
        start.Environment["CLAUDE_CODE_DISABLE_TERMINAL_TITLE"] = "1";
        return start;
    }

    /// Runs it to the end. The task goes in on its input, never as an argument, so that its text can't be read as a flag. Cancelled, it is ended with all it started.
    public static async Task<Outcome> Run(ProcessStartInfo start, string task, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("it didn't start");
        using var ending = stop.Register(() => { try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException) { } });
        // Both are read while the task is written: it can fill either before it reads.
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.StandardInput.WriteAsync(task);
            process.StandardInput.Close();
        }
        catch (IOException) { }   // it has ended already, and what it wrote says why
        await process.WaitForExitAsync(CancellationToken.None);
        stop.ThrowIfCancellationRequested();
        static string Plain(string text) => text.Replace("\r\n", "\n").Trim();
        return new(process.ExitCode == 0, Plain(await output), Plain(await errors));
    }

    /// One question to a fresh Claude without tools.
    public static async Task<string> Ask(string question, bool isSmall, string folder, Settings settings, IKeyStore keys, CancellationToken stop, TimeSpan? patience = null, string? instructions = null)
    {
        var path = ClaudeCode.Find(settings.ClaudePath) ?? throw new ToolException(ClaudeCode.Missing);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(patience ?? TimeSpan.FromSeconds(120));
        Directory.CreateDirectory(folder);
        var start = Prepared(path, [.. (isSmall ? SmallQuestion : Question).SkipLast(1), instructions ?? Question[^1]], folder, settings, keys);
        start.Environment["CLAUDE_CODE_DISABLE_CLAUDE_MDS"] = "1";
        Outcome outcome;
        try { outcome = await Run(start, question, limit.Token); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new ToolException("Claude took too long to answer."); }
        catch (Exception e) when (e is IOException or Win32Exception) { throw new ToolException("Claude Code couldn't be started: " + e.Message); }
        return outcome.IsOk ? outcome.Output : throw new ToolException(ClaudeCode.Explain(outcome.Output.Length > 0 ? outcome.Output : outcome.Errors));
    }
}
