using Jarvis.Core;
using static Jarvis.Core.TypedText.States;

namespace Jarvis.Tests;

public abstract class WithTypist
{
    protected readonly PretendMachine pc = new();
    protected readonly Typist typist;
    protected WithTypist() => typist = new(pc);
    protected Task<Typist.Outcome> Type(string text) => typist.Type(text, false, default);
}

public sealed class TypingTests : WithTypist
{
    [Fact] public async Task WhatArrivedIsntTypedAgain()
    {
        Assert.Equal(Typist.Outcome.Arrived, await Type("Hello, Sam!"));
        Assert.Single(pc.Done);
    }

    [Fact] public async Task AMissingEndIsAdded()
    {
        pc.Box = pc.Box with { Value = "Dear all, " };
        bool isFirst = true;
        pc.Taking = t => { var got = isFirst ? t[..5] : t; isFirst = false; return got; };
        Assert.Equal(Typist.Outcome.Arrived, await Type("Hello, Sam!"));
        Assert.Equal(["type Hello, Sam!", "type , Sam!"], pc.Done);
        Assert.Equal("Dear all, Hello, Sam!", pc.Box.Value);
    }

    [Fact] public async Task GapsMeanAFreshStartButOnlyInAnEmptyBox()
    {
        pc.Taking = _ => "Helo Sam";
        Assert.Equal(Typist.Outcome.Arrived, await Type("Hello Sam"));
        Assert.Equal(["type Hello Sam", "press Ctrl+A", "paste Hello Sam"], pc.Done);
        Assert.Equal("Hello Sam", pc.Box.Value);
        pc.Box = pc.Box with { Value = "Dear all, " };
        Assert.Equal(Typist.Outcome.Doubtful, await Type("Hello Sam"));
        Assert.Equal("Dear all, Helo Sam", pc.Box.Value);
    }

    [Theory] [InlineData("+49 30 1234567 is garbled into this", "Call us")] [InlineData("Hi", "Welcome! You wrote: Hi")]
    public async Task WhatTheAppWroteItselfIsLeftAlone(string typed, string there)
    {
        pc.Taking = _ => there;
        await Type(typed);
        Assert.Single(pc.Done);
    }

    [Theory] [InlineData("Shopping list\nMilk")] [InlineData("Shopping list")]
    public async Task GarbledTextIsReplacedOrToldNeverCalledDone(string text)
    {
        // What the Notepad of Windows 11 made of text when the PC was busy.
        pc.Taking = t => t[..8] + new string(t[^1], t.Length - 8);
        Assert.Equal(Typist.Outcome.Arrived, await Type(text));
        Assert.Equal(text, pc.Box.Value);
        pc.Box = pc.Box with { Value = "" };
        pc.CanPaste = false;   // the user has a picture in the clipboard
        Assert.Equal(Typist.Outcome.Doubtful, await Type(text));
    }

    [Theory]
    [InlineData("Old words here", "Shopping li", true)]           // all of it was selected
    [InlineData("Shop for shoes", "Shop for Shopping li", false)]  // only the end was
    [InlineData("I like tea", "Shopping li tea", false)]           // only the beginning was
    [InlineData("Old words here", "Old words here Shopping li", false)]
    public async Task OnlyWhatWasTypedOverCompletelyIsReplaced(string old, string after, bool isReplaced)
    {
        pc.Box = pc.Box with { Value = old };
        bool isFirst = true;
        pc.Typed = _ => { var now = isFirst ? after : null; isFirst = false; return now; };
        await Type("Shopping list");
        Assert.Equal(isReplaced, pc.Done.Contains("paste Shopping list"));
        if (isReplaced) Assert.Equal("Shopping list", pc.Box.Value);
    }

    [Fact] public async Task AMessageThatWasSentIsntWrittenAgain()
    {
        pc.Taking = _ => "";
        Assert.Equal(Typist.Outcome.Doubtful, await Type("Hello\nSam"));
        Assert.Single(pc.Done);
    }

    [Fact] public async Task SeveralLinesThatArrivedAreDone()
    {
        pc.Taking = t => t.Replace("\n", "\r\n");
        Assert.Equal(Typist.Outcome.Arrived, await Type("Shopping list\nMilk\n你好"));
    }
}

public sealed class TypingIntoNothingTests : WithTypist
{
    [Fact] public async Task NothingIsEverTypedTwiceBlindly()
    {
        pc.Taking = _ => "";
        Assert.Equal(Typist.Outcome.Doubtful, await Type("Hello"));
        pc.Box = new(FocusedBox.Kinds.Text, "", "msedge");
        await Assert.ThrowsAsync<ToolException>(() => Type("Hello"));
        Assert.Equal(["type Hello", "type Hello"], pc.Done);   // once each
    }

    [Fact] public async Task WaitsForThePagesBox()
    {
        pc.Box = new(FocusedBox.Kinds.Page, null, "msedge");
        var typing = Type("Hello");
        await Task.Delay(400);
        Assert.Empty(pc.Done);
        pc.Box = new(FocusedBox.Kinds.Text, "", "msedge");
        Assert.Equal(Typist.Outcome.Arrived, await typing);
    }

    [Fact] public async Task WithoutABoxNothingIsTypedAtFirst()
    {
        pc.Box = new(FocusedBox.Kinds.Page, null, "msedge");
        await Assert.ThrowsAsync<ToolException>(() => Type("Hello"));
        Assert.Empty(pc.Done);
        Assert.Equal(Typist.Outcome.Unchecked, await Type("Hello"));   // a page that never tells
    }

