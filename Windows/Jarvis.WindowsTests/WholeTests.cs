using System.Windows.Automation;
using Jarvis.App;

namespace Jarvis.WindowsTests;

/// The real Jarvis.exe with a pretend Claude that uses the tools, on a real desktop.
public abstract class WithJarvis
{
    protected const string Focus = """{"window_action": {"action": "focus", "app": "TestApp"}}""";
    protected static string Steps(params string[] steps) => $$"""call do_steps {"steps": [{{string.Join(", ", steps)}}]}""";

    private protected static void Run(Func<RunningJarvis, AutomationElement, TestWindow, Task> test) => Desk.Run(async () =>
    {
        await Desk.CloseMenus();
        using var window = new TestWindow();
        await window.Ready();
        using var jarvis = new RunningJarvis();
        var bar = await jarvis.Bar();
        await test(jarvis, bar, window);
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);
    protected static void MoveLikeAUser(int x, int y)
    {
        // Without Jarvis's mark, in small steps.
        for (int i = 1; i <= 8; i++)
        {
            var from = Native.Pointer;
            int toX = from.X + (x - from.X) * i / 8, toY = from.Y + (y - from.Y) * i / 8;
            mouse_event(0x8001, toX * 65536 / Native.GetSystemMetrics(0) + 1, toY * 65536 / Native.GetSystemMetrics(1) + 1, 0, 0);
            Thread.Sleep(15);
        }
    }
    protected static void Click() { mouse_event(2, 0, 0, 0, 0); Thread.Sleep(40); mouse_event(4, 0, 0, 0, 0); }
}

public sealed class WholeTests : WithJarvis
{
    [Fact] public void ARequestReachesTheApp() => Run(async (jarvis, bar, window) =>
    {
        await jarvis.Ask(Steps(Focus, """{"press_keys": "ctrl+k"}"""));
        await window.Has("keys K, Control");
        await Desk.Until(() => jarvis.Reply(bar).Contains("2. press_keys: Done."), () => "the result is shown. " + jarvis.Reply(bar));
    });

    [Theory] [InlineData("Yes, do it", true)] [InlineData("No", false)]
    public void AsksBeforeItSends(string button, bool isDone) => Run(async (jarvis, bar, window) =>
    {
        await jarvis.Ask("""call confirm_action {"description": "Press Ctrl+L in the test window", "steps": [""" + Focus + """, {"press_keys": "ctrl+l"}]}""");
        var choice = await jarvis.Part(button);
        await Task.Delay(900);
        Assert.DoesNotContain("keys L, Control", window.Notes);
        // With the mouse, as a user would.
        var at = choice.Current.BoundingRectangle;
        MoveLikeAUser((int)(at.X + at.Width / 2), (int)(at.Y + at.Height / 2));
        Click();
        if (isDone) await window.Has("keys L, Control");
        else
        {
            await Desk.Until(() => jarvis.Reply(bar).Contains("didn't say yes"), "it takes the no");
            Assert.DoesNotContain("keys L, Control", window.Notes);
        }
    });

    /// The steps begin while they are still being written, and the reply that came along ends the request.
    [Fact] public void TheReplyComesAlongWithTheSteps() => Run(async (jarvis, bar, window) =>
    {
        await jarvis.Ask($$"""stream 1500 {"steps": [{{Focus}}, {"press_keys": "ctrl+k"}], "say": "I pressed it, and this reply is a little longer so that writing it takes its time."}""" + "\nsay This must never be shown.");
        await window.Has("keys K, Control");
        await Desk.Until(() => jarvis.Reply(bar).StartsWith("I pressed it"), () => "the reply is shown. " + jarvis.Reply(bar));
        await Task.Delay(1500);
        Assert.StartsWith("I pressed it", jarvis.Reply(bar));
        Assert.Single(window.Notes, n => n.StartsWith("keys K"));
    });

    /// What needs no Claude: these would otherwise be repeated by the pretend one or do nothing.
    [Fact] public void KnowsShortcutsAndStayingAwake() => Run(async (jarvis, bar, _) =>
    {
        await jarvis.Ask("27");
        await Desk.Until(() => jarvis.Reply(bar) == "There is no shortcut 27.", () => "the number is understood. " + jarvis.Reply(bar));
        await jarvis.Ask("Keep my PC awake for 30 minutes");
        await Desk.Until(() => jarvis.Reply(bar) == "I'll keep your PC awake for 30 minutes.", () => "it stays awake. " + jarvis.Reply(bar));
        await jarvis.Ask("let my PC sleep again");
        await Desk.Until(() => jarvis.Reply(bar) == "Okay, your PC may sleep as usual again.", () => "it may sleep again. " + jarvis.Reply(bar));
    });

    [Fact] public void ItsOwnBarIsntInThePictures() => Run(async (jarvis, bar, window) =>
    {
        await jarvis.Ask("wait 2500\nsay done");
        await Task.Delay(800);
        var r = bar.Current.BoundingRectangle;
        Assert.True(r.Width > 100);
        Desk.Shoot("bar-is-hidden");
        using var picture = new System.Drawing.Bitmap(Path.Combine(Desk.Pictures, "bar-is-hidden.png"));
        // The bar is nearly black with a coral logo; neither may be there.
        int coral = 0;
        for (int x = (int)r.X; x < Math.Min(r.Right, picture.Width); x += 2) for (int y = (int)r.Y; y < Math.Min(r.Bottom, picture.Height); y += 2) { var c = picture.GetPixel(x, y); if (c.R > 220 && c.G is > 90 and < 170 && c.B < 130) coral++; }
        Assert.True(coral < 5, $"{coral} coral pixels");
    });
}

/// The user comes first.
public sealed class StopTests : WithJarvis
{
    [Fact] public void MovingTheMouseStopsIt() => Run(async (jarvis, bar, window) =>
    {
        await jarvis.Ask(Steps(Focus, """{"press_keys": "ctrl+k"}""", """{"wait": {"seconds": 4}}""", """{"press_keys": "ctrl+l"}"""));
        await window.Has("keys K, Control");
        MoveLikeAUser(500, 600);
        MoveLikeAUser(560, 640);
        await Desk.Until(() => jarvis.Reply(bar) == "You took over, so I stopped.", "it says that it stopped");
        await Task.Delay(4500);
        Assert.DoesNotContain("keys L, Control", window.Notes);
    });

    [Fact] public void EscTwiceStopsItWhileItThinks() => Run(async (jarvis, bar, window) =>
    {
        await jarvis.Ask("wait 3000\n" + Steps(Focus, """{"press_keys": "ctrl+l"}"""));
        await Task.Delay(500);
        Desk.Tap(0x1B);
        Desk.Tap(0x1B);
        await Desk.Until(() => jarvis.Reply(bar) == "Stopped.", "it says that it stopped");
        await Task.Delay(4000);
        Assert.DoesNotContain("keys L, Control", window.Notes);
    });

    [Fact] public void TypingStopWhileItAsksStopsEverything() => Run(async (jarvis, bar, window) =>
    {
        await jarvis.Ask("""call confirm_action {"description": "Press Ctrl+L", "steps": [{"press_keys": "ctrl+l"}]}""" + "\nwait 1500\n" + Steps(Focus, """{"press_keys": "ctrl+k"}"""));
        await jarvis.Part("Yes, do it");
        await jarvis.Ask("stop");
        await Task.Delay(3500);
        Assert.DoesNotContain(window.Notes, n => n.StartsWith("keys L") || n.StartsWith("keys K"));
    });
}
