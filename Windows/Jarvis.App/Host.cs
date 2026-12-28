using System.Windows;
using System.Windows.Threading;
using Jarvis.Core;

namespace Jarvis.App;

/// Puts the parts together.
internal sealed class Host : IDisposable
{
    private readonly Application app;
    private readonly SettingsStore settings;
    private readonly Session session = new();
    private readonly Gate gate = new();
    private readonly McpServer server = new();
    private readonly string? data;
    private Agent? agent;
    private BarWindow? bar;
    private Tray? tray;
    private Hotkey? hotkey;
    private bool isOver;

    public Host(Application app, string? data)
    {
        (this.app, this.data) = (app, data);
        settings = new(data);
    }

    public void Start()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var work = Path.Combine(data ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jarvis"), "work");
        server.Start();
        agent = new(session, settings, server, gate, work) { Prompt = () => Core.Prompt.Text };
        bar = new(session) { Place = settings.Now.BarPlace };
        bar.Asked += Ask;
        bar.Stopped += agent.Stop;
        tray = new(OpenBar, () => { }, agent.Stop, app.Shutdown);
        hotkey = new();
        hotkey.Pressed += () => { bar.Toggle(); agent.WarmUp(); };
        if (hotkey.Set(settings.Now.Shortcut) is { } problem) tray.Tell("The shortcut doesn't work", problem);
        settings.Changed += (before, now) =>
        {
            bar.Place = now.BarPlace;
            if (before.Shortcut != now.Shortcut && hotkey.Set(now.Shortcut) is { } p) tray.Tell("The shortcut doesn't work", p);
        };
        OpenBar();
        _ = Greet();
    }

    /// Says at once if something is missing, instead of with the first request.
    private async Task Greet()
    {
        var state = await Task.Run(() => ClaudeCode.Check(ClaudeCode.Find(settings.Now.ClaudePath)));
        if (session.IsWorking || session.Reply.Length > 0) return;
        session.Reply = state switch
        {
            ClaudeCode.State.Missing => ClaudeCode.Missing,
            ClaudeCode.State.SignedOut => ClaudeCode.SignedOut,
            _ when !settings.Now.HasSeenWelcome => $"Hi! Press {KeyCombo.Parse(settings.Now.Shortcut)} any time and ask me something.",
            _ => "",
        };
        if (state is ClaudeCode.State.Ready) settings.Change(s => s with { HasSeenWelcome = true });
    }

    public void OpenBar()
    {
        bar?.Open(toType: true);
        agent?.WarmUp();
    }

    private void Ask(string text)
    {
        if (session.TakeAnswer(text)) return;
        if (Words.IsStop(text)) { agent!.Stop(); return; }
        _ = agent!.Send(text);
    }

    public void Dispose()
    {
        if (isOver) return;
        isOver = true;
        agent?.Dispose();
        server.Dispose();
        hotkey?.Dispose();
        tray?.Dispose();
    }
}
