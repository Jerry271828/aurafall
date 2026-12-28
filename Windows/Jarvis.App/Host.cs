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
    private readonly Takeover takeover;
    private readonly string? data;
    private Agent? agent;
    private BarWindow? bar;
    private Tray? tray;
    private Hotkey? hotkey;
    private Watch? watch;
    private SettingsWindow? window;
    private bool isOver;

    public Host(Application app, string? data)
    {
        (this.app, this.data) = (app, data);
        settings = new(data);
        takeover = new(gate);
    }

    /// `isQuiet`: started by Windows, so nobody has asked for the bar yet.
    public void Start(bool isQuiet)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        // A mistake in Jarvis must never leave it acting unwatched, nor take it away without a word.
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            agent?.Stop();
            session.Reply = $"Something went wrong inside Jarvis ({e.Exception.GetType().Name}), so I stopped. You can ask again.";
        };
        var work = Path.Combine(data ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jarvis"), "work");
        bar = new(session) { Place = settings.Now.BarPlace };
        watch = new(takeover);
        var machine = new WindowsMachine { StepAside = bar.StepAside, ReleaseKeyboard = bar.GiveBackKeyboard };
        var tools = new Tools(machine, session, settings, takeover) { CanNoticeUser = watch.Works };
        agent = new(session, settings, server, gate, work) { Prompt = () => Core.Prompt.Text, Look = tools.Look };
        server.List = ToolCatalog.List;
        // The tools belong to the thread of the bar, and each call to the request that is under way when it comes in.
        server.Call = (name, arguments, key) => app.Dispatcher.InvokeAsync(() => server.IsCurrent(key) ? tools.Call(name, arguments, agent.Pass) : throw new StoppedException()).Task.Unwrap();
        server.Start();
        agent.Finished += () => takeover.IsWorking = false;
        takeover.Taken += isStop => app.Dispatcher.BeginInvoke(() =>
        {
            if (!agent.IsBusy) return;
            agent.Stop();
            session.Reply = isStop ? "Stopped." : "You took over, so I stopped.";
            bar.Open(toType: false);
        });
        bar.Asked += Ask;
        bar.Stopped += agent.Stop;
        bar.WantsSettings += OpenSettings;
        tray = new(OpenBar, OpenSettings, agent.Stop, app.Shutdown);
        hotkey = new();
        hotkey.Pressed += () => { bar.Toggle(); agent.WarmUp(); };
        if (hotkey.Set(settings.Now.Shortcut) is { } problem) tray.Tell("The shortcut doesn't work", problem);
        settings.Changed += (before, now) =>
        {
            bar.Place = now.BarPlace;
            if (before.StartsWithWindows != now.StartsWithWindows && data is null) Startup.Set(now.StartsWithWindows);
        };
        if (isQuiet) return;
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

    private void OpenSettings()
    {
        if (window is null)
        {
            window = new(settings, TryShortcut, mayStartWithWindows: data is null);
            window.Closed += (_, _) => window = null;
            window.Show();
        }
        window.Activate();
    }

    /// Takes a new shortcut, or keeps the old one and says why.
    private string? TryShortcut(string text)
    {
        if (hotkey!.Set(text) is not { } problem) return null;
        hotkey.Set(settings.Now.Shortcut);
        return problem;
    }

    private void Ask(string text)
    {
        if (Words.IsStop(text)) { agent!.Stop(); return; }   // also when something waits for an answer
        if (session.TakeAnswer(text)) return;
        takeover.Forget();
        if (agent!.IsBusy) agent.Stop();
        takeover.IsWorking = true;
        _ = agent.Send(text);
    }

    public void Dispose()
    {
        if (isOver) return;
        isOver = true;
        agent?.Dispose();
        watch?.Dispose();
        server.Dispose();
        hotkey?.Dispose();
        tray?.Dispose();
    }
}
