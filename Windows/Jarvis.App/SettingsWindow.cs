using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Jarvis.Core;
using Microsoft.Win32;
using TextBox = System.Windows.Controls.TextBox;

namespace Jarvis.App;

/// What the settings can do beyond changing the file.
internal sealed class SettingsHooks
{
    public required ModelStore Models { get; init; }
    /// Before a model is deleted, and once one has come or gone.
    public Action LetModelsGo { get; init; } = () => { };
    public Action ModelsChanged { get; init; } = () => { };
    /// Returns why a shortcut can't be used, or null.
    public Func<string, string?> TryShortcut { get; init; } = _ => null;
    public Func<string?> NewPhoneCode { get; init; } = () => null;
    /// Shows the last answer on this phone. False: there is none, or phones can't connect.
    public Func<string, bool> GiveLastAnswer { get; init; } = _ => false;
    public bool MayStartWithWindows { get; init; } = true;
    public Routines? Routines { get; init; }
    public IKeyStore Keys { get; init; } = new KeysInMemory();
    public ReactionLog? Reactions { get; init; }
    public Scheduler? Tasks { get; init; }
    public ShortcutBook? Shortcuts { get; init; }
    public StayAwake? Awake { get; init; }
    public LiveGuide? Live { get; init; }
    /// One question to a fresh Claude without tools.
    public Func<string, Task<string>> AskClaude { get; init; } = _ => throw new ToolException("Not here.");
    /// A key was saved or removed, so a Claude that is running has the wrong one.
    public Action KeyChanged { get; init; } = () => { };
}

/// Every change counts at once.
internal sealed partial class SettingsWindow : Window
{
    private readonly SettingsStore store;
    private readonly Func<string, string?> tryShortcut;
    private readonly TextBlock claude = Note(""), problem = Note("");
    private readonly Button install = new() { Content = "How to install it", Margin = new(0, 8, 8, 0) }, again = new() { Content = "Check again", Margin = new(0, 8, 8, 0) };

