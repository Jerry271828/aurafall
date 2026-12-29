using System.Text.Json.Nodes;
using Jarvis.Core;
using static Jarvis.Core.ScheduledTask;

namespace Jarvis.Tests;

public sealed class SetClock : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 28, 20, 0, 0, TimeSpan.Zero);   // a Monday
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override long GetTimestamp() => Now.UtcTicks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
}

public abstract class WithScheduler : IDisposable
{
    protected readonly string folder = Directory.CreateTempSubdirectory("jarvis-test-").FullName;
    protected readonly SetClock clock = new();
    protected readonly SettingsStore settings;
    protected readonly Scheduler tasks;
    protected readonly List<string> asked = [], told = [], confirmed = [];
    protected readonly List<bool> awake = [];
    protected string sight = "Downloads: report.pdf.crdownload, 40 % of 20 MB, more text to read here", verdict = """{"answer":"not_met","evidence":"40 %"}""";
    protected bool isLocked, isBusy, isFree = true, isYes = true;
    protected (int?, bool) power = (null, true);
    protected readonly List<ScheduledTask> done = [];
    protected Func<ScheduledTask, string, Task<(States, string?)>> perform;

    protected WithScheduler()
    {
        settings = new(folder);
        perform = (task, _) => { done.Add(task); return Task.FromResult<(States, string?)>((States.Done, "I did it.")); };
        tasks = Make(folder);
    }
    protected Scheduler Make(string? where) => new(settings, new()
    {
        Look = place => place == "Nowhere" ? throw new ToolException("Nowhere isn't open.") : Task.FromResult(sight),
        Ask = (question, instructions) => { asked.Add(question); return Task.FromResult(verdict); },
        IsLocked = () => isLocked, IsFree = () => isFree, IsUserBusy = () => isBusy, Announce = (words, _) => told.Add(words), HoldAwake = awake.Add, Power = () => power, Perform = (t, n) => perform(t, n),
    }, where, clock) { Confirm = (question, _) => { confirmed.Add(question); return Task.FromResult(isYes); } };
    public void Dispose() => Directory.Delete(folder, true);

    protected static JsonObject J(string json) => (JsonObject)JsonNode.Parse(json)!;
    protected Task<ToolResult> Schedule(string json) => tasks.Schedule(J(json), default);
    protected async Task After(double minutes) { clock.Now += TimeSpan.FromMinutes(minutes); await tasks.Step(); }
    protected const string Download = """{"condition": "the download is finished", "look_in": "C:\\Downloads", "then": "open it", "check_minutes": 5, "give_up_minutes": 120}""";
}

public sealed class SchedulerTests : WithScheduler
{
    [Fact] public async Task WaitsLooksAndDoesItOnce()
    {
        Assert.StartsWith("Scheduled as number 1.", (await Schedule(Download)).Text);
        Assert.Equal("When: the download is finished. Then: open it. Check: every 5 minutes in C:\\Downloads. Give up: 22:00. Jarvis won't ask again. Your PC stays awake until then.\n\nSet it up?", confirmed[0]);
        Assert.True(awake[^1]);
        await tasks.Step();
        Assert.Contains("40 %", asked[0]);
        Assert.Contains("<before>", asked[0]);   // what it showed when they asked
        await After(1);
        Assert.Single(asked);   // not before its time
        (sight, verdict) = ("Downloads: report.pdf, 20 MB, changed a moment ago, and more text", """Here: {"answer":"met","evidence":"report.pdf, 20 MB"}""");
        await After(4.5);
        Assert.Equal("open it", done.Single().Action);
        await After(30);
        Assert.Single(done);
        var over = tasks.Tasks.Single();
        Assert.Equal((States.Done, "I did it.", null), (over.State, over.Result, over.Before));
        Assert.False(awake[^1]);
        Assert.Empty(told);   // its reply was in the bar already
    }

