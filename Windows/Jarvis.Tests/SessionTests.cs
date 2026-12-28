using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class SessionTests
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);
        private readonly List<(DateTimeOffset At, TimerCallback Do, object? State)> timers = [];
        public override DateTimeOffset GetUtcNow() => now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime >= TimeSpan.Zero) timers.Add((now + dueTime, callback, state));
            return new Timer(this);
        }
        public void Pass(TimeSpan time)
        {
            now += time;
            foreach (var t in timers.Where(t => t.At <= now).ToList()) { timers.Remove(t); t.Do(t.State); }
        }
        private sealed class Timer(Clock clock) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => _ = clock;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
    private readonly Clock clock = new();
    private readonly Session session;
    public SessionTests() => session = new(clock);

    [Fact] public async Task OnlyAYesIsAYes()
    {
        var asking = session.Confirm("Send this to Sam", default);
        Assert.Equal(PhaseKind.Confirming, session.Phase.Kind);
        clock.Pass(TimeSpan.FromSeconds(1));
        session.Decide(session.Confirmation!.Id, true);
        Assert.True(await asking);
        Assert.Null(session.Confirmation);
        foreach (var text in new[] { "no", "yes, but to Alex", "what?", "", "yesterday" })
        {
            asking = session.Confirm("Send this to Sam", default);
            Assert.True(session.TakeAnswer(text));
            Assert.False(await asking, text);
        }
    }

    [Fact] public async Task NoAnswerIsANo()
    {
        var asking = session.Confirm("Delete it", default);
        clock.Pass(Session.ConfirmPatience);
        Assert.False(await asking);
        Assert.Equal(PhaseKind.Thinking, session.Phase.Kind);
    }

    [Fact] public async Task StopIsANoEvenAfterAYes()
    {
        using var stop = new CancellationTokenSource();
        var asking = session.Confirm("Buy it", stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        asking = session.Confirm("Buy it", default);
        session.Settle();
        Assert.False(await asking);
    }

    [Fact] public async Task AYesForAnotherQuestionDoesntCount()
    {
        var first = session.Confirm("One", default);
        var id = session.Confirmation!.Id;
        session.Decide(id, false);
        Assert.False(await first);
        var second = session.Confirm("Two", default);
        clock.Pass(TimeSpan.FromSeconds(1));
        session.Decide(id, true);
        Assert.False(second.IsCompleted);
        session.Decide(session.Confirmation!.Id, false);
        Assert.False(await second);
    }

    [Fact] public async Task AClickThatWasOnItsWayIsNoYes()
    {
        var asking = session.Confirm("Send it", default);
        session.Decide(session.Confirmation!.Id, true);
        Assert.False(asking.IsCompleted);
        clock.Pass(Session.TooSoon);
        session.Decide(session.Confirmation!.Id, true);
        Assert.True(await asking);
    }

    [Fact] public async Task QuestionsGetTheUsersWords()
    {
        Assert.False(session.TakeAnswer("hello"));   // nobody asked, so it is a request
        var asking = session.Ask("Which Sam?", default);
        Assert.Equal("Which Sam?", session.Reply);
        await Assert.ThrowsAsync<ToolException>(() => session.Confirm("Something", default));
        Assert.True(session.TakeAnswer("The one from work"));
        Assert.Equal("The one from work", await asking);
        asking = session.Ask("Anybody there?", default);
        clock.Pass(Session.AskPatience);
        Assert.Null(await asking);
    }

    [Theory]
    [InlineData("Yes!", true), InlineData("go ahead", true), InlineData("好的。", true), InlineData("yes no", false), InlineData("not ok", false)]
    public void KnowsAYes(string text, bool isYes) => Assert.Equal(isYes, Words.IsYes(text));

    [Theory]
    [InlineData("Stop.", true), InlineData("停下！", true), InlineData("stop the music", false)]
    public void KnowsAStop(string text, bool isStop) => Assert.Equal(isStop, Words.IsStop(text));
}

public sealed class SettingsTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-test-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    [Fact] public void AreKept()
    {
        var store = new SettingsStore(folder);
        Assert.Null(store.Change(s => s with { Shortcut = "alt+j", Thinking = Thinking.Smartest, Instructions = "Kurz, 你好" }));
        Assert.Equal(store.Now, new SettingsStore(folder).Now);
        Assert.Equal("opus", store.Now.Model);
    }

    [Fact] public void ADamagedFileIsPutAsideNotLost()
    {
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{ \"Instructions\": \"imp");
        var store = new SettingsStore(folder);
        Assert.Equal(new Settings(), store.Now);
        store.Change(s => s with { Shortcut = "alt+j" });
        Assert.Contains("imp", File.ReadAllText(Path.Combine(folder, "settings.json.damaged")));
    }

    [Fact] public void MemoryHasRoomForTheNewest()
    {
        var s = new Settings();
        for (int i = 0; i < 200; i++) s = s.Remembering($"Note number {i} with some words\nand a line break");
        Assert.True(s.Memory.Length <= Settings.MemoryLimit);
        Assert.EndsWith("- Note number 199 with some words and a line break", s.Memory);
        Assert.Equal(s.Memory, s.Remembering("Note number 199 with some words and a line break").Memory);
    }

    [Fact] public void ClaudeIsFoundWhereTheInstallersPutIt()
    {
        var places = ClaudeCode.Places(n => n switch { "HOME" => "/home/sam", "PATH" => "/usr/bin" + Path.PathSeparator + "relative", _ => null }, isWindows: false).ToList();
        Assert.Equal("/home/sam/.local/bin/claude", places[0].Replace('\\', '/'));
        Assert.DoesNotContain(places, p => p.Contains("relative"));
    }
}
