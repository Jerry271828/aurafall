using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// They share one screen, mouse and keyboard.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Jarvis.WindowsTests;

/// Helpers for tests on a real Windows desktop.
internal static class Desk
{
    /// Pictures to look at afterwards.
    public static readonly string Pictures = Directory.CreateDirectory(Environment.GetEnvironmentVariable("JARVIS_PICTURES") ?? Path.Combine(Path.GetTempPath(), "jarvis-pictures")).FullName;
    public static readonly string Fake = Path.Combine(AppContext.BaseDirectory, "FakeClaude.exe");

    /// Runs a test on a thread with windows of its own.
    public static void Run(Func<Task> test, int seconds = 60)
    {
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            limit.Tick += (_, _) => { problem = new TimeoutException($"The test took longer than {seconds} s."); frame.Continue = false; };
            limit.Start();
            async void Go()
            {
                try { await test(); } catch (Exception e) { problem = e; }
                frame.Continue = false;
            }
            dispatcher.BeginInvoke(Go);
            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (problem is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
    }

    public static Task Until(Func<bool> isTrue, Func<string> what, int seconds = 15) => Until(() => isTrue() ? "" : null, what, seconds);
    public static Task<T> Until<T>(Func<T?> get, string what, int seconds = 15) where T : class => Until(get, () => what, seconds);
    /// `what`: asked for only when time is up, so it can say how things are then.
    public static async Task<T> Until<T>(Func<T?> get, Func<string> what, int seconds = 15) where T : class
    {
        var end = Environment.TickCount64 + seconds * 1000;
        while (true)
        {
            try { if (get() is { } found) return found; } catch (ElementNotAvailableException) { }
            if (Environment.TickCount64 > end) { Shoot("missing"); throw new TimeoutException("This never happened: " + what()); }
            await Task.Delay(50);
        }
    }
    public static Task Until(Func<bool> isTrue, string what, int seconds = 15) => Until(() => isTrue() ? "" : null, what, seconds);

    /// How one of Jarvis's own windows looks. It isn't in pictures of the screen.
    public static IEnumerable<T> Find<T>(DependencyObject under) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(under); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(under, i);
            if (child is T found) yield return found;
            foreach (var inner in Find<T>(child)) yield return inner;
        }
    }

    public static void Draw(Window window, string name)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var picture = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth * 1.5 + 60), (int)Math.Ceiling(content.ActualHeight * 1.5 + 60), 144, 144, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var d = drawing.RenderOpen())
        {
            d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x7A, 0x9C, 0xB8)), null, new Rect(0, 0, picture.Width, picture.Height));
            d.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(20, 20, content.ActualWidth, content.ActualHeight));
        }
        picture.Render(drawing);
        Save(picture, name);
    }

    public static void Save(BitmapSource picture, string name)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(Pictures, name + ".png"));
        png.Save(file);
    }

    /// The whole main screen.
    public static void Shoot(string name)
    {
        using var picture = new System.Drawing.Bitmap(GetSystemMetrics(0), GetSystemMetrics(1));
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(0, 0, 0, 0, picture.Size);
        picture.Save(Path.Combine(Pictures, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    /// Keys as from a real keyboard: without Jarvis's mark.
    public static void Keys(params (byte Code, bool Down)[] keys)
    {
        foreach (var (code, down) in keys) { keybd_event(code, 0, down ? 0u : 2u, 0); Thread.Sleep(15); }
    }
    /// Leaves an open Start menu, which some of these machines begin with.
    public static async Task CloseMenus()
    {
        // GitHub's Windows 11 keeps offering to install Linux, in a window that comes to the front by itself. Only there: elsewhere it may be somebody's work.
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") foreach (var p in Process.GetProcessesByName("wsl")) try { p.Kill(); } catch (Exception) { }
        for (int i = 0; i < 5 && Jarvis.App.OpenWindows.Front()?.App is "SearchHost" or "StartMenuExperienceHost"; i++) { Tap(0x1B); await Task.Delay(500); }
        if (Jarvis.App.OpenWindows.Front()?.App is not ("SearchHost" or "StartMenuExperienceHost")) return;
        // On a session nobody has used yet it can have the keyboard unseen. The first click of a user ends that: here on an empty part of the taskbar.
        mouse_event(0x8001, 65535 * 7 / 10, 65535 * 97 / 100, 0, 0);
        mouse_event(2, 0, 0, 0, 0);
        mouse_event(4, 0, 0, 0, 0);
        await Task.Delay(700);
    }
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);
    public static void Tap(params byte[] together) => Keys([.. together.Select(k => (k, true)), .. together.Reverse().Select(k => (k, false))]);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
}

/// The real Jarvis.exe with a pretend Claude, looked at and used from outside.
internal sealed class RunningJarvis : IDisposable
{
    public readonly string Folder = Directory.CreateTempSubdirectory("jarvis-app-").FullName;
    public readonly Process Process;

    public RunningJarvis(string? claude = null, string more = "")
    {
        File.WriteAllText(Path.Combine(Folder, "settings.json"), $$"""{ "ClaudePath": {{System.Text.Json.JsonSerializer.Serialize(claude ?? Desk.Fake)}}, "Shortcut": "ctrl+alt+j"{{more}} }""");
        Process = Start();
    }
    public Process Start() => Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Jarvis.exe")) { ArgumentList = { "--data", Folder }, UseShellExecute = false })!;

    public Task<AutomationElement> Bar() => Desk.Until(() => AutomationElement.RootElement.FindFirst(TreeScope.Children, new AndCondition(
        new PropertyCondition(AutomationElement.ProcessIdProperty, Process.Id), new PropertyCondition(AutomationElement.NameProperty, "Jarvis"))), "Jarvis's bar is there");
    public async Task<AutomationElement> Part(string name) { var bar = await Bar(); return await Desk.Until(() => bar.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)), name + " is there"); }
    private async Task<AutomationElement> Field() { var bar = await Bar(); return await Desk.Until(() => bar.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.NameProperty, "Ask Jarvis"), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))), "the field is there"); }   // its hint has the same words
    public string Reply(AutomationElement bar) => bar.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Jarvis's answer")) is { } box ? ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).Current.Value : "";

    /// Puts the words into the bar's field and presses Return on the keyboard. Opens the bar with the shortcut if it doesn't have the keyboard, as a user would.
    public async Task Ask(string text)
    {
        var field = await Field();
        // A window can hold the cursor while another one, such as an open Start menu, still gets the keys.
        bool HasKeyboard() { try { return field.Current.HasKeyboardFocus && Jarvis.App.Native.ProcessOf(Jarvis.App.Native.GetForegroundWindow()) == Process.Id; } catch (ElementNotAvailableException) { return false; } }
        for (int i = 0; i < 3 && !HasKeyboard(); i++)
        {
            Desk.Tap(0x11, 0x12, 0x4A);
            for (int wait = 0; wait < 30 && !HasKeyboard(); wait++) await Task.Delay(100);
            field = await Field();
        }
        Assert.True(HasKeyboard(), $"The bar has the keyboard. It is with {AutomationElement.FocusedElement?.Current.Name} of {Jarvis.App.OpenWindows.Front()?.App}");
        ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);
        Desk.Tap(0x0D);
    }

    public void Dispose()
    {
        try { Process.Kill(true); Process.WaitForExit(5000); } catch (InvalidOperationException) { }
        for (int i = 0; i < 20; i++) try { Directory.Delete(Folder, true); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }
}
