namespace Jarvis.Core;

public enum PhaseKind { Idle, Thinking, Acting, Asking, Confirming, Error }

/// What Jarvis is doing, and the words for it: the action, the question, what waits for a yes, or what went wrong.
public sealed record Phase(PhaseKind Kind, string Text = "")
{
    public static readonly Phase Idle = new(PhaseKind.Idle), Thinking = new(PhaseKind.Thinking);
    public static Phase Acting(string what) => new(PhaseKind.Acting, what);
}

/// Something that sends, buys, deletes or closes, waiting for the user's yes.
public sealed record Confirmation(Guid Id, string What, DateTimeOffset Asked, DateTimeOffset Ends);

/// One conversation, as the bar shows it. Everything here belongs to the thread of the bar.
public sealed class Session(TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private Phase phase = Phase.Idle;
    private string reply = "";
    private TaskCompletionSource<string?>? answer;
    private (Confirmation Question, TaskCompletionSource<bool> Reply)? confirming;

    public event Action? Changed;

    public Phase Phase { get => phase; set { if (phase != value) { phase = value; Changed?.Invoke(); } } }
    public string Reply { get => reply; set { if (reply != value) { reply = value; Changed?.Invoke(); } } }
    public Confirmation? Confirmation => confirming?.Question;
    private bool isListening;
    private string heard = "";
    /// The microphone is on, while the user holds the key to talk.
    public bool IsListening { get => isListening; set { if (isListening != value) { isListening = value; Changed?.Invoke(); } } }
    private bool isSpeaking;
    /// An answer is being read aloud, so Stop has something to stop.
    public bool IsSpeaking { get => isSpeaking; set { if (isSpeaking != value) { isSpeaking = value; Changed?.Invoke(); } } }
    /// What was understood the last time the user talked, so they can see it.
    public string Heard { get => heard; set { if (heard != value) { heard = value; Changed?.Invoke(); } } }
    /// What the user typed instead of a yes to the last question, if it was more than a no.
    public string? Objection { get; private set; }
    public bool IsWorking => phase.Kind is PhaseKind.Thinking or PhaseKind.Acting or PhaseKind.Asking or PhaseKind.Confirming;
    /// The user has a question to read or answer, so what they do with the mouse is not taking over.
    public bool IsUsersTurn => phase.Kind is PhaseKind.Asking or PhaseKind.Confirming;

    public string Label => isListening ? "Listening" : phase.Kind switch
    {
        PhaseKind.Idle => "Ready",
        PhaseKind.Thinking => "Thinking",
        PhaseKind.Acting => phase.Text,
        PhaseKind.Asking => "Waiting for you",
        PhaseKind.Confirming => "Waiting for your yes",
        _ => "Something went wrong",
    };

    /// How long a question waits. Nobody may be there, so then nothing happens.
    public static readonly TimeSpan ConfirmPatience = TimeSpan.FromMinutes(2), AskPatience = TimeSpan.FromMinutes(10);
    /// A click or key meant for something else, just as the question appears, is no yes.
    public static readonly TimeSpan TooSoon = TimeSpan.FromMilliseconds(500);

    /// Waits for the user's answer. Null: there was none.
    public async Task<string?> Ask(string question, CancellationToken pass)
    {
        if (IsUsersTurn) throw new ToolException("Another question is still waiting for the user.");
        var waiting = answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Reply = question;
        Phase = new(PhaseKind.Asking, question);
        try { return await waiting.Task.WaitAsync(AskPatience, clock, pass); }
        catch (TimeoutException) { return null; }
        finally
        {
            if (answer == waiting) answer = null;
            if (phase.Kind == PhaseKind.Asking) Phase = Phase.Thinking;
        }
    }

    /// True only if the user says yes to this very question. No answer, Stop and anything unclear are a no.
    public async Task<bool> Confirm(string what, CancellationToken pass)
    {
        if (IsUsersTurn) throw new ToolException("Another question is still waiting for the user.");
        var now = clock.GetUtcNow();
        var question = new Confirmation(Guid.NewGuid(), what, now, now + ConfirmPatience);
        var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        confirming = (question, waiting);
        Objection = null;
        Phase = new(PhaseKind.Confirming, what);
        try { return await waiting.Task.WaitAsync(ConfirmPatience, clock, pass) && !pass.IsCancellationRequested; }
        catch (TimeoutException) { return false; }
        finally
        {
            if (confirming?.Question.Id == question.Id) confirming = null;
            if (phase.Kind == PhaseKind.Confirming) Phase = Phase.Thinking;
        }
    }

    /// The Yes and No buttons. `id` is the question they were shown for.
    public void Decide(Guid id, bool isYes)
    {
        if (confirming is not { } now || now.Question.Id != id) return;
        if (isYes && clock.GetUtcNow() - now.Question.Asked < TooSoon) return;
        now.Reply.TrySetResult(isYes);
    }

    /// Takes typed words as the answer to what is being asked. False: nothing is, so it is a new request.
    public bool TakeAnswer(string text)
    {
        if (confirming is { } now)
        {
            bool isYes = Words.IsYes(text);
            if (!isYes && !Words.IsNo(text)) Objection = text;
            now.Reply.TrySetResult(isYes);
            return true;
        }
        return answer?.TrySetResult(text) ?? false;
    }

    /// Everything that waits is over.
    public void Settle()
    {
        confirming?.Reply.TrySetResult(false);
        answer?.TrySetResult(null);
        confirming = null;
        answer = null;
    }
}

public static class Words
{
    private static readonly HashSet<string> yes = ["yes", "y", "yeah", "yep", "sure", "ok", "okay", "go ahead", "do it", "yes please", "yes go ahead", "yes do it", "confirm", "approve",
        "是", "是的", "好", "好的", "可以", "确认", "同意", "继续"];
    private static readonly HashSet<string> no = ["", "no", "n", "nope", "nah", "no thanks", "don t", "do not", "never mind", "不", "不是", "不要", "不行", "不可以", "算了"];
    private static readonly HashSet<string> stop = ["stop", "stop it", "cancel", "stop now", "please stop", "停", "停下", "停止", "停一下", "取消"];

    private static string Plain(string text) =>
        string.Join(' ', new string([.. text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// Only as the whole text: "yes, but to Sam" is a change, not a yes.
    public static bool IsYes(string text) => yes.Contains(Plain(text));
    public static bool IsNo(string text) => no.Contains(Plain(text)) || IsStop(text);
    public static bool IsStop(string text) => stop.Contains(Plain(text));
}
