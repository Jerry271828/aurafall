namespace Jarvis.Core;

/// Notices when the user takes the mouse or keyboard while Jarvis is using them. Called from the thread that watches both, so it must be quick.
public sealed class Takeover(Gate gate, TimeProvider? clock = null)
{
    /// A bumped desk moves the mouse a little. This far within so long is a hand.
    public const int Nudge = 14;
    private static readonly TimeSpan nudgeTime = TimeSpan.FromMilliseconds(500), escTime = TimeSpan.FromSeconds(1);
    /// Hands count as off the mouse and keyboard after this long.
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1);

    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Lock guard = new();
    private bool isArmed, isWorking;
    private ScreenPoint? movedFrom;
    private long movedAt, escAt = long.MinValue, humanAt = long.MinValue;

    /// The user took over, or pressed Esc twice. Raised on the watching thread, after the gate has been shut.
    public event Action<bool>? Taken;

    /// Jarvis has begun to use the mouse and keyboard for a request.
    public void Arm() { lock (guard) { isArmed = true; movedFrom = null; } }
    /// The request is over, or the user is being asked something.
    public void Disarm() { lock (guard) isArmed = false; }
    public bool IsArmed { get { lock (guard) return isArmed; } }
    /// Whether there is anything Esc Esc could stop.
    public bool IsWorking { get { lock (guard) return isWorking; } set { lock (guard) { isWorking = value; if (!value) isArmed = false; } } }

    private bool Within(long since, TimeSpan time) => since != long.MinValue && clock.GetElapsedTime(since) < time;
    public bool IsQuiet { get { lock (guard) return !Within(humanAt, Quiet); } }
    /// Whether the mouse and keyboard have been left alone for so long.
    public bool IsQuietFor(TimeSpan time) { lock (guard) return !Within(humanAt, time); }
    /// Sending the request with Return isn't taking over.
    public void Forget() { lock (guard) (humanAt, movedFrom) = (long.MinValue, null); }

    /// `isOnJarvis`: the mouse is on one of Jarvis's own windows, or what is typed goes there.
    public void Moved(ScreenPoint to, bool isOnJarvis)
    {
        lock (guard)
        {
            if (movedFrom is not { } from || !Within(movedAt, nudgeTime)) { (movedFrom, movedAt) = (to, clock.GetTimestamp()); return; }
            if (Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y) < Nudge) return;
            (movedFrom, movedAt) = (to, clock.GetTimestamp());
        }
        Used(isOnJarvis);
    }

    public void Used(bool isOnJarvis)
    {
        lock (guard)
        {
            humanAt = clock.GetTimestamp();
            if (!isArmed || isOnJarvis) return;
            isArmed = false;
            gate.Shut();
        }
        Taken?.Invoke(false);
    }

    public void PressedEsc(bool isOnJarvis)
    {
        lock (guard)
        {
            bool isSecond = Within(escAt, escTime);
            escAt = isSecond ? long.MinValue : clock.GetTimestamp();
            if (!isSecond || !isWorking) goto used;
            isArmed = false;
            gate.Shut();
        }
        Taken?.Invoke(true);
        return;
        used: Used(isOnJarvis);
    }
}
