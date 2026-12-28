using Jarvis.Core;

namespace Jarvis.Tests;

/// A PC with a few windows, which writes down what is done to it.
public sealed class PretendMachine : IMachine
{
    public static readonly ScreenRect Screen = new(0, 0, 2048, 1536);
    public List<string> Done = [];
    public List<AppWindow> Open = [new(1, 1, "notepad", "Notes", new(100, 100, 800, 600))];
    public List<ElementInfo> Elements = [];
    public FocusedBox Box = new(FocusedBox.Kinds.Text, "", "notepad");
    public string Text = "";
    public string? Under, Blocked;
    public byte Shade;
    /// A real picture, for the real Claude.
    public byte[]? Jpeg;
    /// What the text box makes of what is typed.
    public Func<string, string> Taking = t => t;
    /// All that is in the box afterwards, if it isn't simply added.
    public Func<string, string?>? Typed;
    public Func<Task>? BeforeAct;

    private async Task Do(string what, CancellationToken pass)
    {
        Gate.Check(pass);
        if (BeforeAct is { } before) await before();
        Gate.Check(pass);
        Done.Add(what);
        Shade++;
    }

    public Task<Picture> Capture(CancellationToken pass) { Gate.Check(pass); return Task.FromResult(new Picture(Jpeg is null ? [Shade] : [.. Jpeg, Shade], ScreenMapping.For(Screen), Open.Any(w => PasswordApps.Has(w.App)))); }
    public IReadOnlyList<AppWindow> Windows() => Open;
    public AppWindow? Front() => Open.FirstOrDefault(w => !w.IsMinimized);
    public Task<ElementList?> Read(AppWindow window, int most, TimeSpan limit, CancellationToken pass)
    {
        if (PasswordApps.Has(window.App)) throw new InvalidOperationException("A password app was read.");
        var (items, isCut) = ElementOrder.Sort([.. Elements.Select(e => new ListedElement(e, e.Name, window))], most);
        return Task.FromResult<ElementList?>(new(window, items, isCut));
    }
    public Task<string> ReadText(AppWindow window, TimeSpan limit, CancellationToken pass) => Task.FromResult(Text);
    public Task<string?> NameAt(ScreenPoint at, CancellationToken pass) => Task.FromResult(Under);
    public Task<FocusedBox> Focused(CancellationToken pass) => Task.FromResult(Box);
    public string? Obstacle(ScreenPoint? at) => Blocked;
    public Task Move(ScreenPoint to, CancellationToken pass) => Do($"move {to.X},{to.Y}", pass);
    public Task Click(ScreenPoint at, bool isRight, int count, CancellationToken pass) => Do($"click {at.X},{at.Y}{(isRight ? " right" : "")}{(count > 1 ? " x" + count : "")}", pass);
    public Task Drag(ScreenPoint from, ScreenPoint to, CancellationToken pass) => Do($"drag {from.X},{from.Y} {to.X},{to.Y}", pass);
    public Task Scroll(ScreenPoint at, int right, int down, CancellationToken pass) => Do($"scroll {right},{down}", pass);
    public async Task Type(string text, bool softBreaks, CancellationToken pass)
    {
        await Do($"type {text.Replace("\n", softBreaks ? "⇧⏎" : "⏎")}", pass);
        if (Box.Kind == FocusedBox.Kinds.Text) Box = Box with { Value = Typed?.Invoke(text) ?? Box.Value + Taking(text) };
    }
    public bool CanPaste = true;
    public async Task<bool> Paste(string text, CancellationToken pass)
    {
        if (!CanPaste) return false;
        await Do("paste " + text.Replace("\n", "⏎"), pass);
        Box = Box with { Value = Box.Value + text };
        return true;
    }
    public async Task Press(KeyCombo keys, CancellationToken pass)
    {
        await Do("press " + keys, pass);
        if (keys.ToString() == "Ctrl+A" && Box.Kind == FocusedBox.Kinds.Text) Box = Box with { Value = "" };
    }
    public async Task<bool> Press(ListedElement element, CancellationToken pass) { await Do("press element " + element.Info.Name, pass); return true; }
    public Task SetValue(ListedElement element, string text, CancellationToken pass) => Do($"set {element.Info.Name} {text}", pass);
    public Task<ElementInfo?> Now(ListedElement element, CancellationToken pass) => Task.FromResult(Elements.FirstOrDefault(e => e.Name == (string)element.Handle));
    /// The app that is in front after opening something, if it isn't the one that was.
    public string? Opens;
    async Task<(string Text, string App)> IMachine.Open(string name, CancellationToken pass) { await Do("open " + name, pass); return ($"Opened {name}.", Opens ?? Front()?.App ?? ""); }
    public Task OpenPage(Uri page, CancellationToken pass) => Do("page " + page, pass);
    public Task Bring(AppWindow window, CancellationToken pass) => Do("bring " + window.App, pass);
    public Task Arrange(AppWindow window, string action, ScreenRect? frame, CancellationToken pass) => Do($"{action} {window.App}{(frame is { } f ? $" {f.X},{f.Y} {f.Width}x{f.Height}" : "")}", pass);
    public async Task Close(AppWindow window, CancellationToken pass) { await Do("close " + window.App, pass); Open.Remove(window); }
    public async Task Kill(AppWindow window, CancellationToken pass) { await Do("kill " + window.App, pass); Open.Remove(window); }
}
