using System.Text.Json.Nodes;
using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class StepReaderTests
{
    private static List<string> Read(string written, int size = 3)
    {
        var reader = new StepReader();
        return [.. written.Chunk(size).SelectMany(c => reader.Read(new(c))).Select(s => s.ToJsonString())];
    }

    [Theory] [InlineData(1)] [InlineData(3)] [InlineData(500)]
    public void FindsEachStepOnceItIsWhole(int size) =>
        Assert.Equal(["""{"open_app":"Notepad"}""", """{"type_text":"a } ] \u0022 b"}""", """{"wait":{"until":"x","seconds":2}}"""],
            Read("""{"look": false, "steps": [ {"open_app": "Notepad"}, {"type_text": "a } ] \" b"} ,{"wait": {"until": "x", "seconds": 2}}], "say": "Done"}""", size));

    [Fact] public void SaysNothingAboutAHalfStep() => Assert.Equal(["""{"open_app":"Notepad"}"""], Read("""{"steps": [{"open_app": "Notepad"}, {"type_text": "hel"""));

    [Theory]
    [InlineData("""{"other": [{"open_app": "Notepad"}]}""")]
    [InlineData("""{"steps": ["open_app", {"open_app": "Notepad"}]}""")]
    [InlineData("""{"x": {"steps": [{"open_app": "Notepad"}]}}""")]
    [InlineData("""[{"open_app": "Notepad"}]""")]
    [InlineData("""{"steps": [,{"open_app": "Notepad"}]}""")]
    public void AnythingUnusualWaits(string written) => Assert.Empty(Read(written));
}

/// Steps that begin while Claude is still writing pass the same checks as all others, and none is ever done twice.
public sealed class EarlyStepsTests : WithTools
{
    private static JsonObject Step(string json) => (JsonObject)JsonNode.Parse(json)!;
    private void Begin(string id, params string[] steps) { foreach (var s in steps) tools.Begin(Step(s), id, gate.Pass); }
    private Task<ToolResult> Finish(string id, params string[] steps) => tools.Call("do_steps", Step($$"""{"steps": [{{string.Join(",", steps)}}]}"""), gate.Pass, id);
    private const string A = """{"press_keys": "ctrl+a"}""", B = """{"press_keys": "ctrl+b"}""", C = """{"press_keys": "ctrl+c"}""";

    [Fact] public async Task EachIsDoneOnceAndInOrder()
    {
        Begin("1", A, B);
        await OneThread.Until(() => pc.Done.Count == 2, what: "both are done before the call");
        var result = await Finish("1", A, B, C);
        Assert.False(result.IsError, result.Text);
        Assert.Equal(["press Ctrl+A", "press Ctrl+B", "press Ctrl+C"], pc.Done);
        Assert.Contains("3. press_keys: Done.", result.Text);
        // What is still read of the same call afterwards has been done.
        Begin("1", A, B, C);
        await Task.Delay(100);
        Assert.Equal(3, pc.Done.Count);
        Assert.False((await Finish("2", A)).IsError);   // and the next call is a new one
        Assert.Equal(4, pc.Done.Count);
    }

    [Fact] public async Task WhatNeedsAYesIsRefusedToo()
    {
        pc.Open = [new(1, 1, "slack", "Sam", new(0, 0, 800, 600))];
        Begin("1", """{"press_keys": "enter"}""", A);
        var result = await Finish("1", """{"press_keys": "enter"}""", A);
        Assert.True(result.IsError);
        Assert.Contains("the user hasn't agreed", result.Text);
        Assert.Empty(pc.Done);   // nor what came after it
    }

    [Fact] public async Task StopEndsThemAtOnce()
    {
        var going = new TaskCompletionSource();
        pc.BeforeAct = () => pc.Done.Count == 0 ? Task.CompletedTask : going.Task;
        Begin("1", A, B, C);
        await OneThread.Until(() => pc.Done.Count == 1);
        var old = gate.Pass;
        gate.Shut();
        going.SetResult();
        await Assert.ThrowsAnyAsync<ToolException>(() => tools.Call("do_steps", Step($$"""{"steps": [{{A}},{{B}},{{C}}]}"""), old, "1"));
        await Task.Delay(300);
        Assert.Equal(["press Ctrl+A"], pc.Done);
        tools.Begin(Step(A), "1", old);   // nor can the stopped request begin anything
        // The next request isn't held up by it.
        pc.BeforeAct = null;
        Assert.False((await Finish("2", B)).IsError);
        Assert.Equal(["press Ctrl+A", "press Ctrl+B"], pc.Done);
    }