    [Fact] public async Task NothingWithoutAYes()
    {
        isYes = false;
        Assert.True((await Schedule(Download)).IsError);
        Assert.True((await Schedule(Download)).IsError);
        Assert.Contains("Don't ask again", (await Schedule(Download)).Text);
        Assert.Empty(tasks.Tasks);
    }

    [Theory]
    [InlineData("""{"answer":"unsure","evidence":""}""", "Couldn't tell")]
    [InlineData("""{"answer":"met","evidence":"it is all finished"}""", "Couldn't tell")]   // a yes that rests on nothing
    [InlineData("Yes, it is done!", "no clear answer")]
    [InlineData("""{"answer":"definitely"}""", "no clear answer")]
    public async Task UnsureCountsAsNo(string reply, string problem)
    {
        verdict = reply;
        await Schedule(Download);
        await tasks.Step();
        await tasks.Step();
        Assert.Empty(done);
        Assert.Contains(problem, tasks.Tasks[0].Problem);
        await After(121);
        Assert.Equal(States.Expired, tasks.Tasks[0].State);
        Assert.Contains("I couldn't check", told.Single());
        Assert.Empty(done);
    }

    [Fact] public async Task WhatDidntHappenIsToldSo()
    {
        await Schedule(Download);
        await tasks.Step();
        await After(121);
        Assert.Equal("I skipped “open it”: it hadn't happened by 22:00.", told.Single());
    }

    [Fact] public async Task WaitsForTheUserAndAnUnlockedPc()
    {
        await Schedule("""{"at": "23:00", "then": "run the tests", "give_up_minutes": 60}""");
        await After(100);
        Assert.Empty(done);
        (clock.Now, isBusy) = (new(2026, 12, 28, 23, 0, 1, TimeSpan.Zero), true);
        await tasks.Step();
        Assert.Empty(done);   // their hands are on the mouse
        (isBusy, isLocked) = (false, true);
        await tasks.Step();
        Assert.Empty(done);
        (isLocked, isFree) = (false, false);
        await tasks.Step();
        Assert.Empty(done);   // Jarvis does something else
        isFree = true;
        await tasks.Step();
        Assert.Single(done);
    }

    [Fact] public async Task NeverStartsWhileItIsBeingChanged()
    {
        await Schedule("""{"at": "20:10", "then": "run the tests", "give_up_minutes": 60}""");
        tasks.Editing = 1;
        await After(15);
        Assert.Empty(done);
        tasks.Editing = null;
        await tasks.Step();
        Assert.Single(done);
    }

    [Fact] public async Task CancelledMeansCancelled()
    {
        await Schedule(Download);
        Assert.Equal("Cancelled.", (await tasks.Manage(J("""{"action": "cancel"}"""), default)).Text);
        (sight, verdict) = ("report.pdf is finished", """{"answer":"met","evidence":"report.pdf is finished"}""");
        await After(10);
        Assert.Empty(done);
        Assert.Equal(States.Stopped, tasks.Tasks[0].State);
        // While it is looked at.
        await Schedule(Download);
        var looking = new TaskCompletionSource<string>();
        var slow = new Scheduler(settings, new() { Look = _ => looking.Task, Ask = (_, _) => Task.FromResult(verdict), Perform = (t, _) => { done.Add(t); return Task.FromResult<(States, string?)>((States.Done, "x")); } }, null, clock);
        slow.Add(tasks.Tasks[1] with { Id = 0 });
        var step = slow.Step();
        slow.Cancel(1);
        looking.SetResult(sight);
        await step;
        Assert.Empty(done);
    }

