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
            else if (message is 0x0100 or 0x0104)   // going down
            {
                bool isOnJarvis = IsJarvis(Native.GetForegroundWindow());
                if (e.Code == 0x1B) takeover.PressedEsc(isOnJarvis); else takeover.Used(isOnJarvis);
            }
        }
        return Native.CallNextHookEx(0, code, message, data);
    }

    public void Dispose() => dispatcher?.InvokeShutdown();
}
