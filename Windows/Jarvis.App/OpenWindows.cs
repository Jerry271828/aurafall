using System.Runtime.InteropServices;
using Jarvis.Core;

namespace Jarvis.App;

/// The windows of other apps, and the apps in the Start menu.
internal static class OpenWindows
{
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, Native.WindowProcedure procedure, nint extra);
    private static readonly HashSet<string> desktop = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    /// Apps from the Store are all shown by one program of Windows; the app itself is inside.
    private static uint ProcessOf(nint window)
    {
        uint process = Native.ProcessOf(window);
        if (Native.ClassOf(window) != "ApplicationFrameWindow") return process;
        uint inside = 0;
        EnumChildWindows(window, (child, _) =>
        {
            uint other = Native.ProcessOf(child);
            if (other != process) inside = other;
            return inside == 0;
        }, 0);
        return inside != 0 ? inside : process;
    }

    public static AppWindow Describe(nint window)
    {
        uint process = ProcessOf(window);
        return new(window, process, Native.ProgramOf(process), Native.TextOf(window), Native.FrameOf(window), Native.IsIconic(window)) { Kind = Native.ClassOf(window) };
    }

    /// All windows on the screen from front to back.
    private static List<nint> Visible()
    {
        var found = new List<nint>();
        Native.EnumWindows((window, _) => { if (Native.IsWindowVisible(window) && !Native.IsCloaked(window)) found.Add(window); return true; }, 0);
        return found;
    }

    /// Those a user would call windows: shown first, then the minimized ones.
    public static List<AppWindow> All() =>
        [.. Visible().Where(w => (Native.GetWindowLong(w, -20) & 0x80) == 0 && !desktop.Contains(Native.ClassOf(w)) && Native.TextOf(w).Length > 0)
            .Select(Describe).Where(w => w.Process != Environment.ProcessId && w.App.Length > 0 && (w.IsMinimized || w.Frame is { Width: > 1, Height: > 1 })).OrderBy(w => w.IsMinimized)];

    /// The window that has the keyboard, or the one that gets it when Jarvis's bar lets go.
    public static AppWindow? Front()
    {
        nint front = Native.GetForegroundWindow();
        if (front != 0 && Native.ProcessOf(front) != Environment.ProcessId) return Describe(front);
        return All().FirstOrDefault(w => !w.IsMinimized);
    }

    /// Menus and lists that have dropped out of a window: windows of their own, without a title, in front of it.
    public static List<nint> Dropped(AppWindow window) =>
        [.. Visible().TakeWhile(w => w != window.Handle).Where(w => Native.ProcessOf(w) == Native.ProcessOf(window.Handle) && (Native.ClassOf(w) == "#32768" || Native.TextOf(w).Length == 0)
            && Native.FrameOf(w) is { Width: > 8, Height: > 8 }).Take(4)];

    public static IReadOnlyList<ScreenRect> OfPasswordApps() => [.. Visible().Where(w => !Native.IsIconic(w)).Select(Describe).Where(w => PasswordApps.Has(w.App)).Select(w => w.Frame.Inflate(2))];

    // MARK: The Start menu

    private static (List<(string Name, string Id)> Apps, long At)? menu;
    private static readonly Dictionary<string, string> nicknames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["explorer"] = "File Explorer", ["files"] = "File Explorer", ["vs code"] = "Visual Studio Code", ["vscode"] = "Visual Studio Code", ["edge"] = "Microsoft Edge", ["chrome"] = "Google Chrome",
        ["cmd"] = "Command Prompt", ["powershell"] = "Windows PowerShell", ["terminal"] = "Terminal", ["windows terminal"] = "Terminal", ["calc"] = "Calculator", ["teams"] = "Microsoft Teams",
    };

    /// Names and ids of everything in the Start menu.
    private static List<(string Name, string Id)> Installed()
    {
        if (menu is { } known && Environment.TickCount64 - known.At < 60_000) return known.Apps;
        var apps = new List<(string, string)>();
        var thread = new Thread(() =>
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items()) apps.Add(((string)item.Name, (string)item.Path));
            }
            catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        menu = (apps, Environment.TickCount64);
        return apps;
    }

    public static (string Name, string Id)? FindInstalled(string name)
    {
        var apps = Installed();
        if (Match(apps, name) is { } exact) return exact;
        return nicknames.TryGetValue(name.Trim(), out var full) ? Match(apps, full) : null;
    }

    internal static (string Name, string Id)? Match(IEnumerable<(string Name, string Id)> apps, string name)
    {
        name = name.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0) return null;
        // "Uninstall Foo" is never meant by "Foo".
        var fitting = apps.Where(a => a.Name.Contains(name, StringComparison.CurrentCultureIgnoreCase) && (!a.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("uninstall", StringComparison.OrdinalIgnoreCase))).ToList();
        return fitting.Count == 0 ? null : fitting
            .OrderBy(a => a.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase) ? 0 : a.Name.StartsWith(name, StringComparison.CurrentCultureIgnoreCase) ? 1 : 2)
            .ThenBy(a => a.Name.Length).First();
    }
}
