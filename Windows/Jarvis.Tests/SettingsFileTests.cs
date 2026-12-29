using System.Text;
using System.Text.Json.Nodes;
using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class SettingsFileTests
{
    private static readonly IReadOnlySet<SettingsFile.Part> all = SettingsFile.Parts.Select(p => p.Part).ToHashSet();
    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
    private static readonly Settings full = new()
    {
        Shortcut = "ctrl+alt+j", BarPlace = BarPlace.Left, Thinking = Thinking.Smartest, SpeaksReplies = true, SpeechSpeed = 1.25, ListeningSounds = false, TalkKey = "f9",
        Provider = Provider.Other, ServiceAddress = "http://localhost:11434", ServiceModel = "qwen-vl", LearnsFromReactions = true, AwakeMinutes = 45, AwakeBattery = 30,
        Instructions = "Call me Sam.\nBe kind.", Memory = "- Uses Edge",
        Taught = Taught.Nothing.Answered(Situation.With(2)!, "All tests passed.") with { Guide = "Short.", Brief = Brief.Done, Corrections = new([new("Open it", "It is open.", "too long")]) },
        TaskShortcuts = new([new() { Number = 27, When = WhenKind.Condition, Condition = "the download is there", Place = @"C:\Users\Sam\Downloads", Action = "open it", Every = 5, GiveUpMinutes = 120 }]),
        // Never in a file:
        ClaudePath = @"C:\secret\claude.exe", StartsWithWindows = true, HoldToTalk = true, PhoneLink = true, Phones = new([new("Pixel", "android", "hash-of-a-token", DateTimeOffset.UnixEpoch)]),
    };

    [Fact] public void EverythingComesBackOnAnotherPc()
    {
        var file = SettingsFile.Export(full, all, DateTimeOffset.UnixEpoch);
        var found = SettingsFile.Read(Bytes(file), new());
        Assert.Empty(found.Skipped);
        var after = found.Make(new());
        var expected = full with { ClaudePath = "", StartsWithWindows = false, HoldToTalk = false, PhoneLink = false, Phones = PhoneList.None };
        Assert.Equal(expected, after);
        Assert.Empty(SettingsFile.Read(Bytes(file), after).Changes);
    }

    [Fact] public void NeverHoldsWhatKeepsThemSafe()
    {
        var file = SettingsFile.Export(full, all, DateTimeOffset.UnixEpoch);
        foreach (var secret in new[] { "hash-of-a-token", "Pixel", "secret", "honeLink", "HoldToTalk" }) Assert.DoesNotContain(secret, file);
        // And putting it in by hand changes nothing.
        var tricked = """{"kind":"aurafall-settings","version":1,"settings":{"PhoneLink":true,"phones":[1],"claudePath":"C:\\evil.exe","barPosition":"right"}}""";
        var found = SettingsFile.Read(Bytes(tricked), new());
        Assert.Equal(new Settings { BarPlace = BarPlace.Right }, found.Make(new()));
        Assert.Contains("3 settings that Windows doesn't have", found.Skipped);
    }

    [Fact] public void NotesOnlyIfAskedFor()
    {
        var file = SettingsFile.Export(full, SettingsFile.Usual, DateTimeOffset.UnixEpoch);
        Assert.DoesNotContain("Call me Sam", file);
        Assert.DoesNotContain("Uses Edge", file);
        Assert.DoesNotContain("too long", file);
    }

    [Fact] public void UndoTakesBackOnlyTheImport()
    {
        var before = new Settings { Instructions = "Mine", BarPlace = BarPlace.Center };
        var found = SettingsFile.Read(Bytes(SettingsFile.Export(full, all, DateTimeOffset.UnixEpoch)), before);
        var after = found.Make(before) with { ClaudePath = "changed since" };
        Assert.Equal(before with { ClaudePath = "changed since" }, found.Undo(after, before));
    }

    [Theory]
    [InlineData("hello")] [InlineData("[]")] [InlineData("{}")] [InlineData("""{"kind":"other","version":1}""")] [InlineData("""{"kind":"aurafall-settings","version":"1"}""")]
    [InlineData("""{"kind":"aurafall-settings","version":2}""")] [InlineData("""{"kind":"aurafall-settings","kind":"aurafall-settings","version":1}""")] [InlineData("""{"kind":"aurafall-settings","version":1,"notes":{"memory":"a","memory":"b"}}""")]
    public void OtherFilesAreRefused(string file) => Assert.Throws<ToolException>(() => SettingsFile.Read(Bytes(file), new()));

    [Fact] public void WhatIsImpossibleIsLeftOutAndSaid()
    {
        var file = """
            {"kind":"aurafall-settings","version":1,
             "settings":{"barPosition":"7","speechSpeed":9,"readRepliesAloud":1,"windowsShortcut":"a","windowsTalkKey":"q","awakeBattery":33,"model":"Huge","windowsVoice":"Nobody"},
             "ai":{"provider":"Other","address":"http://evil.example","model":"x"},
             "teach":{"answers":[{"situation":999,"wanted":"x"},{"situation":1,"wanted":""}],"briefReplies":"loud"},
             "windowsTaskShortcuts":[{"Number":5,"Action":"x"},"nonsense"],
             "notes":{"memory":5}}
            """;
        var found = SettingsFile.Read(Bytes(file), new());
        Assert.Single(found.Changes);   // only the one answer that can be used
        Assert.Equal("Teach answers", found.Changes[0].Title);
        Assert.True(found.Changes[0].IsInstruction);
        Assert.Equal(8 + 1 + 1 + 1 + 1 + 1, found.Skipped.Count);
        Assert.Contains("Voice: not on this PC", found.Skipped);
    }

    [Fact] public void CharactersNobodySeesAreTakenOut() => Assert.Equal("Be kind 👨‍👩‍👧\nto all", SettingsFile.Cleaned("Be\u200B kind\u202E 👨‍👩‍👧\nto\u0007 all\uFEFF"));

    /// A real file as the Mac writes it.
    [Fact] public void AFileFromTheMacCanBeRead()
    {
        var file = """
            {"kind":"aurafall-settings","version":1,"saved":"2026-12-28T10:00:00Z",
             "ai":{"provider":"DeepSeek"},
             "settings":{"actionSpeed":"Fast","barPosition":"left","model":"Smartest","name":"Jarvis","readRepliesAloud":true,"shortcut":"⌃Space","speechSpeed":1.5,"voice":"af_heart"},
             "teach":{"briefReplies":"silent","guide":"Keep it short.","answers":[{"situation":14,"wanted":"It's running."}]},
             "shortcuts":[{"number":27}]}
            """;
        var found = SettingsFile.Read(Bytes(file), new());
        var after = found.Make(new());
        Assert.Equal((BarPlace.Left, Thinking.Smartest, true, 1.5, Provider.DeepSeek), (after.BarPlace, after.Thinking, after.SpeaksReplies, after.SpeechSpeed, after.Provider));
        Assert.Equal(("Keep it short.", Brief.Silent, "It's running."), (after.Taught.Guide, after.Taught.Brief, after.Taught.Lessons.All.Single().Wanted));
        Assert.Contains("4 settings that Windows doesn't have", found.Skipped);
        Assert.Contains("DeepSeek", found.Changes.Single(c => c.Title == "AI").New);
        Assert.Contains("pictures of your screen then go to api.deepseek.com", found.Changes.Single(c => c.Title == "AI").Note);
    }
}

