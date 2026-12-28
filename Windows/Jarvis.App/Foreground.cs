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
        for (int attempt = 0; attempt < 4; attempt++)
        {
            Gate.Check(pass);
            nint front = Native.GetForegroundWindow();
            // An open Start menu keeps the keyboard until it is closed.
            if (attempt > 0 && front != 0 && menus.Contains(Native.ProgramOf(Native.ProcessOf(front))))
            {
                Hands.Press(escape, pass);
                await Task.Delay(250, pass);
            }
            // Only the program that got the last key or click may change what is in front.
            else if (attempt > 0) Hands.Knock();
            if (attempt == 3 && front != 0)
            {
                uint other = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _), own = Native.GetCurrentThreadId();
                bool isTied = other != own && Native.AttachThreadInput(own, other, true);
                Native.SetForegroundWindow(window);
                if (isTied) Native.AttachThreadInput(own, other, false);
            }
            else Native.SetForegroundWindow(window);
            for (int i = 0; i < 8; i++)
            {
                if (Is(window)) return true;
                await Task.Delay(40, pass);
            }
        }
        return false;
    }
}