    [Fact] public async Task TheUsersHandsStopThem()
    {
        var going = new TaskCompletionSource();
        pc.BeforeAct = () => pc.Done.Count == 0 ? Task.CompletedTask : going.Task;
        var pass = gate.Pass;
        Begin("1", A, B);
        await OneThread.Until(() => pc.Done.Count == 1);
        takeover.Used(isOnJarvis: false);
        going.SetResult();
        await Task.Delay(300);
        Assert.True(pass.IsCancellationRequested);
        Assert.Equal(["press Ctrl+A"], pc.Done);
    }

    [Fact] public async Task ABrokenOffReplyIsntDoneTwice()
    {
        Begin("1", A);
        await OneThread.Until(() => pc.Done.Count == 1);
        var result = await Finish("2", A, B);   // the new attempt, which would press it again
        Assert.True(result.IsError);
        Assert.Contains("broke off after these steps had been done already", result.Text);
        Assert.Equal(["press Ctrl+A"], pc.Done);
        Assert.False((await Finish("3", B)).IsError);
        Assert.Equal(["press Ctrl+A", "press Ctrl+B"], pc.Done);
    }

    /// Two at once would each think they have the mouse to themselves.
    [Fact] public async Task AnotherCallHasToWaitUntilTheyAreOver()
    {
        var going = new TaskCompletionSource();
        Begin("1", A);
        await OneThread.Until(() => pc.Done.Count == 1);
        pc.BeforeAct = () => going.Task;
        var first = Finish("1", A, B);
        var second = await tools.Call("do_steps", Step($$"""{"steps": [{{C}}]}"""), gate.Pass, "2");
        Assert.Contains("Another call is still running", second.Text);
        tools.Begin(Step(C), "3", gate.Pass);
        going.SetResult();
        Assert.False((await first).IsError);
        await Task.Delay(100);
        Assert.Equal(["press Ctrl+A", "press Ctrl+B"], pc.Done);
    }

    [Fact] public async Task OtherStepsThanThoseThatBeganAreRefused()
    {
        Begin("1", A);
        var result = await Finish("1", B, C);
        Assert.True(result.IsError);
        Assert.Contains("not the ones that had begun", result.Text);
        Assert.Equal(["press Ctrl+A"], pc.Done);
    }

    [Fact] public async Task WithoutANumberForTheCallNothingBeginsEarly()
    {
        await Do(A);   // an older Claude Code, which doesn't tell
        Begin("1", B);
        await Task.Delay(100);
        Assert.Equal(["press Ctrl+A"], pc.Done);
    }

    [Fact] public async Task AMistakeStopsTheRest()
    {
        Begin("1", A, """{"fly": "away"}""", B);
        var result = await Finish("1", A, """{"fly": "away"}""", B);
        Assert.True(result.IsError);
        Assert.Contains("no action 'fly'", result.Text);
        Assert.Equal(["press Ctrl+A"], pc.Done);
    }
}