public sealed class SettingsByAskingTests : WithTools
{
    [Fact] public async Task ChangesOnlyAfterAYes()
    {
        var asked = Call("change_settings", """{"settings": {"speechSpeed": "+0.25", "barPosition": "left"}}""");
        await OneThread.Until(() => session.Confirmation is not null);
        Assert.Equal("Change “Place of the bar” from Middle to Left and “Speed of the voice” from Normal to 1.25×?", session.Confirmation!.What);
        Assert.Equal(1, settings.Now.SpeechSpeed);
        Assert.False((await Answering(asked, true)).IsError);
        Assert.Equal((1.25, BarPlace.Left), (settings.Now.SpeechSpeed, settings.Now.BarPlace));

        Assert.True((await Answering(Call("change_settings", """{"settings": {"barPosition": "right"}}"""), false)).IsError);
        Assert.Equal(BarPlace.Left, settings.Now.BarPlace);
    }

    [Theory]
    [InlineData("""{"PhoneLink": true}""")] [InlineData("""{"learnFromReactions": true}""")] [InlineData("""{"claudePath": "x"}""")] [InlineData("""{"awakeBattery": 10}""")]
    [InlineData("""{"barPosition": "left", "speechSpeed": 7}""")] [InlineData("""{"shortcut": "a"}""")]
    public async Task WhatIsntAllowedChangesNothing(string wishes)
    {
        var before = settings.Now;
        var result = await Assert.ThrowsAsync<ToolException>(() => Call("change_settings", $$"""{"settings": {{wishes}}}"""));
        Assert.StartsWith("Nothing changed.", result.Message);
        Assert.Equal(before, settings.Now);
        Assert.Null(session.Confirmation);
    }

