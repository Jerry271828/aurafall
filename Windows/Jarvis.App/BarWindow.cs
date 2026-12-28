using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Jarvis.Core;
using TextBox = System.Windows.Controls.TextBox;

namespace Jarvis.App;

/// The small bar at the top of the screen: what it is doing, a field to ask in, the answer, and Yes and No when something waits for the user.
internal sealed class BarWindow : Window
{
    private readonly Session session;
    private readonly TextBox input = new() { FontSize = 15, Background = Brushes.Transparent, BorderThickness = new(0), Foreground = Look.Ink, CaretBrush = Look.Coral, MinWidth = 250, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 20_000, MaxLines = 6, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock hint = new() { FontSize = 15, Foreground = Look.Quiet, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new(3, 0, 0, 1) };
    private readonly TextBlock label = new() { FontSize = 12, Foreground = Look.Quiet, Margin = new(3, 0, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBox reply = new() { FontSize = 14, Foreground = Look.Ink, Background = Brushes.Transparent, BorderThickness = new(0), TextWrapping = TextWrapping.Wrap, IsReadOnly = true, IsTabStop = false, Padding = new(0) };
    private readonly ScrollViewer replyArea;
    private readonly Border question;
    private readonly TextBlock what = new() { FontSize = 14, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap };
    private readonly Button stop, yes, no;
    private readonly DispatcherTimer reading = new();
    private nint appBefore;
    private Guid shownQuestion;
    private readonly WrapPanel jobRow = new() { Visibility = Visibility.Collapsed };

    public event Action<string>? Asked;
    public event Action? Stopped, WantsSettings;
    public BarPlace Place { get; set; }
    /// Something small to show all the time, such as how long the PC stays awake.
    public Func<string> Aside { get; set; } = () => "";
    /// Only the words change, so what the bar shows doesn't stay longer for it.
    public void ShowAside() => label.Text = Aside() is { Length: > 0 } aside ? $"{session.Label} · {aside}" : session.Label;

    public BarWindow(Session session)
    {
        this.session = session;
        Title = "Jarvis";
        (WindowStyle, AllowsTransparency, Background, Topmost, ShowInTaskbar, ShowActivated, ResizeMode) = (WindowStyle.None, true, Brushes.Transparent, true, false, false, ResizeMode.NoResize);
        (SizeToContent, FontFamily, UseLayoutRounding) = (SizeToContent.WidthAndHeight, new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"), true);

        AutomationProperties.SetName(input, "Ask Jarvis");
        AutomationProperties.SetName(reply, "Jarvis's answer");
        AutomationProperties.SetLiveSetting(reply, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(what, AutomationLiveSetting.Assertive);
        stop = Look.Button("Stop", () => Stopped?.Invoke());
        yes = Look.Button("Yes, do it", () => session.Decide(shownQuestion, true), isMain: true);
        no = Look.Button("No", () => session.Decide(shownQuestion, false));

        var row = new DockPanel { LastChildFill = true };
        var logo = new Image { Source = Look.Logo, Width = 26, Height = 26, Margin = new(0, 0, 10, 0), ToolTip = "Settings (Ctrl+,)", Cursor = Cursors.Hand };
        logo.MouseLeftButtonUp += (_, _) => WantsSettings?.Invoke();
        DockPanel.SetDock(logo, Dock.Left);
        DockPanel.SetDock(stop, Dock.Right);
        stop.Margin = new(10, 0, 0, 0);
        stop.VerticalAlignment = VerticalAlignment.Center;
        var field = new Grid();
        field.Children.Add(hint);
        field.Children.Add(input);
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(label);
        middle.Children.Add(field);
        row.Children.Add(logo);
        row.Children.Add(stop);
        row.Children.Add(middle);

        replyArea = new ScrollViewer { Content = reply, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 12, 0, 0), Focusable = false };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 12, 0, 0) };
        no.Margin = new(8, 0, 0, 0);
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        var asks = new StackPanel();
        asks.Children.Add(what);
        asks.Children.Add(buttons);
        question = new Border { Child = asks, Margin = new(0, 12, 0, 0), Padding = new(12), CornerRadius = new(10), Background = Look.Field, BorderBrush = Look.Coral, BorderThickness = new(1) };

        var all = new StackPanel { Width = 420 };
        all.Children.Add(row);
        all.Children.Add(question);
        all.Children.Add(replyArea);
        all.Children.Add(jobRow);
        Content = new Border { Child = all, Background = Look.Panel, BorderBrush = Look.Edge, BorderThickness = new(1), CornerRadius = new(16), Padding = new(14, 10, 14, 12) };

        input.PreviewKeyDown += OnKey;
        input.TextChanged += (_, _) => Refresh();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Leave(); }
            // The settings without the mouse, as on the Mac.
            else if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; WantsSettings?.Invoke(); }
        };
        session.Changed += Refresh;
        SizeChanged += (_, _) => PutInPlace();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PutInPlace);
        reading.Tick += (_, _) => { reading.Stop(); if (!session.IsWorking && !HasKeyboard && !IsMouseOver) Hide(); else if (!session.IsWorking) reading.Start(); };
        SourceInitialized += (_, _) => Look.HideFromCapture(this);
        IsVisibleChanged += (_, _) => { if (!IsVisible) taking?.Cancel(); };
        FocusManager.SetFocusedElement(this, input);
        Refresh();
    }

    /// Background jobs under the bar: a click shows what came of one, the × stops it or clears it away.
    public void Show(AgentJobs jobs)
    {
        jobRow.Children.Clear();
        foreach (var job in jobs.All)
        {
            var name = job.Brief.Length > 26 ? job.Brief[..26] + "…" : job.Brief;
            var chip = Look.Button((job.State switch { AgentJob.States.Running => "◌ ", AgentJob.States.Done => "✓ ", _ => "! " }) + name, () => session.Reply = job.State switch
            {
                AgentJob.States.Running => $"Claude is working on: {job.Task}",
                AgentJob.States.Done => job.Result.Length > 0 ? job.Result : job.Ending,
                _ => $"Claude couldn't finish: {job.Result}",
            });
            chip.ToolTip = job.Folder ?? "A question";
            AutomationProperties.SetName(chip, $"Background job {job.Brief}, {job.State}");
            var close = Look.Button("×", () => jobs.Dismiss(job.Id));
            AutomationProperties.SetName(close, (job.State == AgentJob.States.Running ? "Stop " : "Clear ") + job.Brief);
            (chip.Margin, close.Margin) = (new(0, 10, 2, 0), new(0, 10, 10, 0));
            jobRow.Children.Add(chip);
            jobRow.Children.Add(close);
        }
        jobRow.Visibility = If(jobs.All.Count > 0);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        // While an input method is choosing characters, Return belongs to it.
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        var text = input.Text.Trim();
        if (text.Length == 0) return;
        input.Clear();
        GiveBackKeyboard();
        Asked?.Invoke(text);
    }

    /// Esc in the bar: stops what is under way, otherwise puts the bar away.
    private void Leave()
    {
        if (session.IsWorking) { Stopped?.Invoke(); return; }
        GiveBackKeyboard();
        Hide();
    }

    /// Windows can leave the keyboard with another app although this window counts as active.
    private bool HasKeyboard => new WindowInteropHelper(this).Handle is var own && own != 0 && Native.GetForegroundWindow() == own;

    /// The shortcut: opens the bar to type in, and closes it again.
    public void Toggle()
    {
        if (IsVisible && HasKeyboard && input.IsKeyboardFocused) { GiveBackKeyboard(); Hide(); return; }
        Open(toType: true);
    }

    public void Open(bool toType)
    {
        reading.Stop();
        var front = Native.GetForegroundWindow();
        if (Native.ProcessOf(front) != Environment.ProcessId) appBefore = front;
        bool wasVisible = IsVisible;
        if (!wasVisible) Show();
        if (!wasVisible || toType) PutInPlace();
        if (!toType) return;
        _ = TakeKeyboard();
    }

    private CancellationTokenSource? taking;
    private async Task TakeKeyboard()
    {
        // Only the latest wish counts: two at once would fight over the keyboard.
        taking?.Cancel();
        var pass = (taking = new()).Token;
        void Focus() { input.Focus(); Keyboard.Focus(input); }
        Activate();
        Focus();
        try { await Jarvis.App.Foreground.Take(new WindowInteropHelper(this).Handle, pass); } catch (Exception e) when (e is ToolException or OperationCanceledException) { }   // then the user has to click into it
        if (pass.IsCancellationRequested) return;
        // A window that has just been made only takes the cursor once it has been laid out.
        await Dispatcher.Yield(DispatcherPriority.Input);
        if (IsVisible && HasKeyboard) Focus();
    }

    /// What follows must reach the user's app, so the bar lets go of the keyboard first.
    public void GiveBackKeyboard()
    {
        if (!HasKeyboard) return;
        if (appBefore != 0 && Native.IsWindow(appBefore)) Native.SetForegroundWindow(appBefore);
        Keyboard.ClearFocus();
    }

    /// Out of the way of a click that is meant for what is under the bar. Esc Esc still stops meanwhile.
    public void StepAside()
    {
        if (!IsVisible || session.IsUsersTurn) return;
        Hide();
        var back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        back.Tick += (_, _) => { back.Stop(); Open(toType: false); };
        back.Start();
    }

    /// At the top of the screen Jarvis looks at: the one with the window the user was in, or else the one with the mouse.
    private void PutInPlace()
    {
        if (PresentationSource.FromVisual(this) is not HwndSource { Handle: var handle }) return;
        var (_, work) = Native.ScreenAt(appBefore != 0 && Native.IsWindow(appBefore) && !Native.IsIconic(appBefore) && Native.FrameOf(appBefore) is { IsEmpty: false } before ? before.Center : Native.Pointer);
        double scale = Native.GetDpiForWindow(handle) / 96.0;
        int width = (int)(ActualWidth * scale), gap = (int)(12 * scale);
        int x = Place switch { BarPlace.Left => work.X + gap, BarPlace.Right => work.Right - width - gap, _ => work.X + (work.Width - width) / 2 };
        Native.SetWindowPos(handle, 0, x, work.Y + gap, 0, 0, Native.NoSize | Native.NoZOrder | Native.NoActivate);
    }

    private static Visibility If(bool isTrue) => isTrue ? Visibility.Visible : Visibility.Collapsed;

    private void Refresh()
    {
        bool isError = session.Phase.Kind == PhaseKind.Error;
        ShowAside();
        label.Foreground = isError || session.IsWorking ? Look.Coral : Look.Quiet;
        hint.Text = session.IsListening ? "Talk, then let go of the key" : session.Phase.Kind switch
        {
            PhaseKind.Asking => "Type your answer", PhaseKind.Confirming => "Tab for yes, or type yes or no",
            _ when session.IsWorking && session.Heard.Length > 0 => $"“{session.Heard}”",   // what it understood
            _ => "Ask Jarvis",
        };
        label.Foreground = session.IsListening ? Look.Coral : label.Foreground;
        hint.Visibility = If(input.Text.Length == 0);
        stop.Visibility = If(session.IsWorking || session.IsSpeaking || session.IsListening);
        var waiting = session.Confirmation;
        question.Visibility = If(waiting is not null);
        if (waiting is not null && waiting.Id != shownQuestion)
        {
            shownQuestion = waiting.Id;
            what.Text = waiting.What;
            Open(toType: false);
        }
        if (reply.Text != session.Reply) reply.Text = session.Reply;
        replyArea.Visibility = If(session.Reply.Length > 0 && waiting is null);
        if (session.IsWorking) reading.Stop();
        else if (IsVisible)
        {
            reading.Interval = TimeSpan.FromSeconds(Math.Clamp(6 + session.Reply.Length / 14.0, 8, 60));
            reading.Stop();
            reading.Start();
        }
    }
}