    [Theory]
    [InlineData("Hello there", "", "Hello there", Arrived, "")]
    [InlineData("\"Hi\" -- ok", "", "“Hi” — ok", Arrived, "")]
    [InlineData("hello", "", "Hello", Arrived, "")]
    [InlineData("你好，世界", "", "你好", Missing, "，世界")]
    [InlineData("Hello there", "", "Hello th", Missing, "ere")]
    [InlineData("Hello there", "See: ", "See: Hello ", Missing, "there")]
    [InlineData("👋🏽 hi", "", "👋🏽 h", Missing, "i")]
    [InlineData("🎉🎉", "", "🎉", Missing, "🎉")]
    [InlineData("Hello there", "", "Hlothere", Gaps, "")]
    [InlineData("Hello", "abc", "abc", Nothing, "")]
    [InlineData("Hello", "Hello", "Hello", Other, "")]
    [InlineData("Hello", "abc", "", Other, "")]
    [InlineData("a", "a", "aa", Arrived, "")]
    public void ComparesWhatIsThere(string typed, string before, string after, TypedText.States state, string rest) => Assert.Equal(new(state, rest), TypedText.Compare(typed, before, after));
}

public sealed class SmallPartsTests
{
    [Theory]
    [InlineData("ctrl+shift+t", Modifiers.Ctrl | Modifiers.Shift, 0x54)]
    [InlineData("Win", Modifiers.None, 0x5B)]
    [InlineData("alt+F4", Modifiers.Alt, 0x73)]
    [InlineData("enter", Modifiers.None, 0x0D)]
    public void ReadsKeys(string text, Modifiers modifiers, int code)
    {
        var combo = KeyCombo.Parse(text);
        Assert.Equal((modifiers, (ushort?)code), (combo.Modifiers, combo.Code));
    }
    [Fact] public void KeysThatDependOnTheKeyboard()
    {
        Assert.Equal('+', KeyCombo.Parse("ctrl++").Character);
        Assert.Equal('+', KeyCombo.Parse("ctrl+plus").Character);
        Assert.Equal('/', KeyCombo.Parse("ctrl+/").Character);
    }
    [Theory]
    [InlineData("ctrl+space", true), InlineData("alt+j", true), InlineData("f8", true), InlineData("shift+a", false), InlineData("a", false), InlineData("ctrl+c", false), InlineData("alt+f4", false), InlineData("hyper+x", false)]
    public void KnowsGoodShortcuts(string text, bool isGood) => Assert.Equal(isGood, KeyCombo.ProblemAsShortcut(text) is null);

    [Fact] public void PicturesAndScreensFitTogether()
    {
        // A second screen, left of the main one and higher up.
        var m = ScreenMapping.For(new(-2560, -200, 2560, 1440));
        Assert.Equal((1024, 576), (m.Width, m.Height));
        foreach (var (x, y) in new[] { (0, 0), (1023, 575), (512, 288), (3, 570) })
        {
            var p = m.ToScreen(x, y);
            Assert.True(m.Screen.Contains(p));
            Assert.Equal((x, y), m.ToPicture(p));
        }
        Assert.True(m.Screen.Contains(m.ToScreen(1024, 576)));
        Assert.Throws<ToolException>(() => m.ToScreen(1200, 5));
        Assert.Throws<ToolException>(() => m.ToScreen(double.NaN, 5));
        Assert.Equal(1080 * 1024 / 1920, ScreenMapping.For(new(0, 0, 1080, 1920)).Width);   // a screen on its side
    }

    /// Screens are counted in their real pixels whatever their scaling, so 100 % and 200 % differ only in size. Each pixel of the picture lands on the screen it shows, and back.
    [Theory]
    [InlineData(0, 0, 1920, 1080)]          // 100 %
    [InlineData(0, 0, 1366, 768)]
    [InlineData(0, 0, 2560, 1600)]          // a laptop at 150 %
    [InlineData(0, 0, 3840, 2160)]          // 200 %
    [InlineData(3840, 0, 2880, 1800)]       // a second screen on the right
    [InlineData(-3840, -1080, 3840, 2160)]  // one above and left of the main screen
    public void EveryPixelOfThePictureLandsOnItsScreen(int x, int y, int width, int height)
    {
        var m = ScreenMapping.For(new(x, y, width, height));
        Assert.True(m.Width <= ScreenMapping.MaxWidth && m.Height <= ScreenMapping.MaxHeight);
        for (int px = 0; px < m.Width; px += 7)
            for (int py = 0; py < m.Height; py += 11)
            {
                var p = m.ToScreen(px, py);
                Assert.True(m.Screen.Contains(p), $"{px},{py} -> {p}");
                Assert.Equal((px, py), m.ToPicture(p));
            }
    }

    [Fact] public void MenusAndDialogsComeFirst()
    {
        var w = new AppWindow(1, 1, "x", "x", new(0, 0, 100, 100));
        ListedElement E(string role, string name, int y, string? layer = null, bool isEnabled = true) => new(new(role, name, "", new(0, y, 10, 10), isEnabled) { Layer = layer }, name, w);
        var (items, isCut) = ElementOrder.Sort([E("text", "t", 0), E("button", "off", 0, isEnabled: false), E("button", "b2", 50), E("button", "b1", 10), E("menuitem", "m", 90, "menu")], 4);
        Assert.Equal(["m", "b1", "b2", "off"], items.Select(i => i.Info.Name));
        Assert.True(isCut);
    }
}