    [Fact] public async Task TellsWhatTheyAre() => Assert.Contains("speechSpeed (Speed of the voice): Normal", (await Call("change_settings")).Text);

    /// In a list of steps it would hide behind something harmless.
    [Fact] public async Task NotAsOneOfSeveralSteps() => await Assert.ThrowsAsync<ToolException>(() => Do("""{"change_settings": {"settings": {"barPosition": "left"}}}"""));
}

public sealed class ServiceTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-test-").FullName;
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    [Theory]
    [InlineData("https://api.example.com/anthropic", true)] [InlineData("http://localhost:11434", true)] [InlineData("http://127.0.0.1:1234/v1", true)]
    [InlineData("http://api.example.com", false)] [InlineData("https://user:pass@example.com", false)] [InlineData("https://example.com/?key=1", false)] [InlineData("ftp://localhost", false)]
    [InlineData("http://localhost.evil.com", false)] [InlineData("example.com", false)] [InlineData("", false)]
    public void OnlyEncryptedOrOnThisPc(string address, bool isFine) => Assert.Equal(isFine, Service.From(address, "model") is not null);

    [Fact] public void NothingOfTheClaudeSignInGoesAlong()
    {
        var keys = new KeysInMemory();
        var settings = new Settings { Provider = Provider.DeepSeek };
        var environment = new Dictionary<string, string?> { ["PATH"] = "x", ["ANTHROPIC_API_KEY"] = "mine", ["CLAUDE_CODE_OAUTH_TOKEN"] = "mine", ["CLAUDE_CODE_USE_BEDROCK"] = "1", ["anthropic_custom"] = "mine" };
        Assert.Throws<ToolException>(() => Service.Prepare(environment, settings, keys));   // without a key it never becomes Claude
        keys.Save(Service.Of(settings)!.Account, "test-key");
        Service.Prepare(environment, settings, keys);
        Assert.DoesNotContain("mine", environment.Values);
        Assert.Equal(("test-key", "https://api.deepseek.com/anthropic", "x"), (environment["ANTHROPIC_AUTH_TOKEN"], environment["ANTHROPIC_BASE_URL"], environment["PATH"]));
        // Another address doesn't get this key.
        var other = settings with { Provider = Provider.Other, ServiceAddress = "https://api.example.com", ServiceModel = "m" };
        Assert.Equal(Service.Incomplete, Assert.Throws<ToolException>(() => Service.Prepare(environment, other, keys)).Message);
    }

    [Fact] public void ClaudeCodeIsStartedForTheServiceThatWasChosen() => OneThread.Run(async () =>
    {
        var (session, settings, keys) = (new Session(), new SettingsStore(folder), new KeysInMemory());
        settings.Change(s => s with { ClaudePath = AgentTests.Fake, Provider = Provider.Other, ServiceAddress = "https://ai.example.com/a", ServiceModel = "sees-pictures" });
        using var server = new McpServer();
        server.Start();
        using var agent = new Agent(session, settings, server, new(), Path.Combine(folder, "work")) { Keys = keys };
        int over = 0;
        agent.Finished += () => over++;
        async Task<string> Ask(string text) { int before = over; await agent.Send(text); await OneThread.Until(() => over > before, what: text); return session.Reply; }
        agent.WarmUp();   // nothing is set up yet, and nobody has asked
        Assert.Equal(Service.Incomplete, await Ask("names"));
        keys.Save(Service.Of(settings.Now)!.Account, "test-key");
        var names = await Ask("names");
        Assert.Contains("ANTHROPIC_AUTH_TOKEN=test-key", names);
        Assert.Contains("ANTHROPIC_BASE_URL=https://ai.example.com/a", names);
        Assert.Contains("ANTHROPIC_DEFAULT_SONNET_MODEL=sees-pictures", names);
        Assert.Equal(Service.Unreachable, await Ask("offline"));
        Assert.Contains("didn't accept its key", await Ask("signed-out"));
        Assert.DoesNotContain("test-key", File.ReadAllText(Path.Combine(folder, "settings.json")));
        // Back to Claude: a new one, without any of it.
        settings.Change(s => s with { Provider = Provider.Claude });
        Assert.DoesNotContain("example.com", await Ask("names"));
    });

    [Fact] public async Task AQuestionGetsNoToolsAndCanBeStopped()
    {
        var settings = new Settings { ClaudePath = AgentTests.Fake };
        Task<string> Ask(string text, CancellationToken stop = default, double seconds = 20, bool isSmall = false) => ClaudeRun.Ask(text, isSmall, Path.Combine(folder, "ask"), settings, new KeysInMemory(), stop, TimeSpan.FromSeconds(seconds));
        Assert.Equal("Blue\nand green", await Ask("answer Blue\nanswer and green"));
        Assert.Contains("--tools  --system-prompt", await Ask("args"));
        Assert.Contains("--model haiku", await Ask("args", isSmall: true));
        Assert.Contains("It broke", (await Assert.ThrowsAsync<ToolException>(() => Ask("fail It broke"))).Message);
        Assert.Contains("too long", (await Assert.ThrowsAsync<ToolException>(() => Ask("sleep 20000", seconds: 0.5))).Message);
        using var stop = new CancellationTokenSource(400);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ask("sleep 20000", stop.Token));
    }
}