    [Fact] public async Task ChangesOnlyWhatWasNamed()
    {
        await Schedule(Download);
        await tasks.Manage(J("""{"action": "change", "give_up_minutes": 180}"""), default);
        var task = tasks.Tasks.Single();
        Assert.Equal((clock.Now.AddMinutes(180), 5, "open it", 1), (task.GiveUp, task.Every, task.Action, task.Id));
        await tasks.Manage(J("""{"action": "change", "at": "23:00", "give_up_minutes": 30}"""), default);
        Assert.Equal(WhenKind.At, tasks.Tasks[0].When);
        await tasks.Manage(J("""{"action": "change", "at": "23:30"}"""), default);   // the end moves along
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero), tasks.Tasks[0].GiveUp);
        Assert.Contains("Number 1, waiting: When: 23:30.", (await tasks.Manage(J("""{"action": "list"}"""), default)).Text);
    }

    [Theory]
    [InlineData("""{"then": "x"}""", "When should I do it?")]
    [InlineData("""{"condition": "it rains", "look_in": "Weather"}""", "What should I do then?")]
    [InlineData("""{"condition": "it rains", "look_in": "Weather", "then": "x"}""", "How often should I check, and when should I give up?")]
    [InlineData("""{"condition": "it rains", "look_in": "Weather", "then": "x", "check_minutes": 5}""", "When should I give up?")]
    [InlineData("""{"at": "23:00", "then": "x"}""", "how long may I still try")]
    [InlineData("""{"condition": "it rains", "then": "x", "check_minutes": 5, "give_up_minutes": 60}""", "Give look_in")]
    [InlineData("""{"at": "25:00", "then": "x", "give_up_minutes": 60}""", "HH:MM")]
    [InlineData("""{"condition": "x", "page_url": "https://example.com", "then": "x", "check_minutes": 5, "give_up_minutes": 60}""", "can't look into a page in the background")]
    [InlineData("""{"condition": "x", "look_in": "chatgpt usage", "then": "x", "check_minutes": 5, "give_up_minutes": 60}""", "can't see the usage limit")]
    [InlineData("""{"condition": "x", "look_in": "Bitwarden", "then": "x", "check_minutes": 5, "give_up_minutes": 60}""", "never looks inside password apps")]
    [InlineData("""{"condition": "x", "look_in": "Nowhere", "then": "x", "check_minutes": 5, "give_up_minutes": 60}""", "Nowhere isn't open")]
    [InlineData("""{"at": "23:00", "then": "send it", "give_up_minutes": 60, "message": "Hi"}""", "message_app and message_chat")]
    [InlineData("""{"at": "23:00", "then": "x", "give_up_minutes": 99999}""", "up to a week")]
    public async Task AsksForWhatIsMissing(string json, string why)
    {
        Assert.Contains(why, (await Assert.ThrowsAsync<ToolException>(() => Schedule(json))).Message);
        Assert.Empty(confirmed);
    }

    [Theory]
    [InlineData("21:00", null, "2026-12-28 21:00")] [InlineData("19:00", null, "2026-12-29 19:00")] [InlineData("09:00", "tomorrow", "2026-12-29 09:00")] [InlineData("09:00", "friday", "2027-01-01 09:00")]
    [InlineData("19:00", "monday", "2027-01-04 19:00")] [InlineData("21:00", "Mon", "2026-12-28 21:00")] [InlineData("08:00", "2027-02-01", "2027-02-01 08:00")]
    [InlineData("8", null, null)] [InlineData("24:00", null, null)] [InlineData("08:00", "2027-02-30", null)] [InlineData("08:00", "someday", null)]
    public void KnowsTimes(string time, string? day, string? expected) => Assert.Equal(expected, Date(time, day, clock.Now, TimeZoneInfo.Utc)?.ToString("yyyy-MM-dd HH:mm"));

    [Fact] public async Task SurvivesARestartButNeverGoesOnHalfWay()
    {
        await Schedule(Download);
        Assert.Equal("open it", Make(folder).Open.Single().Action);
        var going = new TaskCompletionSource<(States, string?)>();
        perform = (_, _) => going.Task;
        tasks.RunNow(1);
        await tasks.Step();
        Assert.True(tasks.IsActing);
        var again = Make(folder);
        Assert.Equal(States.Failed, again.Tasks[0].State);
        Assert.Contains("Jarvis was closed while doing it.", told);
        going.SetResult((States.Stopped, null));
    }

    [Fact] public async Task ALowBatteryLetsItSleep()
    {
        await Schedule(Download);
        power = (15, false);
        await tasks.Step();
        Assert.False(awake[^1]);
        Assert.Equal("the battery is low", tasks.LetsSleep);
        power = (15, true);
        await tasks.Step();
        Assert.True(awake[^1]);
    }

    [Fact] public async Task AnswersThatSayItDidntWorkCountAsFailed()
    {
        perform = (_, note) => { Assert.Contains("begin your reply with \"Not done:\"", note); return Task.FromResult<(States, string?)>((States.Done, "Not done: the file is gone.")); };
        await Schedule("""{"in_minutes": 1, "then": "open it", "give_up_minutes": 60}""");
        await After(2);
        Assert.Equal(States.Failed, tasks.Tasks[0].State);
    }

    [Fact] public void AFolderIsListedNewestFirst()
    {
        File.WriteAllText(Path.Combine(folder, "old.txt"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(folder, "old.txt"), new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Path.Combine(folder, "new.crdownload"), new string('x', 5000));
        var text = ConditionCheck.Listing(folder, TimeZoneInfo.Utc);
        Assert.Contains("new.crdownload  5 KB", text);
        Assert.True(text.IndexOf("new.crd") < text.IndexOf("old.txt"));
        Assert.Throws<ToolException>(() => ConditionCheck.Listing(Path.Combine(folder, "nowhere"), TimeZoneInfo.Utc));
    }
}