public sealed class RoutineTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-test-").FullName;
    public void Dispose() => Directory.Delete(folder, true);
    private static JsonArray Steps(string json) => (JsonArray)JsonNode.Parse(json)!;
    private const string Server = """[{"open_app": "Terminal"}, {"type_text": "npm run dev"}, {"press_keys": "enter"}, {"wait": {"until": "ready", "seconds": 30}}]""";

    [Fact] public void TheSameWordsAreFoundAgain()
    {
        var all = new Routines(folder);
        all.Learn("Start the dev server", Steps(Server), "It's running.", "notepad");
        var again = new Routines(folder);   // also after a restart
        Assert.Equal("It's running.", again.Find("Hey Jarvis, can you start the dev server please?", "chrome")?.Say);
        Assert.Null(again.Find("start the test server", "chrome"));
        again.Forget("start the dev server!");
        Assert.Equal(0, new Routines(folder).Count);
    }

    [Theory]
    [InlineData("open this again", """[{"open_app": "Terminal"}]""")]                                       // means something else next time
    [InlineData("clean up", """[{"open_app": "Terminal"}, {"type_text": "del build"}]""")]
    [InlineData("ship it", """[{"open_app": "Terminal"}, {"type_text": "git push"}, {"press_keys": "enter"}]""")]
    [InlineData("press it", """[{"press_keys": "ctrl+s"}]""")]                                              // in whatever is in front
    [InlineData("click it", """[{"open_app": "Notepad"}, {"click": {"x": 1, "y": 2}}]""")]
    [InlineData("close it", """[{"window_action": {"action": "close", "app": "notepad"}}]""")]
    [InlineData("quit it", """[{"open_app": "Notepad"}, {"quit_app": "notepad"}]""")]
    [InlineData("nothing", "[]")]
    public void WhatMayGoWrongIsNeverLearned(string request, string steps)
    {
        var all = new Routines(folder);
        all.Learn(request, Steps(steps), "Done.", "notepad");
        Assert.Equal(0, all.Count);
    }

    [Fact] public void StepsForTheAppInFrontNeedThatApp()
    {
        var all = new Routines(null);
        all.Learn("make it bigger", Steps("""[{"window_action": "maximize"}]"""), "Bigger.", "notepad");
        Assert.NotNull(all.Find("make it bigger", "Notepad"));
        Assert.Null(all.Find("make it bigger", "chrome"));
        Assert.Null(all.Find("make it bigger", null));
    }

    [Fact] public void ADamagedFileIsNoTrouble()
    {
        File.WriteAllText(Path.Combine(folder, "routines.json"), "{nonsense");
        Assert.Equal(0, new Routines(folder).Count);
    }
}

