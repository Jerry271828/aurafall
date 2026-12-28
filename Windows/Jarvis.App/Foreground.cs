using Jarvis.Core;

namespace Jarvis.App;

/// Brings a window to the front, which Windows only allows now and then.
internal static class Foreground
{
    private static readonly HashSet<string> menus = new(StringComparer.OrdinalIgnoreCase) { "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "SearchApp" };
    private static readonly KeyCombo escape = KeyCombo.Parse("esc");

    private static bool Is(nint window) => Native.GetForegroundWindow() is var front && front != 0 && (front == window || Native.GetAncestor(front, 3) == window);

    /// Called on a thread with windows. False if Windows refused.
    public static async Task<bool> Take(nint window, CancellationToken pass)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            Gate.Check(pass);
            nint front = Native.GetForegroundWindow();
            // An open Start menu keeps the keyboard until it is closed. Now and then it does so unseen, and then Esc doesn't help.
            if (attempt is 1 or 4 && front != 0 && !Native.IsCloaked(front) && menus.Contains(Native.ProgramOf(Native.ProcessOf(front))))
            {
                await Hands.FreeKeys(pass);   // the user may still hold the shortcut, and Ctrl+Esc opens the Start menu
                Hands.Press(escape, pass);
                await Task.Delay(250, pass);
            }
            // Windows only lets a window forward now and then, but always while Alt goes down and up.
            else if (attempt > 0) { await Hands.FreeKeys(pass); Hands.TapAlt(); }
            if (attempt is 3 && front != 0)
            {
                uint other = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _), own = Native.GetCurrentThreadId();
                bool isTied = other != own && Native.AttachThreadInput(own, other, true);
                Native.SetForegroundWindow(window);
                if (isTied) Native.AttachThreadInput(own, other, false);
            }
            else Native.SetForegroundWindow(window);
            for (int i = 0; i < 8 && !Is(window); i++) await Task.Delay(40, pass);
            if (!Is(window)) continue;
            // A menu that closes gives the keyboard back to the app before it, a moment later. Then this one has to be brought forward again.
            for (int i = 0; attempt > 0 && i < 8 && Is(window); i++) await Task.Delay(50, pass);
            if (Is(window)) return true;
        }
        return false;
    }
}
