using System.Runtime.InteropServices;
using System.Windows.Threading;
using Jarvis.Core;

namespace Jarvis.App;

/// Watches the mouse and keyboard for the user's own hands, on a thread that does nothing else: Windows drops a watch that is slow to answer.
/// It never keeps or passes on what is typed, only that something was, and Esc.
internal sealed class Watch : IDisposable
{
    private readonly Takeover takeover;
    private readonly Native.HookProcedure onKey, onMouse;   // kept, or they would be cleared away while Windows still calls them
    private readonly ManualResetEventSlim knockedMouse = new(), knockedKeys = new();
    private Dispatcher? dispatcher;
    private nint keys, mouse;
    private bool isTalkHeld;

    public enum TalkKeyEvent { Down, Up, Other }
    /// The key held to talk, as Windows numbers it; 0 while talking is off.
    public volatile int TalkKey;
    /// Whether apps in front get it. Not a key that also works with others, such as the right Ctrl.
    public volatile bool KeepsTalkKey;
    /// Raised on the watching thread, so whoever listens has to be quick.
    public event Action<TalkKeyEvent>? Talk;
    /// A yes is waiting, and Tab gives it. Only then is it kept from apps, and never while the user is typing or in Jarvis's own windows, where it moves on as usual.
    public volatile bool TabIsYes;
    public event Action? Tab;
    /// Somebody filling in a form presses Tab without having read anything.
    private const long TypingTime = 1500;
    private long typedAt = long.MinValue / 2;
    private bool isTabTaken;
    /// The user pressed a mouse button, or scrolled. Raised on the watching thread.
    public event Action<ScreenPoint>? Clicked;
    public event Action? Scrolled;
    /// Esc, anywhere. Raised on the watching thread.
    public event Action? Escaped;

    public Watch(Takeover takeover)
    {
        this.takeover = takeover;
        (onKey, onMouse) = (Key, Mouse);
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            Install();
            ready.Set();
            Dispatcher.Run();
            Remove();
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Watch" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
    }

    private void Install()
    {
        nint module = Native.GetModuleHandle(null);
        keys = Native.SetWindowsHookEx(13, onKey, module, 0);
        mouse = Native.SetWindowsHookEx(14, onMouse, module, 0);
    }
    private void Remove()
    {
        if (keys != 0) Native.UnhookWindowsHookEx(keys);
        if (mouse != 0) Native.UnhookWindowsHookEx(mouse);
        keys = mouse = 0;
    }

    /// Whether the user would be noticed right now. Puts the watch back if Windows has dropped it.
    public Task<bool> Works(CancellationToken pass) => Task.Run(async () =>
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Gate.Check(pass);
            knockedMouse.Reset();
            knockedKeys.Reset();
            try { Hands.Knock(); } catch (ToolException) { return false; }
            if (knockedMouse.Wait(300, pass) && knockedKeys.Wait(300, pass)) return true;
            await dispatcher!.InvokeAsync(() => { Remove(); Install(); });
        }
        return false;
    }, pass);

    private static bool IsJarvis(nint window) => window != 0 && Native.ProcessOf(window) == Environment.ProcessId;

    private nint Mouse(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var e = Marshal.PtrToStructure<Native.MouseHook>(data);
            if (e.Extra == Hands.Mark) knockedMouse.Set();
            else
            {
                bool isOnJarvis = IsJarvis(Native.WindowFromPoint(e.At));
                if (message == 0x0200) takeover.Moved(new(e.At.X, e.At.Y), isOnJarvis); else takeover.Used(isOnJarvis);
                if (message is 0x0201 or 0x0204) Clicked?.Invoke(new(e.At.X, e.At.Y)); else if (message is 0x020A or 0x020E) Scrolled?.Invoke();
            }
        }
        return Native.CallNextHookEx(0, code, message, data);
    }

    private nint Key(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var e = Marshal.PtrToStructure<Native.KeyHook>(data);
            if (e.Extra == Hands.Mark) knockedKeys.Set();
            else
            {
                bool isDown = message is 0x0100 or 0x0104, isUp = message is 0x0101 or 0x0105;
                if (e.Code == 0x09)
                {
                    if (isUp && isTabTaken) { isTabTaken = false; return 1; }
                    bool isAlone = (e.Flags & 0x20) == 0 && !Native.IsDown(0x11) && !Native.IsDown(0x10) && !Native.IsDown(0x5B) && !Native.IsDown(0x5C);
                    if (isDown && isAlone && TabIsYes && Environment.TickCount64 - typedAt > TypingTime && !IsJarvis(Native.GetForegroundWindow()))
                    {
                        if (!isTabTaken) { isTabTaken = true; Tab?.Invoke(); }
                        return 1;
                    }
                }
                else if (isDown) typedAt = Environment.TickCount64;
                int talk = TalkKey;
                bool isTalk = talk != 0 && e.Code == talk;
                if (isDown)
                {
                    bool isOnJarvis = IsJarvis(Native.GetForegroundWindow());
                    if (e.Code == 0x1B) { takeover.PressedEsc(isOnJarvis); Escaped?.Invoke(); } else takeover.Used(isOnJarvis);
                }
                if (isTalk)
                {
                    if (isDown && !isTalkHeld) { isTalkHeld = true; Talk?.Invoke(TalkKeyEvent.Down); }
                    else if (isUp && isTalkHeld) { isTalkHeld = false; Talk?.Invoke(TalkKeyEvent.Up); }
                    if (KeepsTalkKey) return 1;
                }
                else if (isDown && isTalkHeld) Talk?.Invoke(TalkKeyEvent.Other);
                if (talk == 0) isTalkHeld = false;
            }
        }
        return Native.CallNextHookEx(0, code, message, data);
    }

    public void Dispose() => dispatcher?.InvokeShutdown();
}
