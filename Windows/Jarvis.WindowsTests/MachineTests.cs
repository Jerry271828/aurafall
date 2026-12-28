using System.Diagnostics;
using System.Text.Json.Nodes;
using Jarvis.App;
using Jarvis.Core;

namespace Jarvis.WindowsTests;

/// The window of TestApp, in a process of its own.
internal sealed class TestWindow : IDisposable
{
    private readonly string file = Path.GetTempFileName();
    public readonly Process Process;
    public TestWindow(string program = "TestApp", string title = "Test window") =>
        Process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, program + ".exe")) { ArgumentList = { file, title }, UseShellExecute = false })!;
    public string[] Notes { get { using var open = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); return open.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries); } }
    public Task Has(string note) => Desk.Until(() => Notes.Contains(note), () => $"“{note}” is noted. Last came: {string.Join(" | ", Notes.TakeLast(6))}");
    public async Task Ready() { await Has("shown"); await Task.Delay(200); }
    public void Dispose() { try { Process.Kill(); Process.WaitForExit(5000); } catch (InvalidOperationException) { } File.Delete(file); }
}

/// The real mouse, keyboard, screen and windows, with everything between them and Claude, but no Claude.
public abstract class WithMachine
{
    private protected sealed class Setup : IDisposable
    {
        private readonly string folder = Directory.CreateTempSubdirectory("jarvis-tools-").FullName;
        public readonly Session Session = new();
        public readonly Gate Gate = new();
        public readonly Takeover Takeover;
        public readonly WindowsMachine Machine = new();
        public readonly Watch Watch;
        public readonly Tools Tools;
        public Setup()
        {
            Takeover = new(Gate) { IsWorking = true };
            Watch = new(Takeover);
            Tools = new(Machine, Session, new(folder), Takeover) { CanNoticeUser = Watch.Works };
        }
        public Task<ToolResult> Do(string steps) => Tools.Call("do_steps", (JsonObject)JsonNode.Parse($$$"""{"steps": [{{{steps}}}]}""")!, Gate.Pass);
        public async Task<string> Well(string steps)
        {
            var result = await Do(steps);
            Assert.False(result.IsError, result.Text);
            return result.Text;
        }
        /// The number of an element in the newest list.
        public async Task<int> Number(string role, string name)
        {
            // A browser tells what is on a page a moment after it shows it, and a slow machine takes longer.
            for (long end = Environment.TickCount64 + 10_000; ; await Task.Delay(500))
            {
                var list = await Well("""{"ui_tree": {"max": 400}}""");
                if (list.Split('\n').LastOrDefault(l => l.StartsWith('#') && l.Contains($" {role} \"{name}\"")) is { } line) return int.Parse(line[1..line.IndexOf(' ')]);
                if (Environment.TickCount64 > end) throw new Exception($"No {role} “{name}” in:\n{list}");
            }
        }
        public async Task<string> Center(string role, string name)
        {
            var element = $"#{await Number(role, name)} ";
            var line = (await Well("""{"ui_tree": {"max": 400}}""")).Split('\n').Last(l => l.Contains($" {role} \"{name}\""));
            var at = line[(line.LastIndexOf('@') + 1)..].Split(',');
            return $"\"x\": {at[0]}, \"y\": {at[1]}";
        }
        public void Dispose() { Watch.Dispose(); Directory.Delete(folder, true); }
    }

    private protected static void Run(Func<Setup, TestWindow, Task> test) => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        using var s = new Setup();
        using var window = new TestWindow();
        await window.Ready();
        await s.Well("""{"window_action": {"action": "focus", "app": "TestApp"}}""");
        await test(s, window);
    });
}

public sealed class MachineTests : WithMachine
{
    [Fact] public void TypesAndLooksWhetherItArrived() => Run(async (s, w) =>
    {
        await s.Well($$$"""{"click": { {{{await s.Center("edit", "Line")}}} }}, {"type_text": "Héllo wörld, 你好 👋🏽 “ok”"}""");
        await w.Has("line Héllo wörld, 你好 👋🏽 “ok”");
        await s.Well($$$"""{"click": { {{{await s.Center("edit", "Page")}}} }}, {"type_text": "one\n\ttwo\nthree"}""");
        Assert.Contains("one two three", await s.Well("""{"ui_tree": {"max": 400}}"""));
        await s.Well("""{"press_keys": "ctrl+a"}, {"type_text": "gone"}""");
        Assert.Contains("\"Page\" = \"gone\"", await s.Well("""{"ui_tree": {"max": 400}}"""));
        Desk.Shoot("test-window-typed");
    });

