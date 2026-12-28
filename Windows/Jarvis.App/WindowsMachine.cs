using System.Diagnostics;
using Jarvis.Core;

namespace Jarvis.App;

/// This PC.
internal sealed class WindowsMachine : IMachine
{
    /// Jarvis's own windows get out of the way of a click, and let go of the keyboard.
    public Action StepAside { get; init; } = () => { };
    public Action ReleaseKeyboard { get; init; } = () => { };
    private readonly int trust = Native.TrustOf((uint)Environment.ProcessId) ?? 0x2000;

    // MARK: Looking

    public Task<Picture> Capture(CancellationToken pass)
    {
        // The screen the user works on: the one with the window in front, or else with the mouse.
        var middle = OpenWindows.Front() is { IsMinimized: false, Frame: { IsEmpty: false } frame } ? frame.Center : Native.Pointer;
        return Task.Run(() => { Gate.Check(pass); return ScreenPictures.Take(Native.ScreenAt(middle).Whole, OpenWindows.OfPasswordApps); }, pass);
    }

    public IReadOnlyList<AppWindow> Windows() => OpenWindows.All();
    public AppWindow? Front() => OpenWindows.Front();
    public Task<ElementList?> Read(AppWindow window, int most, TimeSpan limit, CancellationToken pass) => PasswordApps.Has(window.App) ? throw new ToolException(PasswordApps.Refusal) : WindowReader.Read(window, most, limit, pass);
    public Task<string> ReadText(AppWindow window, TimeSpan limit, CancellationToken pass) => PasswordApps.Has(window.App) ? throw new ToolException(PasswordApps.Refusal) : WindowReader.ReadText(window, limit, pass);
    public Task<string?> NameAt(ScreenPoint at, CancellationToken pass) => WindowReader.NameAt(at, pass);
    public Task<FocusedBox> Focused(CancellationToken pass) => WindowReader.Focused(pass);
    public Task<ElementInfo?> Now(ListedElement element, CancellationToken pass) => WindowReader.Now(element, pass);

    // MARK: Whether it may

    public const string Administrator = "This window runs as administrator, and Windows doesn't let Jarvis use it. The user has to do this part.";

    public string? Obstacle(ScreenPoint? at)
    {
        nint desktop = Native.OpenInputDesktop(0, false, 0x0100);
        if (desktop == 0) return "The PC is locked, or Windows is asking for permission. The user has to do this part.";
        Native.CloseDesktop(desktop);

        nint Target() => at is { } p ? Native.GetAncestor(Native.WindowFromPoint(new() { X = p.X, Y = p.Y }), 2) : Native.GetForegroundWindow();
        bool IsOwn(nint w) => w != 0 && Native.ProcessOf(w) == Environment.ProcessId;
        nint target = Target();
        if (IsOwn(target))
        {
            if (at is null) ReleaseKeyboard(); else StepAside();
            target = Target();
            if (IsOwn(target)) return at is null ? "Jarvis's own window has the keyboard. Open the app this is meant for first." : "One of Jarvis's own windows is there. Only the user uses those.";
        }
        if (target == 0) return null;
        var window = OpenWindows.Describe(target);
        if (PasswordApps.Has(window.App)) return PasswordApps.Refusal;
        // The window belongs to its frame, but what counts is who gets the input.
        return (Native.TrustOf(Native.ProcessOf(target)) ?? int.MaxValue) > trust ? Administrator : null;
    }

    // MARK: Acting

    public Task Move(ScreenPoint to, CancellationToken pass) => Task.Run(() => Hands.Move(to, pass), pass);
    public Task Click(ScreenPoint at, bool isRight, int count, CancellationToken pass) => Task.Run(() => Hands.Click(at, isRight, count, pass), pass);
    public Task Drag(ScreenPoint from, ScreenPoint to, CancellationToken pass) => Task.Run(() => Hands.Drag(from, to, pass), pass);
    public Task Scroll(ScreenPoint at, int right, int down, CancellationToken pass) => Task.Run(() => Hands.Scroll(at, right, down, pass), pass);
    public Task Type(string text, bool softBreaks, CancellationToken pass) => Task.Run(() => Hands.Type(text, softBreaks, pass), pass);
    public Task Press(KeyCombo keys, CancellationToken pass) => Task.Run(() => Hands.Press(keys, pass), pass);
    public Task<bool> Press(ListedElement element, CancellationToken pass) => WindowReader.Press(element, pass);
    public Task SetValue(ListedElement element, string text, CancellationToken pass) => WindowReader.SetValue(element, text, pass);

    // MARK: Apps

    private static async Task<bool> Until(Func<bool> isTrue, double seconds, CancellationToken pass)
    {
        for (long end = Environment.TickCount64 + (long)(seconds * 1000); !isTrue();)
        {
            if (Environment.TickCount64 > end) return false;
            await Task.Delay(50, pass);
        }
        return true;
    }