    public SettingsWindow(SettingsStore store, SettingsHooks hooks)
    {
        (this.store, tryShortcut) = (store, hooks.TryShortcut);
        (Title, Width, Height, MinWidth, MinHeight) = ("Jarvis settings", 560, 720, 420, 360);
        (WindowStartupLocation, Icon, ThemeMode) = (WindowStartupLocation.CenterScreen, Look.Icon, ThemeMode.System);
        var now = store.Now;
        var all = new StackPanel { Margin = new(28, 20, 28, 28) };
        void Add(params UIElement[] parts) { foreach (var part in parts) all.Children.Add(part); }

        Add(Head("Claude Code"), claude);
        var buttons = new WrapPanel();
        var choose = new Button { Content = "Choose the program…", Margin = new(0, 8, 8, 0) };
        foreach (var b in new[] { again, install, choose }) buttons.Children.Add(b);
        Add(buttons);
        again.Click += (_, _) => _ = Check();
        install.Click += (_, _) => { using var _ = Process.Start(new ProcessStartInfo(ClaudeCode.InstallPage) { UseShellExecute = true }); };
        choose.Click += (_, _) => Choose();

        Add(Ai(hooks.Keys, hooks.KeyChanged));

        Add(Head("Shortcut"), Note("Opens the bar from any app. Click into the field and press the keys you want."), Shortcut(now.Shortcut), problem);

        Add(Head("How it works"));
        Add(Choice("Thinking", [("Quick: best for most things", Thinking.Quick), ("Smartest: slower and uses more of your Claude plan", Thinking.Smartest)], now.Thinking, v => Change(s => s with { Thinking = v })));
        Add(Choice("Place of the bar", [("Left", BarPlace.Left), ("Middle", BarPlace.Center), ("Right", BarPlace.Right)], now.BarPlace, v => Change(s => s with { BarPlace = v })));
        var start = new CheckBox { Content = "Start Jarvis with Windows", IsChecked = now.StartsWithWindows, Margin = new(0, 14, 0, 0), IsEnabled = hooks.MayStartWithWindows };
        start.Click += (_, _) => Change(s => s with { StartsWithWindows = start.IsChecked == true });
        Add(start);

        Add(Talking(hooks));

        Add(Head("Reading aloud"), Note("Jarvis reads the beginning of each answer aloud. It stays on this PC. Press Esc, Stop, or start talking, and it is quiet at once."));
        var speaks = new CheckBox { Content = "Read answers aloud", IsChecked = now.SpeaksReplies, Margin = new(0, 4, 0, 0) };
        speaks.Click += (_, _) => Change(s => s with { SpeaksReplies = speaks.IsChecked == true });
        Add(speaks);
        Add(Voice(hooks));
        Add(Choice("Speed", new[] { 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2 }.Append(now.SpeechSpeed).Distinct().Order().Select(x => (SettingsFile.SpeedLabel(x), x)).ToArray(), now.SpeechSpeed, v => Change(s => s with { SpeechSpeed = v })));

        Add(Phones(hooks.NewPhoneCode, hooks.GiveLastAnswer));

        if (hooks is { Tasks: { } tasks, Shortcuts: { } book })
        {
            Add(Head("Tasks"), Note("Have something done later: “when the download is there, open it”, “at eleven tonight, run the tests”. Say or type it, or fill it in here. Tasks you use often can have a number."));
            var open = new Button { Content = "Open Tasks", HorizontalAlignment = HorizontalAlignment.Left };
            open.Click += (_, _) => new TasksWindow(tasks, book) { Owner = this }.ShowDialog();
            Add(open);
        }
        if (hooks.Awake is { } awake) Add(Awake(awake));

        Add(Head("Teach"), Note("Show Jarvis how you like to be told things: pick answers in short situations, or let it learn from what you say about its replies."));
        var teach = new Button { Content = "Open Teach", HorizontalAlignment = HorizontalAlignment.Left };
        teach.Click += (_, _) => { new TeachWindow(store, hooks.Reactions, hooks.AskClaude) { Owner = this }.ShowDialog(); };
        Add(teach);

        Add(Head("What it should know"), Note("Your wishes, in your own words. Jarvis follows them with every request."), Words("Your wishes", now.Instructions, Settings.InstructionsLimit, v => Change(s => s with { Instructions = v })));
        Add(Note("What it has remembered. Change or delete anything here.", 14), Words("What it has remembered", now.Memory, Settings.MemoryLimit, v => Change(s => s with { Memory = v })));
        if (hooks.Routines is { } routines)
        {
            var count = Note("");
            var forget = new Button { Content = "Forget them", HorizontalAlignment = HorizontalAlignment.Left };
            void Count() { count.Text = routines.Count == 0 ? "Requests it has done before with fixed steps, such as opening certain apps, are repeated without asking Claude. There are none yet." : $"It can repeat {routines.Count} request{(routines.Count == 1 ? "" : "s")} at once, without asking Claude."; forget.IsEnabled = routines.Count > 0; }
            forget.Click += (_, _) => { routines.ForgetAll(); Count(); };
            Activated += (_, _) => Count();
            Count();
            Add(count, forget);
        }

        if (hooks.Live is { } live)
        {
            Add(Head("Live view"), Note("Type /live and a question, such as /live Where is the export button? For 15 seconds up to four pictures of your screen and your question go to OpenAI, which bills your key; it only gives advice and can't do anything. Close what is private first. Press Esc twice to end it. The key is kept only until Jarvis is closed; without it this is off."));
            var openAi = new PasswordBox { Width = 340, HorizontalAlignment = HorizontalAlignment.Left, Password = live.Key, MaxLength = 500 };
            AutomationProperties.SetName(openAi, "OpenAI key");
            openAi.PasswordChanged += (_, _) => live.Key = openAi.Password;
            Add(openAi);
        }

        Add(Backup());

        Add(Head("Good to know"), Note(
            "• Press Esc twice, move the mouse or type, and Jarvis stops at once.\n" +
            "• Before it sends, buys or deletes something it asks you. No answer means no.\n" +
            "• When you ask something, a picture of your screen goes to Claude, or to the other AI you chose. Password apps are blacked out; close anything else that is private first.\n" +
            "• Your settings stay on this PC, in " + store.Folder + "."));

        Content = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SourceInitialized += (_, _) => Look.HideFromCapture(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => _ = Check();
    }

    private StackPanel Awake(StayAwake awake)
    {
        var part = new StackPanel();
        part.Children.Add(Head("Stay awake"));
        part.Children.Add(Note("Keeps the PC and its screen on for a while, so it doesn't lock by itself either. Or say “keep my PC awake for two hours”. The time that is left shows in the bar. With the lid closed a laptop does what its own settings say."));
        part.Children.Add(Choice("For how long", [("30 minutes", 30), ("1 hour", 60), ("2 hours", 120), ("4 hours", 240), ("8 hours", 480), ("No limit", 0), .. store.Now.AwakeMinutes is 0 or 30 or 60 or 120 or 240 or 480 ? Array.Empty<(string, int)>() : [(Spans.Say(store.Now.AwakeMinutes), store.Now.AwakeMinutes)]], store.Now.AwakeMinutes, v => Change(s => s with { AwakeMinutes = v })));
        part.Children.Add(Choice("On battery, stop at", SettingsFile.Batteries.Select(b => ($"{b} %", b)).ToArray(), store.Now.AwakeBattery, v => Change(s => s with { AwakeBattery = v })));
        var said = Note("", 6);
        var toggle = new Button { Margin = new(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        void Show() => toggle.Content = awake.IsOn ? $"Stop ({awake.Label})" : "Start";
        toggle.Click += (_, _) => { said.Text = awake.IsOn ? awake.Stop() : awake.Start(store.Now.AwakeMinutes); Show(); };
        awake.Changed += Show;
        Closed += (_, _) => awake.Changed -= Show;
        Show();
        part.Children.Add(toggle);
        part.Children.Add(said);
        return part;
    }

    /// Off at first. A paired phone can do everything Jarvis can, so the words say so.
    private StackPanel Phones(Func<string?> newCode, Func<string, bool> give)
    {
        var part = new StackPanel();
        part.Children.Add(Head("Phone"));
        part.Children.Add(Note($"Lets the Jarvis app on your phone send requests, spoken or typed, hear the answers, see what Jarvis is doing, answer its questions and stop it. Speech is understood on this PC, in English, once you have switched on “Hold a key to talk” above. Only on this PC's own address (127.0.0.1, port {PhoneServer.Port}): a phone reaches it only through a connection you set up yourself that keeps that address, such as adb reverse over USB. Tailscale isn't supported yet. A paired phone can do everything Jarvis can, so only pair your own."));
        var on = new CheckBox { Content = "Let my phones connect", IsChecked = store.Now.PhoneLink, Margin = new(0, 4, 0, 0) };
        var show = new Button { Content = "Show a code", Margin = new(0, 8, 8, 0), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = store.Now.PhoneLink };
        var code = new TextBox { IsReadOnly = true, FontSize = 20, FontFamily = new FontFamily("Consolas"), Visibility = Visibility.Collapsed, Margin = new(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 200 };
        AutomationProperties.SetName(code, "Pairing code");
        var list = new StackPanel { Margin = new(0, 8, 0, 0) };
        void Refresh()
        {
            list.Children.Clear();
            foreach (var phone in store.Now.Phones.All)
            {
                var row = new DockPanel { Margin = new(0, 2, 0, 2) };
                var remove = new Button { Content = "Remove", Margin = new(8, 0, 0, 0) };
                AutomationProperties.SetName(remove, "Remove " + phone.Name);
                DockPanel.SetDock(remove, Dock.Right);
                remove.Click += (_, _) => { Change(s => s with { Phones = new([.. s.Phones.All.Where(p => p.TokenHash != phone.TokenHash)]) }); Refresh(); };
                var send = new Button { Content = "Send last answer", Margin = new(8, 0, 0, 0), ToolTip = "Shows the last answer on this phone and reads it there" };
                AutomationProperties.SetName(send, "Send the last answer to " + phone.Name);
                DockPanel.SetDock(send, Dock.Right);
                send.Click += (_, _) => send.Content = give(phone.TokenHash) ? "Sent" : "There is none yet";
                row.Children.Add(remove);
                row.Children.Add(send);
                row.Children.Add(new TextBlock { Text = $"{phone.Name} ({phone.Platform}), paired {phone.Paired.LocalDateTime:d}", VerticalAlignment = VerticalAlignment.Center });
                list.Children.Add(row);
            }
        }
        on.Click += (_, _) =>
        {
            Change(s => s with { PhoneLink = on.IsChecked == true });
            show.IsEnabled = on.IsChecked == true;
            code.Visibility = Visibility.Collapsed;
        };
        show.Click += (_, _) =>
        {
            if (newCode() is not { } shown) { code.Text = "Phones can't connect right now."; code.Visibility = Visibility.Visible; return; }
            code.Text = shown;
            code.Visibility = Visibility.Visible;
            code.ToolTip = "Type it into the Jarvis app on your phone. It works once, for 5 minutes.";
        };
        Activated += (_, _) => Refresh();   // a phone may have paired meanwhile
        Refresh();
        foreach (var piece in new UIElement[] { on, show, code, Note("Type the code into the Jarvis app on your phone. It works once, for 5 minutes.", 6), list }) part.Children.Add(piece);
        return part;
    }

    /// Windows' own voices, and natural ones that are fetched only after the user says yes to their size and source.
    private StackPanel Voice(SettingsHooks hooks)
    {
        var models = hooks.Models;
        var (model, part) = (SpeechModel.Kokoro, new StackPanel());
        var box = new ComboBox { MinWidth = 340, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, "Voice");
        var status = Note("", 6);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var remove = new Button { Content = "Remove the natural voices", Margin = new(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        IReadOnlyList<(string Id, string Name)> all = [];
        bool isFilling = false;
        void Fill()
        {
            isFilling = true;
            bool has = models.Has(model);
            all = [.. SettingsFile.Voices().Where(v => !Jarvis.Speech.NaturalVoice.Is(v.Id)), .. Jarvis.Speech.NaturalVoice.Voices.Select(v => (v.Id, has ? v.Name : $"{v.Name}, a download of {model.SizeText}"))];
            box.Items.Clear();
            foreach (var v in all) box.Items.Add(v.Name);
            box.SelectedIndex = Math.Max(0, all.ToList().FindIndex(v => v.Id == store.Now.Voice));
            remove.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            isFilling = false;
        }
        box.SelectionChanged += async (_, _) =>
        {
            if (isFilling || box.SelectedIndex < 0) return;
            var chosen = all[box.SelectedIndex].Id;
            if (Jarvis.Speech.NaturalVoice.Is(chosen) && !models.Has(model))
            {
                if (MessageBox.Show(this, $"The natural voices are {model.Title} ({model.Licence}), {model.SizeText}, from Hugging Face. They run on this PC, and nothing they read leaves it.\n\nDownload them now?", "Jarvis", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) { Fill(); return; }
                using var stop = new CancellationTokenSource();
                void Stop(object? s, EventArgs e) => stop.Cancel();
                Closed += Stop;
                box.IsEnabled = false;
                status.Text = "Downloading… 0 %";
                try { await models.Fetch(model, new Progress<double>(p => status.Text = $"Downloading… {p:0 %}"), stop.Token); status.Text = "Ready."; }
                catch (Exception e) when (e is ToolException or OperationCanceledException or IOException or UnauthorizedAccessException) { status.Text = e is OperationCanceledException ? "The download was stopped." : e.Message; Fill(); return; }
                finally { Closed -= Stop; box.IsEnabled = true; }
            }
            Change(s => s with { Voice = chosen });
            Fill();
        };
        remove.Click += (_, _) =>
        {
            if (Jarvis.Speech.NaturalVoice.Is(store.Now.Voice)) Change(s => s with { Voice = "" });
            hooks.LetModelsGo();
            try { models.Remove(model); status.Text = "Removed."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "They are still in use. Try again in a moment."; }
            hooks.ModelsChanged();
            Fill();
        };
        Fill();
        foreach (var piece in new UIElement[] { new TextBlock { Text = "Voice", FontSize = 13, Margin = new(0, 6, 0, 4) }, box, status, remove }) part.Children.Add(piece);
        return part;
    }

    private CancellationTokenSource? downloading;

    /// Hold a key to talk. Off at first; the model is fetched only after the user says yes to its size and source.
    private StackPanel Talking(SettingsHooks hooks)
    {
        var models = hooks.Models;
        var model = SpeechModel.English;
        var part = new StackPanel();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new(0, 6, 0, 0) };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var on = new CheckBox { Content = "Hold a key to talk (English)", IsChecked = store.Now.HoldToTalk && models.Has(model), Margin = new(0, 4, 0, 0) };
        var remove = new Button { Content = "Remove the speech model", Margin = new(0, 8, 8, 0), HorizontalAlignment = HorizontalAlignment.Left };
        void Show() => remove.Visibility = models.Has(model) ? Visibility.Visible : Visibility.Collapsed;
        part.Children.Add(Head("Talking"));
        part.Children.Add(Note($"Hold the key, say what you want, and let go. Your voice is understood on this PC by {model.Title} ({model.Licence}) and never leaves it; only the words go to Claude, as when you type. The first time it needs a download of {model.SizeText} from Hugging Face."));
        part.Children.Add(on);
        part.Children.Add(Choice("Key to hold", TalkKeys.Choices.Select(c => (c.Text, c.Name)).ToArray(), store.Now.TalkKey, v => Change(s => s with { TalkKey = v })));
        var sounds = new CheckBox { Content = "A soft sound when it starts and stops listening", IsChecked = store.Now.ListeningSounds, Margin = new(0, 8, 0, 0) };
        sounds.Click += (_, _) => Change(s => s with { ListeningSounds = sounds.IsChecked == true });
        part.Children.Add(sounds);
        part.Children.Add(status);
        part.Children.Add(remove);
        Show();

        on.Click += async (_, _) =>
        {
            if (on.IsChecked != true) { downloading?.Cancel(); Change(s => s with { HoldToTalk = false }); return; }
            if (!models.Has(model))
            {
                var answer = MessageBox.Show(this, $"To understand you, Jarvis needs {model.Title}, {model.SizeText}, from Hugging Face. It stays on this PC.\n\nDownload it now?", "Jarvis", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) { on.IsChecked = false; return; }
                downloading = new();
                remove.IsEnabled = false;
                status.Text = "Downloading… 0 %";
                try { await models.Fetch(model, new Progress<double>(p => status.Text = $"Downloading… {p:0 %}"), downloading.Token); }
                catch (Exception e) when (e is ToolException or OperationCanceledException or IOException or UnauthorizedAccessException)
                {
                    status.Text = e is OperationCanceledException ? "The download was stopped." : e.Message;
                    on.IsChecked = false;
                    return;
                }
                finally { remove.IsEnabled = true; downloading = null; }
            }
            status.Text = $"Ready. Hold {TalkKeys.Choices.FirstOrDefault(c => c.Name == store.Now.TalkKey).Text ?? "the key"} and talk.";
            Change(s => s with { HoldToTalk = true });
            Show();
        };
        remove.Click += (_, _) =>
        {
            Change(s => s with { HoldToTalk = false });
            on.IsChecked = false;
            hooks.LetModelsGo();
            try { models.Remove(model); status.Text = "Removed."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "It couldn't be removed yet: " + e.Message; }
            hooks.ModelsChanged();
            Show();
        };
        Closed += (_, _) => downloading?.Cancel();
        return part;
    }

    private void Change(Func<Settings, Settings> how)
    {
        if (store.Change(how) is { } why) MessageBox.Show(this, why, "Jarvis", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async Task Check()
    {
        claude.Text = "Looking for it…";
        var path = ClaudeCode.Find(store.Now.ClaudePath);
        var state = await Task.Run(() => ClaudeCode.Check(path));
        claude.Text = state switch
        {
            ClaudeCode.State.Ready => "Ready: installed and signed in.",
            ClaudeCode.State.Missing => store.Now.ClaudePath.Length > 0 ? "The program you chose isn't there any more." : "Not found. Jarvis needs it to think.",
            ClaudeCode.State.SignedOut => "Installed, but not signed in. Open a terminal, type claude, and sign in there.",
            _ => "Installed, but it didn't answer. Open a terminal, type claude, and see what it says.",
        };
        install.Visibility = state == ClaudeCode.State.Missing ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Choose()
    {
        var dialog = new OpenFileDialog { Title = "Where is Claude Code?", Filter = "Claude Code|claude.exe" };
        if (dialog.ShowDialog(this) != true) return;
        Change(s => s with { ClaudePath = dialog.FileName });
        _ = Check();
    }

    // MARK: Parts

    private static TextBlock Head(string text)
    {
        var head = new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new(0, 22, 0, 6) };
        AutomationProperties.SetHeadingLevel(head, AutomationHeadingLevel.Level2);
        return head;
    }
    private static TextBlock Note(string text, double above = 0) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, FontSize = 13, LineHeight = 19, Margin = new(0, above, 0, 6) };

    private TextBox Shortcut(string now)
    {
        var field = new TextBox { Text = KeyCombo.ProblemAsShortcut(now) is null ? KeyCombo.Parse(now).ToString() : now, IsReadOnly = true, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(field, "Shortcut");
        field.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key is Key.Tab or Key.Escape && Keyboard.Modifiers == ModifierKeys.None) return;
            e.Handled = true;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            var name = KeyName(key);
            if (name is null) { problem.Text = "Use a letter, a number, Space or a function key."; return; }
            var held = Keyboard.Modifiers;
            var combo = string.Join('+', new[] { (ModifierKeys.Windows, "win"), (ModifierKeys.Control, "ctrl"), (ModifierKeys.Alt, "alt"), (ModifierKeys.Shift, "shift") }.Where(m => held.HasFlag(m.Item1)).Select(m => m.Item2).Append(name));
            if ((KeyCombo.ProblemAsShortcut(combo) ?? tryShortcut(combo)) is { } why) { problem.Text = why; return; }
            problem.Text = "";
            Change(s => s with { Shortcut = combo });
            field.Text = KeyCombo.Parse(combo).ToString();
        };
        return field;
    }
    private static string? KeyName(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString().ToLowerInvariant(),
        >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(),
        >= Key.F1 and <= Key.F24 => key.ToString().ToLowerInvariant(),
        Key.Space => "space",
        _ => null,
    };

    private static StackPanel Choice<T>(string name, (string Text, T Value)[] options, T now, Action<T> onChange) where T : notnull
    {
        var box = new ComboBox { MinWidth = 340, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, name);
        foreach (var (text, _) in options) box.Items.Add(text);
        box.SelectedIndex = Array.FindIndex(options, o => o.Value.Equals(now));
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) onChange(options[box.SelectedIndex].Value); };
        var row = new StackPanel { Margin = new(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = name, FontSize = 13, Margin = new(0, 0, 0, 4) });
        row.Children.Add(box);
        return row;
    }

    private static TextBox Words(string name, string now, int most, Action<string> onChange)
    {
        var field = new TextBox { Text = now, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 76, MaxHeight = 180, MaxLength = most, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AutomationProperties.SetName(field, name);
        // Not with every letter: each change would start a new Claude.
        field.LostKeyboardFocus += (_, _) => onChange(field.Text.Replace("\r\n", "\n").Trim());
        return field;
    }

    /// A field that still has the keyboard hasn't been saved yet.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        Keyboard.ClearFocus();
        base.OnClosing(e);
    }
}
