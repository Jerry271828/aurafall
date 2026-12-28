namespace Jarvis.Core;

/// Between Claude and the mouse and keyboard. It is shut from any thread, at once, by the user's own mouse and keyboard, by Esc Esc and by Stop.
/// Whatever is under way holds the pass it got when its request began, and that pass never works again.
public sealed class Gate
{
    private CancellationTokenSource current = new();

    public CancellationToken Pass => Volatile.Read(ref current).Token;

    public void Shut()
    {
        var old = Interlocked.Exchange(ref current, new CancellationTokenSource());
        // Set at once; those waiting on it are told on another thread, so the thread that watches the mouse is never held up.
        _ = old.CancelAsync();
    }

    public static void Check(CancellationToken pass)
    {
        if (pass.IsCancellationRequested) throw new StoppedException();
    }
}