    [Fact] public void PastesAndPutsTheClipboardBack() => Run(async (s, w) =>
    {
        await s.Well($$$"""{"click": { {{{await s.Center("edit", "Page")}}} }}""");
        System.Windows.Clipboard.SetText("the user's own");
        Assert.True(await s.Machine.Paste("one\ntwo 你好", s.Gate.Pass));
        Assert.Contains("one two 你好", await s.Well("""{"ui_tree": {"max": 400}}"""));
        Assert.Equal("the user's own", System.Windows.Clipboard.GetText());
        System.Windows.Clipboard.SetImage(System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, new byte[4], 4));
        Assert.False(await s.Machine.Paste("three", s.Gate.Pass));
        Assert.True(System.Windows.Clipboard.ContainsImage());
        System.Windows.Clipboard.Clear();
    });

    [Fact] public void PressesWhatItIsShown() => Run(async (s, w) =>
    {
        await s.Well($$$"""{"ui_press": {{{await s.Number("button", "Next")}}}}""");
        await w.Has("pressed Next");
        await s.Well($$$"""{"ui_press": {{{await s.Number("checkbox", "Loud")}}}}""");
        await w.Has("loud True");
        Assert.Contains("\"Loud\" = \"on\"", await s.Well("""{"ui_tree": {"max": 400}}"""));
        await s.Well($$$"""{"ui_set_value": {"index": {{{await s.Number("edit", "Line")}}}, "text": "set"}}""");
        await w.Has("line set");
        Assert.Contains("disabled", (await s.Do($$$"""{"ui_press": {{{await s.Number("button", "Asleep")}}}}""")).Text);
        int next = await s.Number("button", "Next");
        await s.Well("""{"window_action": {"action": "move_resize", "app": "TestApp", "x": 200, "y": 200, "width": 600, "height": 450}}""");
        Assert.Contains("moved", (await s.Do($$$"""{"ui_press": {{{next}}}}""")).Text);
    });

    [Fact] public void MouseGoesWhereItShould() => Run(async (s, w) =>
    {
        var picture = await s.Machine.Capture(default);
        File.WriteAllBytes(Path.Combine(Desk.Pictures, "what-claude-sees.jpg"), picture.Jpeg);
        var window = s.Machine.Front()!;
        // The pad begins 20,280 into the window's inside.
        var list = await s.Machine.Read(window, 400, TimeSpan.FromSeconds(3), default);
        var row = list!.Items.First(i => i.Info.Name == "Row 1").Info.Frame;
        await s.Well($$$"""{"scroll": { {{{await s.Center("listitem", "Row 3")}}}, "dy": 15}}""");
        Assert.DoesNotContain("\"Row 1\"", await s.Well("""{"ui_tree": {"max": 400}}"""));
        Assert.True(row.Width > 10);
        var line = list.Items.First(i => i.Info.Name == "Line").Info.Frame;
        ScreenPoint a = new(line.X + 40, line.Y + 300), b = new(line.X + 340, line.Y + 340);
        var m = picture.Mapping;
        string At(ScreenPoint p, string x, string y) => $"\"{x}\": {m.ToPicture(p).X}, \"{y}\": {m.ToPicture(p).Y}";
        await s.Well($$$"""{"drag": { {{{At(a, "from_x", "from_y")}}}, {{{At(b, "to_x", "to_y")}}} }}""");
        await Desk.Until(() => w.Notes.Any(n => n.StartsWith("down Left")) && w.Notes.Any(n => n.StartsWith("up ")), "the drag is noted");
        await s.Well($$$"""{"click": { {{{At(a, "x", "y")}}}, "clicks": 2}}, {"click": { {{{At(b, "x", "y")}}}, "button": "right"}}""");
        await Desk.Until(() => w.Notes.Any(n => n.StartsWith("down Left") && n.EndsWith("x2")) && w.Notes.Any(n => n.StartsWith("down Right")), () => "the double-click and the right click are noted. " + string.Join(" | ", w.Notes.TakeLast(12)));
    });

    [Fact] public void SendingNeedsAYesHere() => Run(async (s, w) =>
    {
        Assert.True((await s.Do($$$"""{"ui_press": {{{await s.Number("button", "Send")}}}}""")).IsError);
        Assert.True((await s.Do($$$"""{"click": { {{{await s.Center("button", "Delete file")}}} }}""")).IsError);
        await Task.Delay(300);
        Assert.DoesNotContain(w.Notes, n => n.StartsWith("pressed"));
        var asking = s.Tools.Call("confirm_action", (JsonObject)JsonNode.Parse($$$"""{"description": "Send it", "steps": [{"ui_press": {{{await s.Number("button", "Send")}}}}]}""")!, s.Gate.Pass);
        await Desk.Until(() => s.Session.Confirmation is not null, "it asks");
        await Task.Delay(700);
        s.Session.Decide(s.Session.Confirmation!.Id, true);
        Assert.False((await asking).IsError);
        await w.Has("pressed Send");
        Assert.DoesNotContain("pressed Delete file", w.Notes);
    });

    [Fact] public void PasswordsAreLeftToTheUser() => Run(async (s, w) =>
    {
        var list = await s.Well("""{"ui_tree": {"max": 400}}""");
        Assert.Contains("(password: only the user types here)", list);
        var secret = await s.Machine.Read(s.Machine.Front()!, 400, TimeSpan.FromSeconds(3), default);
        var at = secret!.Items.First(i => i.Info.IsPassword).Info.Frame.Center;
        var (x, y) = ScreenMapping.For(Native.ScreenAt(at).Whole).ToPicture(at);
        var result = await s.Do($$$"""{"click": {"x": {{{x}}}, "y": {{{y}}}}}, {"type_text": "hunter2"}""");
        Assert.Contains("never types passwords", result.Text);
        Assert.DoesNotContain("secret changed", w.Notes);
    });

    [Fact] public void TheUsersHandsStopIt() => Run(async (s, w) =>
    {
        await s.Well($$$"""{"click": { {{{await s.Center("edit", "Line")}}} }}""");
        Assert.False(s.Gate.Pass.IsCancellationRequested);   // its own mouse isn't the user's
        var typing = s.Do($$$"""{"type_text": "{{{new string('a', 3000)}}}"}""");
        await Desk.Until(() => w.Notes.Any(n => n.StartsWith("line aaa")), "it types");
        Desk.Tap(0x27);   // the user presses an arrow key
        await Assert.ThrowsAsync<StoppedException>(() => typing);
        await Task.Delay(300);
        var typed = w.Notes.Last(n => n.StartsWith("line")).Length;
        Assert.True(typed < 2900, $"{typed} letters were typed");
        await Task.Delay(300);
        Assert.Equal(typed, w.Notes.Last(n => n.StartsWith("line")).Length);
    });

    [Fact] public void TypingStopsWhenAnotherWindowPopsUp() => Run(async (s, w) =>
    {
        await s.Well($$$"""{"click": { {{{await s.Center("edit", "Line")}}} }}""");
        var typing = s.Do($$$"""{"type_text": "{{{new string('b', 4000)}}}"}""");
        await Desk.Until(() => w.Notes.Any(n => n.StartsWith("line bbb")), "it types");
        using var other = new TestWindow(title: "Another window");
        await other.Ready();
        // Windows may leave a new window behind; then a user would have clicked it, which this pretends without touching the mouse.
        var popup = s.Machine.Windows().First(x => x.Title == "Another window");
        if (s.Machine.Front()!.Handle != popup.Handle && !typing.IsCompleted) await Jarvis.App.Foreground.Take(popup.Handle, default);
        var result = await typing;
        Assert.True(result.IsError, result.Text[..Math.Min(300, result.Text.Length)]);
        Assert.Contains("came to the front while typing", result.Text);
        await Task.Delay(300);
        // One small batch may already be on its way, and Windows doesn't take it back. Return is never part of one.
        Assert.True(other.Notes.Count(n => n.StartsWith("line b")) <= 4, string.Join(" | ", other.Notes.TakeLast(3)));
    });

    [Fact] public void WindowsAreArranged() => Run(async (s, w) =>
    {
        var work = Native.ScreenAt(s.Machine.Front()!.Frame.Center).Work;
        await s.Well("""{"window_action": {"action": "tile_right"}}""");
        var frame = s.Machine.Front()!.Frame;
        Assert.InRange(frame.X, work.X + work.Width / 2 - 2, work.X + work.Width / 2 + 2);
        Assert.InRange(frame.Right, work.Right - 2, work.Right + 2);
        await s.Well("""{"window_action": {"action": "minimize"}}""");
        Assert.Contains("(minimized)", await s.Well("""{"list_windows": {}}"""));
        await s.Well("""{"window_action": {"action": "maximize", "title": "Test window"}}""");
        Assert.True(s.Machine.Front()!.Frame.Width >= work.Width);
        await s.Well("""{"quit_app": "TestApp"}""");
        await w.Has("closing");
    });

    [Fact] public void AdministratorWindowsAreNotTouched() => Run((s, w) =>
    {
        int own = Native.TrustOf((uint)Environment.ProcessId)!.Value, window = Native.TrustOf((uint)w.Process.Id)!.Value;
        Assert.Equal(own, window);
        Assert.InRange(own, 0x2000, 0x4000);
        Assert.Null(s.Machine.Obstacle(null));
        // These test machines run everything as administrator, so a Jarvis that isn't has to be pretended.
        Assert.Equal(WindowsMachine.Administrator, new WindowsMachine { Trust = own - 1 }.Obstacle(null));
        Assert.Equal(WindowsMachine.Administrator, new WindowsMachine { Trust = own - 1 }.Obstacle(s.Machine.Front()!.Frame.Center));
        return Task.CompletedTask;
    });

    [Fact] public void PasswordAppsAreBlack() => Desk.Run(async () =>
    {
        // The same program under the name of a password app.
        var copy = Path.Combine(AppContext.BaseDirectory, "Bitwarden.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestApp.exe"), copy, true);
        await Desk.CloseMenus();
        using var s = new Setup();
        using var secret = new TestWindow("Bitwarden", "My passwords");
        await secret.Ready();
        var picture = await s.Machine.Capture(default);
        Assert.True(picture.HidPasswords);
        File.WriteAllBytes(Path.Combine(Desk.Pictures, "password-app.jpg"), picture.Jpeg);
        var window = s.Machine.Windows().First(w => w.App == "Bitwarden");
        using var image = new System.Drawing.Bitmap(new MemoryStream(picture.Jpeg));
        var (x, y) = picture.Mapping.ToPicture(window.Frame.Center);
        Assert.True(image.GetPixel(x, y) is { R: < 12, G: < 12, B: < 12 });
        Assert.DoesNotContain("My passwords", await s.Well("""{"list_windows": {}}"""));
        Assert.Contains("password apps", (await s.Do($$$"""{"click": {"x": {{{x}}}, "y": {{{y}}}}}""")).Text);
        Assert.Contains("password apps", (await s.Do("""{"ui_tree": {"title": "My passwords"}}""")).Text);
    });
}