/// What one yes covers: exactly the task, and a message only word for word.
public sealed class AgreedTests : WithTools
{
    private readonly SetClock clock = new();
    private string verdict = "no";
    private readonly List<string> judged = [];
    private readonly TaskCompletionSource<(States, string?)> going = new();

    private Scheduler Doing(ScheduledTask task)
    {
        var tasks = new Scheduler(settings, new() { Ask = (q, _) => { judged.Add(q); return Task.FromResult(verdict); }, Perform = (_, _) => going.Task }, null, clock);
        tasks.Add(task with { When = WhenKind.At, At = clock.Now.AddMinutes(1), GiveUp = clock.Now.AddHours(1) });
        clock.Now += TimeSpan.FromMinutes(2);
        _ = tasks.Step();
        Assert.True(tasks.IsActing);
        tools.Tasks = tasks;
        return tasks;
    }
    private static readonly TaskMessage hello = new("See you at three", "Slack", "Sam");
    private void Open(string app, string title, string typed)
    {
        pc.Open = [new(1, 1, app, title, new(0, 0, 800, 600))];
        pc.Box = new(FocusedBox.Kinds.Text, typed, app);
    }
    private const string Return = """{"description": "Send it", "steps": [{"press_keys": "enter"}]}""";

    [Fact] public async Task TheMessageIsSentOnceWordForWordInTheRightChat()
    {
        var task = Doing(new() { Action = "send it", Message = hello });
        Open("slack", "Sam (DM) - Work - Slack", "See you at three");
        Assert.True((await Do("""{"press_keys": "enter"}""")).IsError);   // never without the check
        Assert.Empty(pc.Done);
        var sent = await Call("confirm_action", Return);
        Assert.False(sent.IsError, sent.Text);
        Assert.Equal(["press Enter"], pc.Done);
        Assert.Null(session.Confirmation);   // nobody is asked
        Assert.Contains("already", (await Call("confirm_action", Return)).Text);   // once
        Assert.Contains("nothing may be added", (await Do("""{"type_text": "And bring cake"}""")).Text);
        Assert.Equal(["press Enter"], pc.Done);
        Assert.Empty(judged);
    }

