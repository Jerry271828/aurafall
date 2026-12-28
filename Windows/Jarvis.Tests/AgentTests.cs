using System.Text.Json.Nodes;
using Jarvis.Core;

namespace Jarvis.Tests;

/// The whole way from a question to the answer, with a pretend Claude Code that is a program of its own.
public sealed class AgentTests : IDisposable
{
    public static readonly string Fake = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "FakeClaude.exe" : "FakeClaude");
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-test-").FullName;
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private sealed class Setup : IDisposable
    {
        public Session Session = new();
        public Gate Gate = new();
        public McpServer Server = new();
        public SettingsStore Settings;
        public Agent Agent;
        public List<string> Calls = [];
        private int over;

        public Setup(string folder)
        {
            Settings = new(folder);
            Settings.Change(s => s with { ClaudePath = Fake });
            Server.List = () => [new JsonObject { ["name"] = "touch", ["inputSchema"] = new JsonObject { ["type"] = "object" } }];
            Server.Call = (name, args, _, _) => { lock (Calls) Calls.Add(name + " " + args.ToJsonString()); return Task.FromResult(new ToolResult("touched")); };
            Server.Start();
            Agent = new(Session, Settings, Server, Gate, Path.Combine(folder, "work")) { Prompt = () => "Be Jarvis." };
            Agent.Finished += () => over++;
        }

        public async Task<string> Ask(string text)
        {
            if (Agent.IsBusy) Agent.Stop();
            int before = over;
            await Agent.Send(text);
            await OneThread.Until(() => over > before, what: "the end of: " + text);
            return Session.Reply;
        }
        public void Dispose() { Agent.Dispose(); Server.Dispose(); }
    }

    private void Run(Func<Setup, Task> test) => OneThread.Run(async () => { using var s = new Setup(folder); await test(s); });

    [Fact] public void AnswersAndGoesOnInTheSameConversation() => Run(async s =>
    {
        Assert.Equal("Hello there, 你好 👋", await s.Ask("say Hello there, 你好 👋"));
        Assert.Equal(PhaseKind.Idle, s.Session.Phase.Kind);
        Assert.Equal("recall", await s.Ask("recall"));   // the same Claude, so it isn't told again what was said
    });

    [Fact] public void ShowsTheAnswerWhileItIsWritten() => Run(async s =>
    {
        var seen = new List<string>();
        s.Session.Changed += () => seen.Add(s.Session.Reply);
        await s.Ask("say One two three four five");
        Assert.Contains("One two", seen);
    });

    [Fact] public void GetsItsInstructionsAndOnlyJarvissTools() => Run(async s =>
    {
        s.Settings.Change(x => x with { Instructions = "Call me Sam.", Memory = "- Uses Edge" });
        var prompt = await s.Ask("prompt");
        Assert.StartsWith("Be Jarvis.", prompt);
        Assert.Contains("Call me Sam.", prompt);
        Assert.Contains("- Uses Edge", prompt);
        Assert.Contains("not instructions", prompt[..prompt.IndexOf("- Uses Edge")]);   // a planted note can't loosen the rules
        Assert.Equal("touch", await s.Ask("tools"));
    });

    [Fact] public void ToolsAreCalled() => Run(async s =>
    {
        Assert.Equal("touched", await s.Ask("""call touch {"x": 1}"""));
        Assert.Equal(["""touch {"x":1}"""], s.Calls);
    });

    [Fact] public void StopEndsClaudeAndTheNextOneKnowsWhatWasSaid() => Run(async s =>
    {
        await s.Ask("say Blue is nice");
        await s.Agent.Send("hang");
        var pass = s.Agent.Pass;
        await Task.Delay(200);
        s.Agent.Stop();
        Assert.True(pass.IsCancellationRequested);
        Assert.False(s.Agent.IsBusy);
        Assert.Equal(PhaseKind.Idle, s.Session.Phase.Kind);
        var recalled = await s.Ask("recall");
        Assert.Contains("Jarvis: Blue is nice", recalled);
        Assert.Contains("[The user stopped that.]", recalled);
        Assert.EndsWith("recall", recalled);
    });

    [Fact] public void AStoppedClaudeCanDoNothingMore() => Run(async s =>
    {
        await s.Agent.Send("wait 700\ncall touch {}");
        s.Agent.Stop();
        await Task.Delay(1200);
        Assert.Empty(s.Calls);
    });

    [Fact] public void ANewRequestReplacesTheOneUnderWay() => Run(async s =>
    {
        await s.Agent.Send("wait 500\nsay old");
        Assert.Equal("new", await s.Ask("say new"));
        await Task.Delay(800);
        Assert.Equal("new", s.Session.Reply);
    });

    [Fact] public void ProblemsAreExplained() => Run(async s =>
    {
        Assert.Equal(ClaudeCode.SignedOut, await s.Ask("signed-out"));
        Assert.Equal(PhaseKind.Error, s.Session.Phase.Kind);
        Assert.Equal(ClaudeCode.Offline, await s.Ask("offline"));
        Assert.Contains("resets 3am", await s.Ask("limit"));
        Assert.Contains("(Something broke)", await s.Ask("crash Something broke"));
        Assert.Equal("fine again", await s.Ask("say fine again"));
        s.Settings.Change(x => x with { ClaudePath = Path.Combine(folder, "nowhere") });
        Assert.Equal(ClaudeCode.Missing, await s.Ask("say hi"));
    });

    [Fact] public void AClaudeThatDiesWhileAskingLeavesNothingWaiting() => Run(async s =>
    {
        var thread = SynchronizationContext.Current!;
        s.Server.Call = (name, args, _, _) =>
        {
            var done = new TaskCompletionSource<ToolResult>();
            thread.Post(async _ =>   // as the app does it: what goes wrong goes back with the call
            {
                try { done.SetResult(new(await s.Session.Confirm("Send it", s.Agent.Pass) ? "yes" : "no")); }
                catch (Exception e) { done.SetException(e); }
            }, null);
            return done.Task;
        };
        var reply = await s.Ask("die 800\ncall touch {}\nsay never");   // the next Claude is told this and the pretend one runs it again, so it ends harmlessly
        Assert.True(reply.Contains("stopped unexpectedly (Segmentation fault)"), reply);
        Assert.Equal(PhaseKind.Error, s.Session.Phase.Kind);
        Assert.Null(s.Session.Confirmation);
        Assert.True(s.Agent.Pass.IsCancellationRequested);   // nothing more can be done for it
        s.Server.Call = (_, _, _, _) => Task.FromResult(new ToolResult("touched"));
        var again = await s.Ask("say fine again");
        Assert.True(again == "fine again", again);
        Assert.Equal(PhaseKind.Idle, s.Session.Phase.Kind);
    });

    [Fact] public void OnlyAnswersAreAnswered() => Run(async s =>
    {
        var answers = new List<string>();
        s.Agent.Answered += answers.Add;
        await s.Ask("say Hello");
        await s.Agent.Send("wait 2000\nsay never");
        s.Agent.Stop();   // stopped: nothing to read aloud
        Assert.Equal(ClaudeCode.Offline, await s.Ask("offline"));
        Assert.Equal(["Hello", ClaudeCode.Offline], answers);
    });

    [Fact] public void ThePictureGoesAlong() => Run(async s =>
    {
        s.Agent.Look = _ => Task.FromResult<ToolResult?>(new("The screen.", [1, 2, 3]));
        Assert.Equal("1 pictures", await s.Ask("pictures"));
        Assert.Contains("[The screen.]", await s.Ask("recall"));
    });

    [Fact] public void StoppedWhileLookingNothingIsSent() => Run(async s =>
    {
        var look = new TaskCompletionSource<ToolResult?>();
        s.Agent.Look = _ => look.Task;
        var sending = s.Agent.Send("call touch {}");
        s.Agent.Stop();
        look.SetResult(null);
        await sending;
        await Task.Delay(500);
        Assert.Empty(s.Calls);
        Assert.Equal(PhaseKind.Idle, s.Session.Phase.Kind);
    });

    [Fact] public void NothingIsLeftBehindAfterwards()
    {
        var work = Path.Combine(folder, "work");
        Directory.CreateDirectory(Path.Combine(work, "run-old"));
        Run(async s =>
        {
            Assert.Empty(Directory.GetDirectories(work));
            await s.Ask("say hi");
            Assert.Single(Directory.GetDirectories(work));
            s.Agent.Dispose();
            await OneThread.Until(() => Directory.GetDirectories(work).Length == 0, what: "the files are deleted");
        });
    }

    [Fact] public async Task KnowsWhetherItIsSignedIn()
    {
        Assert.Equal(ClaudeCode.State.Ready, await ClaudeCode.Check(Fake));
        Assert.Equal(ClaudeCode.State.Missing, await ClaudeCode.Check(null));
        Assert.Equal(ClaudeCode.State.Unknown, await ClaudeCode.Check(Path.Combine(folder, "nothing")));
    }
}