/// Apps that come with Windows.
public sealed class AppsTests : WithMachine
{
    [Fact] public void UsesNotepad() => Desk.Run(async () =>
    {
        using var s = new Setup();
        // An open Start menu keeps the keyboard, and what is typed must not land in it.
        await Desk.CloseMenus();
        System.Windows.Clipboard.Clear();
        Desk.Tap(0x5B);
        await Task.Delay(2000);
        Assert.Contains("Opened", await s.Well("""{"open_app": "Notepad"}"""));
        try
        {
            var first = await s.Well("""{"wait": {"seconds": 2}}, {"type_text": "Shopping list\nMilk and bread\n你好"}""");
            Desk.Shoot("notepad");
            Assert.False(System.Windows.Clipboard.ContainsText(), "The clipboard was empty and is again");
            var written = await s.Machine.ReadText(s.Machine.Front()!, TimeSpan.FromSeconds(3), default);
            Assert.True(written.Contains("Shopping list\nMilk and bread\n你好"), $"It has “{written}”, and Claude was told: {first[..Math.Min(400, first.Length)]}");
            // Long, and with everything a keyboard may or may not have.
            var text = string.Concat(Enumerable.Range(1, 3).Select(i => $"Line {i}: The Quick brown fox, “jumps” over 30% of {{lazy}} dogs @ café; 今天天气很好 🎉 "));
            var typed = await s.Tools.Call("do_steps", new() { ["steps"] = new JsonArray(new JsonObject { ["press_keys"] = "ctrl+a" }, new JsonObject { ["type_text"] = text }) }, s.Gate.Pass);
            Assert.False(typed.IsError || typed.Text.Contains(Typist.Doubt), typed.Text[..Math.Min(500, typed.Text.Length)]);
            Assert.Contains(text.Trim(), await s.Machine.ReadText(s.Machine.Front()!, TimeSpan.FromSeconds(3), default));
            Assert.Equal("Notepad", s.Machine.Front()!.App, ignoreCase: true);
            await s.Well("""{"quit_app": "Notepad"}""");
            await Task.Delay(1000);
            Desk.Shoot("notepad-closing");
        }
        finally { foreach (var p in Process.GetProcessesByName("Notepad")) p.Kill(); }
    });

