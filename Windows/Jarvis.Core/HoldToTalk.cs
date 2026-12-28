namespace Jarvis.Core;

/// The microphone. Only on while the user holds the key: nothing is recorded otherwise.
public interface IMicrophone
{
    /// Throws a ToolException with words for the user if there is none, or it can't be used.
    void Start();
    /// What was heard since Start, mono at Wave.Rate. Also when nothing was started: then it is empty.
    float[] Stop();
}

/// Hold a key, talk, let go: what was said is turned into text on this PC and asked like typed words.
/// Everything here belongs to the thread of the bar.
public sealed class HoldToTalk(Session session, IMicrophone microphone, Func<ISpeechToText?> recognizer, TimeProvider? clock = null)
{
    public const string NotReady = "Talking isn't set up yet. Open the settings (Ctrl+,) and switch on Hold a key to talk.";
    public const string Silence = "I heard only silence. Check that the microphone is on, and that Windows lets apps use it: Settings › Privacy & security › Microphone.";
    public const string NothingHeard = "I didn't catch that. Hold the key while you talk, then let go.";

    /// Shorter is a tap, not talking. Longer stops by itself, so a key that is stuck doesn't keep the microphone on.
    public TimeSpan Shortest { get; init; } = TimeSpan.FromSeconds(0.3);
    public TimeSpan Longest { get; init; } = TimeSpan.FromSeconds(60);

    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private long startedAt;
    private int press;
    private CancellationTokenSource? understanding;

    /// The words, to be asked like typed ones.
    public event Action<string>? Heard;
    /// The microphone goes on (true) or off (false), for the sounds.
    public event Action<bool>? Listens;
    public bool IsListening => session.IsListening;

    public void Pressed()
    {
        if (session.IsListening) return;   // the key repeats while it is held
        Cancel();
        if (recognizer() is null) { session.Reply = NotReady; return; }
        try { microphone.Start(); }
        catch (ToolException e) { session.Reply = e.Message; return; }
        startedAt = clock.GetTimestamp();
        session.Heard = "";
        session.IsListening = true;
        Listens?.Invoke(true);
        int now = ++press;
        _ = Task.Delay(Longest, clock).ContinueWith(_ => { if (press == now && session.IsListening) _ = Released(); }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// Another key while this one is held: a shortcut such as Ctrl+C, not talking.
    public void OtherKey()
    {
        if (!session.IsListening) return;
        session.IsListening = false;
        microphone.Stop();
    }

    public async Task Released()
    {
        if (!session.IsListening) return;
        session.IsListening = false;
        var samples = microphone.Stop();
        if (clock.GetElapsedTime(startedAt) < Shortest) return;
        Listens?.Invoke(false);
        if (Wave.Peak(samples) < 0.002f) { session.Reply = Silence; return; }
        if (recognizer() is not { } speech) { session.Reply = NotReady; return; }
        var stop = (understanding = new()).Token;
        string text;
        try { text = await speech.Recognize(samples, stop); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is not ToolException) { session.Reply = $"Your words couldn't be understood ({e.GetType().Name}). Please try again."; return; }
        if (stop.IsCancellationRequested) return;
        if (text.Trim().Length == 0) { session.Reply = NothingHeard; return; }
        text = HeardNames.Correct(text.Trim());
        session.Heard = text;
        Heard?.Invoke(text);
    }

    /// Stop, or Esc: whatever was heard so far is thrown away.
    public void Cancel()
    {
        understanding?.Cancel();
        understanding = null;
        if (!session.IsListening) return;
        session.IsListening = false;
        microphone.Stop();
    }
}

/// The keys that can be held to talk. One that does nothing alone, or one that Jarvis keeps from the app in front while talking is on.
public static class TalkKeys
{
    public static readonly (string Name, string Text)[] Choices = [("rctrl", "Right Ctrl"), ("f8", "F8"), ("f9", "F9"), ("f10", "F10"), ("pause", "Pause")];

    /// Windows' virtual key, or null for one that isn't offered.
    public static int? Code(string name) => name switch
    {
        "rctrl" => 0xA3,
        "pause" => 0x13,
        ['f', .. var n] when int.TryParse(n, out int f) && f is >= 1 and <= 24 && Choices.Any(c => c.Name == name) => 0x70 + f - 1,
        _ => null,
    };

    /// The right Ctrl still works with other keys, so it isn't kept from apps; holding it and pressing another key isn't talking.
    public static bool IsKeptFromApps(string name) => name != "rctrl";
}