    public async Task<string> Open(string name, CancellationToken pass)
    {
        name = Environment.ExpandEnvironmentVariables(name.Trim().Trim('"'));
        if (name.StartsWith('~')) name = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + name[1..];
        bool isPath = Path.IsPathFullyQualified(name);
        if (isPath && !File.Exists(name) && !Directory.Exists(name)) throw new ToolException("There is no such file or folder.");

        if (!isPath && Windows().FirstOrDefault(w => w.App.Equals(name, StringComparison.OrdinalIgnoreCase) || w.Title.EndsWith(name, StringComparison.CurrentCultureIgnoreCase)) is { } open)
        {
            await Bring(open, pass);
            return $"{open.App} was open already and is in front now.";
        }
        var before = Windows().Select(w => w.Handle).ToHashSet();
        nint front = Native.GetForegroundWindow();
        string shown = name;
        ProcessStartInfo start;
        if (isPath) start = new(name) { UseShellExecute = true };
        else
        {
            var app = await Task.Run(() => OpenWindows.FindInstalled(name), pass) ?? throw new ToolException($"There is no app called {name} in the Start menu.");
            if (PasswordApps.Has(app.Name)) throw new ToolException(PasswordApps.Refusal);
            shown = app.Name;
            start = new("explorer.exe", $"\"shell:AppsFolder\\{app.Id}\"") { UseShellExecute = false };
        }
        Gate.Check(pass);
        try { using var _ = Process.Start(start); }
        catch (System.ComponentModel.Win32Exception e) { throw new ToolException($"Windows couldn't open {shown}: {e.Message}"); }

        AppWindow? fresh = null;
        bool Came()
        {
            fresh = Windows().FirstOrDefault(w => !before.Contains(w.Handle) && !w.IsMinimized);
            return fresh is not null || Native.GetForegroundWindow() != front && Front() is { } now && now.Title.Contains(shown, StringComparison.CurrentCultureIgnoreCase);
        }
        if (!await Until(Came, 12, pass)) return $"Started {shown}, but no window of it has shown up yet. Look at the screenshot.";
        if (fresh is not null)
        {
            await Task.Delay(300, pass);   // some show a first window and replace it
            if (Native.GetForegroundWindow() != fresh.Handle && Native.IsWindow(fresh.Handle)) try { await Bring(fresh, pass); } catch (ToolException) { return $"Opened {shown}, but Windows didn't bring it to the front. Click on it."; }
        }
        return $"Opened {shown}.";
    }

    public async Task OpenPage(Uri page, CancellationToken pass)
    {
        Gate.Check(pass);
        try { using var _ = Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception e) { throw new ToolException("Windows couldn't open the page: " + e.Message); }
        await Until(() => Front() is { } front && KnownApps.IsBrowser(front.App), 8, pass);
    }

    public async Task Bring(AppWindow window, CancellationToken pass)
    {
        Gate.Check(pass);
        if (Native.IsIconic(window.Handle)) Native.ShowWindow(window.Handle, 9);
        bool IsThere() => Native.GetForegroundWindow() is var front && (front == window.Handle || Native.GetAncestor(front, 3) == window.Handle);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            // Windows only lets the program that got the last key or click change what is in front.
            if (attempt > 0) Hands.Knock();
            if (attempt == 2)
            {
                uint other = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _), own = Native.GetCurrentThreadId();
                Native.AttachThreadInput(own, other, true);
                Native.SetForegroundWindow(window.Handle);
                Native.AttachThreadInput(own, other, false);
            }
            else Native.SetForegroundWindow(window.Handle);
            if (await Until(IsThere, 0.4, pass)) return;
        }
        throw new ToolException($"Windows didn't bring {window.App} to the front. Click on its window or in the taskbar.");
    }

    public async Task Arrange(AppWindow window, string action, ScreenRect? frame, CancellationToken pass)
    {
        Gate.Check(pass);
        nint w = window.Handle;
        if ((Native.TrustOf(Native.ProcessOf(w)) ?? int.MaxValue) > trust) throw new ToolException(Administrator);
        if (action is "minimize") { Native.ShowWindow(w, 6); return; }
        if (action is "maximize") { Native.ShowWindow(w, 3); await Bring(window, pass); return; }
        if (Native.IsIconic(w) || Native.IsZoomed(w)) { Native.ShowWindow(w, 9); await Task.Delay(250, pass); }
        if (action is "tile_left" or "tile_right")
        {
            var work = Native.ScreenAt(Native.FrameOf(w).Center).Work;
            int half = work.Width / 2;
            frame = action == "tile_left" ? work with { Width = half } : new(work.X + half, work.Y, work.Width - half, work.Height);
        }
        if (frame is { } f)
        {
            // Windows counts an invisible edge for resizing as part of the window.
            Native.GetWindowRect(w, out var outer);
            var (whole, seen) = (outer.ToScreen(), Native.FrameOf(w));
            Native.SetWindowPos(w, 0, f.X - (seen.X - whole.X), f.Y - (seen.Y - whole.Y), f.Width + whole.Width - seen.Width, f.Height + whole.Height - seen.Height, Native.NoZOrder);
        }
        await Bring(window, pass);
    }

    public Task Close(AppWindow window, CancellationToken pass)
    {
        Gate.Check(pass);
        if (!Native.PostMessage(window.Handle, 0x0010, 0, 0)) throw new ToolException(Administrator);
        return Task.CompletedTask;
    }

    public Task Kill(AppWindow window, CancellationToken pass)
    {
        Gate.Check(pass);
        try { using var process = Process.GetProcessById((int)window.Process); process.Kill(); }
        catch (ArgumentException) { }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new ToolException("Windows didn't let Jarvis end it."); }
        return Task.CompletedTask;
    }
}