    [Fact] public void UsesEdge() => Desk.Run(async () =>
    {
        using var s = new Setup();
        using var site = new System.Net.HttpListener();
        int port = 47000 + Environment.ProcessId % 900;
        site.Prefixes.Add($"http://localhost:{port}/");
        site.Start();
        _ = Task.Run(async () =>
        {
            while (site.IsListening)
            {
                var visit = await site.GetContextAsync();
                var name = visit.Request.Url!.AbsolutePath.Trim('/');
                var html = $"<!doctype html><title>Page {name}</title><h1>Welcome to {name}</h1><p>The secret word is walnut.</p><input aria-label='City'><div contenteditable role=textbox aria-label='Message' style='border:1px solid;min-height:40px'></div><button onclick=\"document.title='sent'\">Send</button>";
                visit.Response.ContentType = "text/html; charset=utf-8";
                visit.Response.OutputStream.Write(System.Text.Encoding.UTF8.GetBytes(html));
                visit.Response.Close();
            }
        });
        var profile = Directory.CreateTempSubdirectory("jarvis-edge-").FullName;
        var edge = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }.Select(f => Path.Combine(Environment.GetFolderPath(f), @"Microsoft\Edge\Application\msedge.exe")).First(File.Exists);
        using var browser = Process.Start(new ProcessStartInfo(edge) { ArgumentList = { "--user-data-dir=" + profile, "--no-first-run", "--no-default-browser-check", $"http://localhost:{port}/one" }, UseShellExecute = false })!;
        try
        {
            await Desk.Until(() => s.Machine.Windows().Any(w => w.App == "msedge" && w.Title.Contains("Page one")), "Edge shows the page", 40);
            await s.Well("""{"window_action": {"action": "focus", "app": "msedge"}}, {"wait": {"until": "Welcome to one", "seconds": 15}}""");
            Assert.Contains("walnut", await s.Well("""{"browser_read": {}}"""));
            await s.Well($$$"""{"browser_navigate": "localhost:{{{port}}}/two"}, {"wait": {"until": "Welcome to two", "seconds": 15}}""");
            await s.Well($$$"""{"browser_navigate": {"url": "http://localhost:{{{port}}}/three", "new_tab": true}}, {"wait": {"until": "Welcome to three", "seconds": 15}}""");
            var tabs = await s.Well("""{"browser_tabs": {}}""");
            Desk.Shoot("edge");
            Assert.Contains("Page two", tabs);
            Assert.Contains("Page three", tabs);
            // Nothing on the page has the keyboard yet, so nothing may be typed.
            var refused = await s.Do("""{"type_text": "lost"}""");
            Assert.True(refused.IsError, refused.Text);
            await s.Well($$$"""{"click": { {{{await s.Center("edit", "City")}}} }}, {"type_text": "Zürich"}""");
            await s.Well($$$"""{"click": { {{{await s.Center("edit", "Message")}}} }}, {"type_text": "Hello Sam,\nsee you at 3"}""");
            Assert.Contains("see you at 3", await s.Well("""{"browser_read": {}}"""));
            Assert.Contains("confirm_action", (await s.Do($$$"""{"ui_press": {{{await s.Number("button", "Send")}}}}""")).Text);
            Desk.Shoot("edge-typed");
            await s.Well("""{"browser_switch_tab": 1}, {"wait": {"until": "Welcome to two", "seconds": 10}}, {"browser_back": {}}, {"wait": {"until": "Welcome to one", "seconds": 10}}""");
        }
        finally
        {
            foreach (var p in Process.GetProcessesByName("msedge")) try { p.Kill(); } catch (Exception) { }
            site.Stop();
        }
    }, 150);
}
