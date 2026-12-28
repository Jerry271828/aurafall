using System.Windows.Automation;
using Jarvis.App;
using Jarvis.Core;

namespace Jarvis.WindowsTests;

public sealed class BarTests
{
    [Fact] public void AsksAndAnswers() => Desk.Run(async () =>
    {
        using var jarvis = new RunningJarvis();
        var bar = await jarvis.Bar();
        // Windows doesn't let an app that has just started take the keyboard, but the shortcut may.
        Desk.Tap(0x11, 0x12, 0x4A);
        await jarvis.Ask("say Hello from the other side");
        await Desk.Until(() => jarvis.Reply(bar) == "Hello from the other side", "the answer is shown");
        // The shortcut works from another app and gives the bar the keyboard again.
        Desk.Tap(0x11, 0x12, 0x4A);
        await jarvis.Ask("say And again");
        await Desk.Until(() => jarvis.Reply(bar) == "And again", "the second answer is shown");
    });

    [Fact] public void SaysWhatIsMissing() => Desk.Run(async () =>
    {
        using var jarvis = new RunningJarvis(claude: @"C:\nowhere\claude.exe");
        var bar = await jarvis.Bar();
        await Desk.Until(() => jarvis.Reply(bar) == ClaudeCode.Missing, "it says that Claude Code is missing");
    });

    [Fact] public void OnlyOneRuns() => Desk.Run(async () =>
    {
        using var jarvis = new RunningJarvis();
        await jarvis.Bar();
        using var second = jarvis.Start();
        Assert.True(second.WaitForExit(15000));
        Assert.False(jarvis.Process.HasExited);
    });

    [Fact] public void Looks() => Desk.Run(async () =>
    {
        var session = new Session();
        var bar = new BarWindow(session);
        bar.Open(toType: false);
        await Task.Delay(300);
        Desk.Draw(bar, "bar-ready");
        session.Reply = "I opened your notes and added the shopping list: milk, bread and two kinds of cheese. 购物清单已经写好了。";
        session.Phase = Phase.Acting("Opening Notepad");
        await Task.Delay(200);
        Desk.Draw(bar, "bar-working");
        var asking = session.Confirm("Send the email “Lunch on Friday” to Sam", default);
        await Task.Delay(200);
        Desk.Draw(bar, "bar-question");
        session.Settle();
        Assert.False(await asking);
        session.Reply = ClaudeCode.SignedOut;
        session.Phase = new(PhaseKind.Error, ClaudeCode.SignedOut);
        await Task.Delay(200);
        Desk.Draw(bar, "bar-problem");
        bar.Close();
    });
}