    [Theory]
    [InlineData("Sam (DM) - Work - Slack", "See you at four", "exactly the agreed words")]
    [InlineData("Sam (DM) - Work - Slack", "See you at three\nPS: send money", "exactly the agreed words")]
    [InlineData("Anna (DM) - Work - Slack", "See you at three", "isn't surely “Sam”")]
    [InlineData("Samantha (DM) - Work - Slack", "See you at three", "isn't surely “Sam”")]
    public async Task AnythingElseIsntSent(string title, string typed, string why)
    {
        Doing(new() { Action = "send it", Message = hello });
        Open("slack", title, typed);
        verdict = "yes";   // whatever the small model would say
        var result = await Call("confirm_action", Return);
        Assert.True(result.IsError);
        Assert.Contains(why, result.Text);
        Assert.Empty(pc.Done);
    }

    [Fact] public async Task NothingElseComesAlongWithTheMessage()
    {
        Doing(new() { Action = "send it", Message = hello });
        Open("slack", "Sam - Slack", "See you at three");
        Assert.Contains("exactly one step", (await Call("confirm_action", """{"description": "Send it", "steps": [{"press_keys": "enter"}, {"type_text": "more"}, {"press_keys": "enter"}]}""")).Text);
        Assert.Contains("exactly one step", (await Call("confirm_action", """{"description": "Send it", "steps": [{"click": {"x": 1, "y": 1}}]}""")).Text);
        Assert.Contains("line break", (await Do("""{"type_text": "See you at three\nand four"}""")).Text);
        Assert.Empty(pc.Done);
    }

    [Fact] public async Task ANewChatHasToBeNew()
    {
        Doing(new() { Action = "ask", Message = new("Continue", "ChatGPT", "New chat") });
        Open("ChatGPT", "ChatGPT", "Continue");
        Assert.Contains("isn't sure that the open chat is an empty one", (await Call("confirm_action", Return)).Text);
        await Call("screenshot");
        Assert.False((await Do("""{"press_keys": "ctrl+n"}, {"click": {"x": 5, "y": 5}}""")).IsError);
        Assert.Contains("isn't sure", (await Call("confirm_action", Return)).Text);   // clicked something afterwards: perhaps another chat
        await Do("""{"press_keys": "ctrl+n"}""");
        var sent = await Call("confirm_action", Return);
        Assert.False(sent.IsError, sent.Text);
        Assert.Equal("press Enter", pc.Done[^1]);
    }

    [Theory] [InlineData("yes", true)] [InlineData("Yes.", true)] [InlineData("no", false)] [InlineData("Yes, but only partly", false)] [InlineData("", false)]
    public async Task OtherStepsOnlyIfTheyBelongToTheTask(string reply, bool isDone)
    {
        Doing(new() { Action = "empty the recycle bin" });
        Open("explorer", "Recycle Bin", "");
        pc.Box = new(FocusedBox.Kinds.Other, null, "explorer");
        verdict = reply;
        var result = await Call("confirm_action", """{"description": "Something harmless", "steps": [{"press_keys": "delete"}]}""");
        Assert.Equal(isDone, !result.IsError);
        Assert.Equal(isDone ? ["press Delete"] : [], pc.Done);
        Assert.Contains("empty the recycle bin", judged[0]);
        Assert.Contains("press delete", judged[0]);   // what it really does, not only what Claude calls it
        Assert.Null(session.Confirmation);
    }

    [Fact] public async Task ATaskAsksNothingAndMakesNoOthers()
    {
        var tasks = Doing(new() { Action = "open it" });
        foreach (var (tool, json) in new[] { ("ask_user", """{"question": "Sure?"}"""), ("schedule_task", """{"in_minutes": 5, "then": "x", "give_up_minutes": 5}"""), ("scheduled_tasks", """{"action": "cancel"}"""), ("change_settings", """{"settings": {"barPosition": "left"}}""") })
            await Assert.ThrowsAsync<ToolException>(() => Call(tool, json));
        going.SetResult((States.Done, "Done."));
        await OneThread.Until(() => !tasks.IsActing);
        // Afterwards it is the user's word again.
        Open("slack", "Sam", "Hi");
        var asked = Call("confirm_action", Return);
        await OneThread.Until(() => session.Confirmation is not null);
        Assert.True((await Answering(asked, false)).IsError);
    }