public sealed class TeachingTests
{
    private static Taught Answered(int count, Func<Situation, string>? pick = null) =>
        Situation.All.Take(count).Aggregate(Taught.Nothing, (t, s) => t.Answered(s, (pick ?? (x => x.Choices[1]))(s)));

    [Fact] public async Task LearnsFromAnswersAndChecksItself()
    {
        var taught = Answered(12);
        var asked = new List<string>();
        var held = Teaching.HeldBack(taught.Lessons.All);
        Assert.Equal([4, 9], held.Select(l => l.Id));
        var learned = await Teaching.Learn(taught, q =>
        {
            lock (asked) asked.Add(q);
            return Task.FromResult(q.Contains("write a guide") ? "**Short** and plain." : q.Contains("Their taste: ") ? "2, 2" : "1, 2");
        });
        Assert.Equal(5 - 1, asked.Count);
        Assert.Equal("Short and plain.", learned.Guide);
        Assert.Equal(new Fit(1, 2, 2), learned.Fit);
        var words = Teaching.Instructions(learned);
        Assert.Contains("Short and plain.", words);
        Assert.Contains("Examples of what they wanted", words);
        Assert.Contains("asking before risky things stay", words);
        await Assert.ThrowsAsync<ToolException>(() => Teaching.Learn(Answered(9), _ => Task.FromResult("x")));
        await Assert.ThrowsAsync<ToolException>(() => Teaching.Learn(taught, _ => Task.FromResult("")));
    }

    [Fact] public void QuickThingsAreToldTheWayTheyChose()
    {
        Assert.Equal(Brief.Done, Teaching.BriefOf(Answered(30, s => s.Choices.Contains("Done.") ? "Done." : s.Choices[0]).Lessons.All));
        Assert.Equal(Brief.Silent, Teaching.BriefOf(Answered(30, s => s.Choices.Contains("") ? "" : s.Choices[0]).Lessons.All));
        Assert.Equal(Brief.Full, Teaching.BriefOf([]));
        Assert.Equal(30, Situation.All.Count);
        Assert.Null(Answered(30).Next);
        Assert.Equal(2, Answered(1).Next!.Id);
    }

    [Theory]
    [InlineData("too long", true)] [InlineData("That was way too wordy.", true)] [InlineData("Next time just say done", true)] [InlineData("说得太长了", true)] [InlineData("下次说短一点", true)]
    [InlineData("This song is too long", false)] [InlineData("next time you see Sam open the door", false)] [InlineData("write a longer text", false)] [InlineData("", false)]
    public void KnowsWhatIsAboutTheReply(string text, bool isCorrection) => Assert.Equal(isCorrection, Teaching.IsCorrection(text));
}

public sealed class NumberTests
{
    [Theory]
    [InlineData("27", 27)] [InlineData("shortcut 27 please", 27)] [InlineData("Run shortcut twenty-seven.", 27)] [InlineData("two seven", 27)] [InlineData("ten", 10)] [InlineData("forty, thank you", 40)] [InlineData("２７", 27)]
    [InlineData("二十七", 27)] [InlineData("快捷任务二十七号", 27)] [InlineData("运行快捷任务27", 27)] [InlineData("十四", 14)] [InlineData("二七", 27)]
    [InlineData("set the volume to 27", null)] [InlineData("7", null)] [InlineData("100", null)] [InlineData("2.7", null)] [InlineData("2:30", null)] [InlineData("open 27 tabs", null)] [InlineData("", null)] [InlineData("你好", null)]
    public void OnlyANumberAlone(string text, int? number) => Assert.Equal(number, TaskShortcut.NumberIn(text));
}
