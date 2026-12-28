using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class HoldToTalkTests
{
    private sealed class Microphone : IMicrophone
    {
        public bool IsOn, IsMissing;
        public int Starts;
        public float[] Sound = [.. Enumerable.Repeat(0.3f, Wave.Rate)];
        public void Start() { if (IsMissing) throw new ToolException("No microphone."); IsOn = true; Starts++; }
        public float[] Stop() { bool was = IsOn; IsOn = false; return was ? Sound : []; }
    }

    private sealed class Ears : ISpeechToText
    {
        public string Text = "open notepad";
        public int Calls;
        public TaskCompletionSource? Gate;
        public async Task<string> Recognize(float[] samples, CancellationToken stop)
        {
            Calls++;
            if (Gate is { } gate) await gate.Task.WaitAsync(stop);
            return Text;
        }
    }

    private sealed class Setup
    {
        public readonly Session Session = new();
        public readonly Microphone Mic = new();
        public readonly Ears Ears = new();
        public bool IsReady = true;
        public readonly List<string> Heard = [];
        public readonly HoldToTalk Talk;
        public Setup(TimeSpan? longest = null)
        {
            Talk = new(Session, Mic, () => IsReady ? Ears : null) { Shortest = TimeSpan.FromMilliseconds(50), Longest = longest ?? TimeSpan.FromSeconds(60) };
            Talk.Heard += Heard.Add;
        }
        public async Task Hold(int milliseconds = 120)
        {
            Talk.Pressed();
            await Task.Delay(milliseconds);
            await Talk.Released();
        }
    }

    [Fact] public void HoldTalkLetGo() => OneThread.Run(async () =>
    {
        var s = new Setup();
        s.Talk.Pressed();
        Assert.True(s.Mic.IsOn);
        Assert.Equal("Listening", s.Session.Label);
        s.Talk.Pressed();   // the key repeats while held
        Assert.Equal(1, s.Mic.Starts);
        await Task.Delay(120);
        await s.Talk.Released();
        Assert.False(s.Mic.IsOn);
        Assert.Equal(["open notepad"], s.Heard);
        Assert.Equal("open notepad", s.Session.Heard);
        Assert.Equal("Ready", s.Session.Label);
    });

    [Fact] public void NothingWithoutTheModel() => OneThread.Run(async () =>
    {
        var s = new Setup { IsReady = false };
        await s.Hold();
        Assert.Equal(0, s.Mic.Starts);
        Assert.Equal(HoldToTalk.NotReady, s.Session.Reply);
        Assert.Empty(s.Heard);
    });

    [Fact] public void ATapIsntTalking() => OneThread.Run(async () =>
    {
        var s = new Setup();
        await s.Hold(5);
        Assert.False(s.Mic.IsOn);
        Assert.Equal(0, s.Ears.Calls);
        Assert.Empty(s.Heard);
    });

    [Fact] public void SilenceIsSaid() => OneThread.Run(async () =>
    {
        var s = new Setup();
        s.Mic.Sound = new float[Wave.Rate];
        await s.Hold();
        Assert.Equal(HoldToTalk.Silence, s.Session.Reply);
        Assert.Equal(0, s.Ears.Calls);
    });

    [Fact] public void NothingUnderstood() => OneThread.Run(async () =>
    {
        var s = new Setup();
        s.Ears.Text = "  ";
        await s.Hold();
        Assert.Equal(HoldToTalk.NothingHeard, s.Session.Reply);
        Assert.Empty(s.Heard);
    });

    [Fact] public void AShortcutIsntTalking() => OneThread.Run(async () =>
    {
        var s = new Setup();
        s.Talk.Pressed();
        s.Talk.OtherKey();   // Ctrl+C with the right Ctrl
        Assert.False(s.Mic.IsOn);
        await Task.Delay(120);
        await s.Talk.Released();
        Assert.Equal(0, s.Ears.Calls);
        Assert.Empty(s.Heard);
    });

    [Fact] public void StopThrowsAwayWhatWasHeard() => OneThread.Run(async () =>
    {
        var s = new Setup();
        s.Talk.Pressed();
        s.Talk.Cancel();
        Assert.False(s.Mic.IsOn);
        await s.Talk.Released();
        Assert.Empty(s.Heard);

        // Also while it is being understood.
        s.Ears.Gate = new();
        s.Talk.Pressed();
        await Task.Delay(120);
        var understanding = s.Talk.Released();
        await OneThread.Until(() => s.Ears.Calls == 1);
        s.Talk.Cancel();
        await understanding;
        Assert.Empty(s.Heard);
    });

    [Fact] public void AStuckKeyStopsListening() => OneThread.Run(async () =>
    {
        var s = new Setup(longest: TimeSpan.FromMilliseconds(300));
        s.Talk.Pressed();
        await OneThread.Until(() => s.Heard.Count == 1, seconds: 5, what: "it stops by itself");
        Assert.False(s.Mic.IsOn);
        await s.Talk.Released();   // letting go later changes nothing
        Assert.Single(s.Heard);
    });

    [Fact] public void NoMicrophoneIsSaid() => OneThread.Run(async () =>
    {
        var s = new Setup();
        s.Mic.IsMissing = true;
        await s.Hold();
        Assert.Equal("No microphone.", s.Session.Reply);
        Assert.False(s.Session.IsListening);
    });

    [Fact] public void TalkingIsOffAtFirst()
    {
        Assert.False(new Settings().HoldToTalk);
        Assert.Equal("rctrl", new Settings().TalkKey);
        Assert.Equal(0xA3, TalkKeys.Code("rctrl"));
        Assert.Equal(0x78, TalkKeys.Code("f9"));
        Assert.Null(TalkKeys.Code("f4"));   // not offered: Alt+F4
        Assert.Null(TalkKeys.Code("a"));
        Assert.All(TalkKeys.Choices, c => Assert.NotNull(TalkKeys.Code(c.Name)));
        Assert.False(TalkKeys.IsKeptFromApps("rctrl"));
        Assert.True(TalkKeys.IsKeptFromApps("f9"));
    }
}