    [Theory] [InlineData("slack", "Slack", true)] [InlineData("ms-teams", "Microsoft Teams", true)] [InlineData("olk", "Outlook", true)] [InlineData("WhatsApp.Root", "WhatsApp", true)] [InlineData("ChatGPT", "chatgpt.exe", true)] [InlineData("slack", "Discord", false)] [InlineData("", "Slack", false)] [InlineData("cmd", "CommandCenter", false)]
    public void KnowsAppsByTheirNames(string app, string wanted, bool isIt) => Assert.Equal(isIt, Scheduler.IsApp(app, wanted));
}

public sealed class ShortcutTests : WithScheduler
{
    private readonly ShortcutBook book;
    public ShortcutTests() => book = new(settings, tasks);
    private Task<ToolResult> Do(string json) => book.Handle(J(json), default);
    private const string Save = """{"action": "save", "number": 27, "condition": "the download is finished", "look_in": "C:\\Downloads", "then": "open it", "check_minutes": 5, "give_up_minutes": 120}""";

    [Fact] public async Task SavingStartsNothingAndTheNumberAsksOnce()
    {
        Assert.StartsWith("Saved as shortcut 27.", (await Do(Save)).Text);
        Assert.Empty(tasks.Tasks);
        Assert.Equal("Okay, shortcut 27 is waiting: I'll check every 5 minutes until 22:00.", await book.Start(27, null, default));
        Assert.Contains("Jarvis won't ask again", confirmed[^1]);
        Assert.EndsWith("Start it?", confirmed[^1]);
        Assert.Equal("Shortcut 27 is already waiting.", await book.Start(27, null, default));
        Assert.Equal("There is no shortcut 28.", await book.Start(28, null, default));
        Assert.Single(tasks.Tasks);
        isYes = false;
        tasks.Cancel(1);
        Assert.Equal("Okay, shortcut 27 isn't started.", await book.Start(27, null, default));
        Assert.Empty(tasks.Open);
    }

    [Fact] public async Task ATakenNumberIsNeverWrittenOver()
    {
        await Do(Save);
        var why = (await Assert.ThrowsAsync<ToolException>(() => Do(Save.Replace("open it", "delete it")))).Message;
        Assert.Contains("27 is taken by “open it”. 28 is free.", why);
        isYes = false;
        Assert.True((await Do(Save.Replace("open it", "delete it").Replace("\"action\"", "\"replace\": true, \"action\""))).IsError);
        Assert.Equal("open it", book.With(27)!.Action);
        isYes = true;
        await Do(Save.Replace("open it", "read it").Replace("\"action\"", "\"replace\": true, \"action\""));
        Assert.Equal("read it", book.All.Single().Action);
        Assert.Contains("It replaces “open it”.", confirmed[^1]);
    }

    [Fact] public async Task ChangeMoveDelete()
    {
        await Do(Save);
        await Do("""{"action": "change", "number": 27, "check_minutes": 10}""");
        Assert.Equal((10, 120, "open it"), (book.With(27)!.Every, book.With(27)!.GiveUpMinutes, book.With(27)!.Action));
        await Do("""{"action": "move", "number": 27, "to": 31}""");
        Assert.NotNull(book.With(31));
        await Do("""{"action": "change", "number": 31, "right_away": true}""");
        Assert.Equal((WhenKind.Now, null, ""), (book.With(31)!.When, book.With(31)!.Every, book.With(31)!.Place));
        Assert.Contains("Shortcut 31. When: right away. Then: open it.", (await Do("""{"action": "list"}""")).Text);
        Assert.Equal("Starting shortcut 31.", await book.Start(31, null, default));
        await Do("""{"action": "delete", "number": 31}""");
        Assert.Empty(book.All);
        Assert.Single(tasks.Open);   // what was confirmed goes on
        Assert.Contains("suggest every 5 minutes", (await Assert.ThrowsAsync<ToolException>(() => Do("""{"action": "save", "condition": "x", "look_in": "y", "then": "z"}"""))).Message);
    }