/// With the pretend Claude Code: replies that come along with steps, and requests repeated without it.
public sealed class AlongTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-test-").FullName;
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private sealed class Setup : IDisposable
    {
        public readonly PretendMachine Pc = new();
        public readonly Session Session = new();
        public readonly Gate Gate = new();
        public readonly McpServer Server = new();
        public readonly Takeover Takeover;
        public readonly Agent Agent;
        public readonly Routines Routines = new(null);
        public readonly List<string> Answers = [];
        public bool IsPhone;
        private int over;
        public Setup(string folder)
        {
            var settings = new SettingsStore(folder);
            settings.Change(s => s with { ClaudePath = AgentTests.Fake });
            Takeover = new(Gate) { IsWorking = true };
            var tools = new Tools(Pc, Session, settings, Takeover);
            Agent = new(Session, settings, Server, Gate, Path.Combine(folder, "work"));
            Agent.Use(tools, Routines, () => Pc.Front()?.App, () => IsPhone);
            Agent.Told += Takeover.Disarm;
            Agent.Finished += () => over++;
            Agent.Answered += Answers.Add;
            var thread = SynchronizationContext.Current!;
            Server.Call = (name, args, key, id) =>
            {
                var done = new TaskCompletionSource<ToolResult>();
                thread.Post(async _ => { try { done.SetResult(await tools.Call(name, args, Agent.Pass, id)); } catch (Exception e) { done.SetException(e); } }, null);
                return done.Task;
            };
            Server.Start();
        }
        public async Task<string> Ask(string text)
        {
            int before = over;
            await Agent.Send(text);
            await OneThread.Until(() => over > before, what: "the end of: " + text);
            return Session.Reply;
        }
        public void Dispose() { Agent.Dispose(); Server.Dispose(); }
    }
    private void Run(Func<Setup, Task> test) => OneThread.Run(async () => { using var s = new Setup(folder); await test(s); });

    [Fact] public void StepsBeginWhileTheRestIsWritten() => Run(async s =>
    {
        await s.Agent.Send("""stream 1500 {"steps": [{"press_keys": "ctrl+a"}, {"press_keys": "ctrl+b"}], "say": "I pressed both of them for you, as you asked me to a moment ago."}""");
        var start = Environment.TickCount64;
        await OneThread.Until(() => s.Pc.Done.Count == 1, what: "the first step");
        Assert.True(Environment.TickCount64 - start < 1100, "not before the call");
        await OneThread.Until(() => !s.Agent.IsBusy, what: "the end");
        Assert.Equal(["press Ctrl+A", "press Ctrl+B"], s.Pc.Done);
        Assert.StartsWith("I pressed both", s.Session.Reply);
        Assert.Single(s.Answers);   // read aloud once
        Assert.Equal(PhaseKind.Idle, s.Session.Phase.Kind);
    });

    [Fact] public void WhatDidntWorkIsNotTold() => Run(async s =>
    {
        s.Pc.Blocked = "This window runs as administrator.";
        var reply = await s.Ask("""stream 50 {"steps": [{"press_keys": "ctrl+a"}], "say": "All done."}""" + "\nsay That window is not for me.");
        Assert.Equal("That window is not for me.", reply);
        Assert.Equal(["That window is not for me."], s.Answers);
    });

    [Fact] public void AReplyThatBrokeOffIsntRepeated() => Run(async s =>
    {
        var reply = await s.Ask("""cut 300 {"steps": [{"press_keys": "ctrl+a"}, {"press_ke""" + "\n" + """stream 100 {"steps": [{"press_keys": "ctrl+a"}], "say": "Done."}""");
        Assert.Contains("had been done already", reply);
        Assert.Equal(["press Ctrl+A"], s.Pc.Done);
    });

    private const string Learn = """stream 50 {"steps": [{"open_app": "Notepad"}], "say": "Notepad is open.", "\u0061gain": true}""";   // "again" itself would point at something said before

    [Fact] public void TheSameRequestIsDoneAgainWithoutClaude() => Run(async s =>
    {
        Assert.Equal("Notepad is open.", await s.Ask(Learn + "\nsay ok"));
        Assert.Equal(1, s.Routines.Count);
        Assert.Equal(["Notepad is open."], s.Answers);   // its "ok" is for Jarvis alone
        s.Server.RevokeKey();   // whatever Claude called now would be refused
        Assert.Equal("Notepad is open.", await s.Ask(Learn + "\nsay ok"));
        Assert.Equal(["open Notepad", "open Notepad"], s.Pc.Done);
        Assert.False(s.Agent.IsBusy);
    });

    [Fact] public void WhatClaudeHadToPutRightIsntLearned() => Run(async s =>
    {
        Assert.Equal("It wasn't there.", await s.Ask(Learn + "\nsay It wasn't there."));
        Assert.Equal(0, s.Routines.Count);
        Assert.Equal(["Notepad is open.", "It wasn't there."], s.Answers);
    });

    [Fact] public void ARepeatThatFailsGoesToClaude() => Run(async s =>
    {
        const string request = "say Claude did it";
        s.Routines.Learn(request, (JsonArray)JsonNode.Parse("""[{"open_app": "Notepad"}]""")!, "Open.", null);
        s.Pc.BeforeAct = () => throw new ToolException("There is no app called Notepad.");
        Assert.Equal("Claude did it", await s.Ask(request));
        Assert.Equal(0, s.Routines.Count);
    });

    [Fact] public void ForAPhoneWhatPressesReturnGoesToClaude() => Run(async s =>
    {
        const string request = "say Claude looked first";
        s.Routines.Learn(request, (JsonArray)JsonNode.Parse("""[{"open_app": "Terminal"}, {"type_text": "npm start"}, {"press_keys": "enter"}]""")!, "Started.", null);
        s.IsPhone = true;
        Assert.Equal("Claude looked first", await s.Ask(request));
        Assert.Empty(s.Pc.Done);
    });

    [Fact] public void MovingTheMouseAfterwardsIsNoTakeover() => Run(async s =>
    {
        await s.Agent.Send(Learn + "\nwait 600\nsay ok");
        await OneThread.Until(() => s.Session.Reply == "Notepad is open.", what: "it is told");
        s.Takeover.Used(isOnJarvis: false);
        Assert.False(s.Agent.Pass.IsCancellationRequested);
        await OneThread.Until(() => !s.Agent.IsBusy, what: "the end");
        Assert.Equal("Notepad is open.", s.Session.Reply);
    });
}