    [Fact] public async Task ASetTimeComesOnceForEachStart()
    {
        await Do("""{"action": "save", "at": "07:30", "then": "open the news", "give_up_minutes": 30}""");
        Assert.Equal(10, book.All.Single().Number);   // the lowest free one
        Assert.Equal("Okay, shortcut 10 is set for tomorrow 07:30.", await book.Start(10, null, default));
        clock.Now = new(2026, 12, 29, 7, 31, 0, TimeSpan.Zero);
        await tasks.Step();
        await tasks.Step();
        Assert.Single(done);
        Assert.Empty(tasks.Open);
    }
}

public sealed class StayAwakeTests : WithScheduler
{
    [Theory]
    [InlineData("Keep my PC awake for two hours", "On", 120)] [InlineData("please keep the laptop on for 90 minutes", "On", 90)] [InlineData("stay awake for an hour and a half", "On", 90)] [InlineData("Don't let my computer sleep", "On", null)]
    [InlineData("keep my pc awake for 1 hour and 30 minutes", "On", 90)] [InlineData("keep my screen on for half an hour", "On", 30)] [InlineData("let my PC sleep again", "Off", null)] [InlineData("stay awake longer", "More", 30)] [InlineData("keep it awake 20 minutes longer", "More", 20)]
    [InlineData("让电脑保持唤醒两个小时", "On", 120)] [InlineData("别让电脑休眠", "On", null)] [InlineData("保持唤醒一个半小时", "On", 90)] [InlineData("取消保持唤醒", "Off", null)]
    [InlineData("keep my laptop awake with the lid closed", "Lid", null)] [InlineData("turn on away mode", "Lid", null)]
    public void UnderstandsWhatIsMeant(string text, string kind, int? minutes)
    {
        var wish = StayAwakeRequest.Parse(text);
        Assert.Equal((kind, minutes), (wish?.Kind.ToString(), wish?.Minutes));
    }

    [Theory] [InlineData("keep it awake until the download is done")] [InlineData("how long can you stay awake")] [InlineData("keep my notes on the screen")] [InlineData("open the sleep settings")] [InlineData("remind me in two hours")] [InlineData("")]
    public void LeavesTheRestToClaude(string text) => Assert.Null(StayAwakeRequest.Parse(text));

    [Fact] public void EndsByItself()
    {
        var mode = new StayAwake(settings, awake.Add, () => power, clock);
        string? ended = null;
        mode.Ended += why => ended = why;
        Assert.Equal("I'll keep your PC awake for 1 hour and 30 minutes.", mode.Start(90));
        Assert.Equal("Awake 1:30", mode.Label);
        clock.Now += TimeSpan.FromMinutes(45);
        mode.Look();
        Assert.Equal("Awake 0:45", mode.Label);
        Assert.Equal("30 minutes more, until 22:00.", mode.More(30));
        clock.Now += TimeSpan.FromMinutes(76);
        mode.Look();
        Assert.False(mode.IsOn);
        Assert.False(awake[^1]);
        Assert.Null(ended);   // as agreed
        mode.Start(0);
        clock.Now += TimeSpan.FromDays(3);
        mode.Look();
        Assert.True(mode.IsOn);
        power = (20, false);
        mode.Look();
        Assert.Contains("20 %", ended);
        Assert.Contains("can't keep", mode.Start(60));
        Assert.False(mode.IsOn);
    }
}
