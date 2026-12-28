using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Jarvis.Core;
using TextBox = System.Windows.Controls.TextBox;

namespace Jarvis.App;

/// What the user has scheduled, and their numbered shortcuts: to see, make, change and end them.
internal sealed class TasksWindow : Window
{
    private readonly Scheduler tasks;
    private readonly ShortcutBook book;
    private readonly StackPanel all = new() { Margin = new(28, 16, 28, 24) };
    private readonly ScrollViewer pages;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool isEditing, showsAll;

    public TasksWindow(Scheduler tasks, ShortcutBook book)
    {
        (this.tasks, this.book) = (tasks, book);
        (Title, Width, Height, MinWidth, MinHeight, WindowStartupLocation, ThemeMode, Icon) = ("Tasks", 580, 700, 440, 360, WindowStartupLocation.CenterOwner, ThemeMode.System, Look.Icon);
        Content = pages = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SourceInitialized += (_, _) => Look.HideFromCapture(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; if (isEditing) Leave(); else Close(); } };
        tasks.Changed += Changed;
        timer.Tick += (_, _) => Changed();
        timer.Start();
        Closed += (_, _) => { timer.Stop(); tasks.Changed -= Changed; tasks.Editing = null; };
        Overview();
    }

    private void Changed() { if (!isEditing) Overview(); }
    private void Leave() { isEditing = false; tasks.Editing = null; Overview(); pages.ScrollToTop(); }

    private T Put<T>(T part) where T : UIElement { all.Children.Add(part); return part; }
    private void Say(string text, double size = 13, double above = 0, bool isStrong = false, double opacity = 1) =>
        Put(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, FontWeight = isStrong ? FontWeights.SemiBold : FontWeights.Normal, Opacity = opacity, Margin = new(0, above, 0, 4) });
    private static Button Make(string text, Action onClick, string? name = null)
    {
        var button = new Button { Content = text, Margin = new(0, 6, 8, 0) };
        if (name is not null) AutomationProperties.SetName(button, name);
        button.Click += (_, _) => onClick();
        return button;
    }
    private void Row(params UIElement?[] parts) { var row = Put(new WrapPanel()); foreach (var p in parts.OfType<UIElement>()) row.Children.Add(p); }

    private void Overview()
    {
        double at = pages.VerticalOffset;
        all.Children.Clear();
        Say("Tasks", 18, 0, true);
        Say("Something Jarvis does once: at a set time, or when what you wait for has happened. It looks without bringing anything to the front, and Claude's small model says whether it is so; unsure counts as no. Your PC has to be on and unlocked. You confirm once, and Jarvis only does what you agreed to.", opacity: 0.8);
        if (tasks.LetsSleep is { } why && tasks.Open.Any(t => t.KeepsAwake)) Say($"Your PC isn't kept awake for them now, because {why}.");
        Row(Make("New task…", () => Edit(null, null)));
        foreach (var task in tasks.Open)
        {
            Say(task.Action, 14, 12, true);
            Say(task.ReadBack(tasks.Now), opacity: 0.8);
            var state = task.State == ScheduledTask.States.Acting ? "Being done now." : string.Join(' ', new[] { task.Seen is { } s ? $"Last seen: {s}." : null, task.Problem, task.NextLook is { } n && n > tasks.Now ? $"Next look {ScheduledTask.Clock(n, tasks.Now)}." : null }.OfType<string>());
            if (state.Length > 0) Say(state);
            bool isWaiting = task.State == ScheduledTask.States.Waiting;
            Row(isWaiting ? Make("Change…", () => Edit(task, null), "Change " + task.Brief) : null, isWaiting ? Make("Do it now", () => tasks.RunNow(task.Id), "Do now: " + task.Brief) : null, Make(isWaiting ? "Cancel it" : "Stop it", () => tasks.Cancel(task.Id), "Cancel " + task.Brief));
        }
        var over = tasks.Tasks.Where(t => t.IsOver).Reverse().ToList();
        if (over.Count > 0) Say("Over", 16, 18, true);
        foreach (var task in showsAll ? over : over.Take(5))
        {
            Say($"{task.Brief}: {task.State.ToString().ToLowerInvariant()}{(task.Ended is { } e ? ", " + ScheduledTask.Clock(e, tasks.Now) : "")}. {task.Result}", above: 6);
            Row(Make("Remove", () => tasks.Remove(task.Id), "Remove " + task.Brief));
        }
        if (!showsAll && over.Count > 5) Row(Make("Show all", () => { showsAll = true; Overview(); }));

        Say("Shortcuts", 18, 26, true);
        Say("A task under a number from 10 to 99. Say or type only the number, on the PC or your phone: Jarvis reads it back and starts it after your yes. Saving one starts nothing.", opacity: 0.8);
        Row(Make("New shortcut…", () => { if (book.Free() is { } free) Edit(null, new() { Number = free }); }));
        foreach (var s in book.All)
        {
            Say($"{s.Number}   {s.Action}", 14, 12, true);
            Say(s.ReadBack(), opacity: 0.8);
            Row(Make("Change…", () => Edit(null, s), $"Change shortcut {s.Number}"), Make("Delete", () => { if (MessageBox.Show(this, $"Delete shortcut {s.Number}?", "Jarvis", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) { book.Remove(s.Id); Overview(); } }, $"Delete shortcut {s.Number}"));
        }
        pages.ScrollToVerticalOffset(at);
    }

    /// `shortcut` null: a task, new or `old`.
    private void Edit(ScheduledTask? old, TaskShortcut? shortcut)
    {
        isEditing = true;
        tasks.Editing = old?.Id;   // it mustn't begin with half of the changes
        all.Children.Clear();
        pages.ScrollToTop();
        bool isShortcut = shortcut is not null;
        Say(isShortcut ? "Shortcut" : old is null ? "New task" : "Change the task", 18, 0, true);
        TextBox Field(string name, string now, double width = double.NaN, string? hint = null)
        {
            Say(name, 13, 10);
            var field = Put(new TextBox { Text = now, Width = width, HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left, MaxLength = 1000, TextWrapping = TextWrapping.Wrap });
            AutomationProperties.SetName(field, name);
            if (hint is not null) Say(hint, 12, 2, opacity: 0.7);
            return field;
        }
        var number = isShortcut ? Field("Number, 10 to 99", shortcut!.Number.ToString(), 80) : null;
        var kind = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(kind, "When");
        WhenKind[] kinds = isShortcut ? [WhenKind.Condition, WhenKind.At, WhenKind.Now] : [WhenKind.Condition, WhenKind.At];
        foreach (var k in kinds) kind.Items.Add(k switch { WhenKind.Condition => "When something has happened", WhenKind.At => "At a set time", _ => "Right away" });
        kind.SelectedIndex = Math.Max(0, Array.IndexOf(kinds, shortcut?.When ?? old?.When ?? WhenKind.Condition));
        if (isShortcut && shortcut!.Action.Length == 0) kind.SelectedIndex = 0;
        Say("When", 13, 10);
        Put(kind);
        int from = all.Children.Count;
        var condition = Field("What has to be true", shortcut?.Condition ?? old?.Condition ?? "", hint: "For example: the download report.pdf is finished");
        var place = Field("Where to look", shortcut?.Place ?? old?.Place ?? "", hint: @"The name of an app that is open, such as Slack, or a folder, such as %USERPROFILE%\Downloads");
        var every = Field("Look every … minutes", (shortcut?.Every ?? old?.Every ?? 5).ToString(), 80);
        int middle = all.Children.Count;
        var time = Field("Time", shortcut is { When: WhenKind.At } ? $"{shortcut.Hour:00}:{shortcut.Minute:00}" : old?.At is { } at ? at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) : "", 80);
        var day = isShortcut ? null : Field("Day, if not the next time it is that late", old?.At is { } date ? date.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "", 160, "today, tomorrow, a weekday or 2026-12-31");
        int end = all.Children.Count;
        int hours = shortcut?.GiveUpMinutes ?? (old is null ? 120 : (int)Math.Max(1, (old.GiveUp - (old.At ?? tasks.Now)).TotalMinutes));
        var giveUp = Field("Give up after … minutes", hours.ToString(), 80, "With a set time: how long after it Jarvis may still try if your PC isn't ready");
        int last = all.Children.Count;
        var then = Field("What to do then", shortcut?.Action ?? old?.Action ?? "", hint: "For example: open it");
        var message = shortcut?.Message ?? old?.Message;
        Say("If it is to send a message, fill in all three. It is then sent without asking again: only these words, only there, only once.", 13, 14, opacity: 0.8);
        var words = Field("The exact words", message?.Text ?? "");
        var app = Field("App", message?.App ?? "", 220);
        var chat = Field("Name of the chat or person, as the app shows it", message?.Chat ?? "", 300);
        var keeps = Put(new CheckBox { Content = "Keep the PC awake until then", IsChecked = shortcut?.KeepsAwake ?? old?.KeepsAwake ?? true, Margin = new(0, 12, 0, 0) });
        var problem = Put(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 0) });
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);

        void Fit()
        {
            var now = kinds[kind.SelectedIndex];
            for (int i = from; i < last; i++) all.Children[i].Visibility = (i < middle ? now == WhenKind.Condition : i < end ? now == WhenKind.At : now != WhenKind.Now) ? Visibility.Visible : Visibility.Collapsed;
        }
        kind.SelectionChanged += (_, _) => Fit();
        Fit();

        TaskMessage? Message()
        {
            string[] parts = [words.Text.Trim(), app.Text.Trim(), chat.Text.Trim()];
            return parts.All(p => p.Length == 0) ? null : parts.Any(p => p.Length == 0) ? throw new ToolException("A message needs its words, the app and the chat.") : new(parts[0], parts[1], parts[2]);
        }
        static int Minutes(TextBox field, string what) => int.TryParse(field.Text.Trim(), out int n) && n > 0 ? n : throw new ToolException($"{what} has to be a number of minutes.");

        async Task Save()
        {
            problem.Text = "";
            try
            {
                var now = kinds[kind.SelectedIndex];
                if (isShortcut)
                {
                    var (h, m) = now == WhenKind.At ? ScheduledTask.HourOf(time.Text) ?? throw new ToolException("The time has to look like 23:30.") : (0, 0);
                    book.Save(shortcut! with
                    {
                        Number = int.TryParse(number!.Text.Trim(), out int n) ? n : 0, When = now, Condition = condition.Text, Place = place.Text.Trim(), Every = now == WhenKind.Condition ? Minutes(every, "How often to look") : null, Hour = h, Minute = m,
                        GiveUpMinutes = now == WhenKind.Now ? null : Minutes(giveUp, "When to give up"), Action = then.Text, Message = Message(), KeepsAwake = keeps.IsChecked == true,
                    });
                    Leave();
                    return;
                }
                DateTimeOffset? at = now == WhenKind.At ? ScheduledTask.Date(time.Text, day!.Text, tasks.Now, tasks.Zone) ?? throw new ToolException("The time has to look like 23:30, and the day like tomorrow, Friday or 2026-12-31.") : null;
                var made = (old ?? new()) with
                {
                    When = now, At = at, Condition = now == WhenKind.Condition ? condition.Text.Trim() : "", Place = now == WhenKind.Condition ? place.Text.Trim() : "", Every = now == WhenKind.Condition ? Minutes(every, "How often to look") : null,
                    GiveUp = (at ?? tasks.Now).AddMinutes(Minutes(giveUp, "When to give up")), Action = then.Text.Trim(), Message = Message(), KeepsAwake = keeps.IsChecked == true,
                };
                if (made.Trouble(tasks.Now) is { } why) throw new ToolException(why);
                problem.Text = "Looking once…";
                made = await tasks.Prepared(made);
                // Start is the yes, so all of it is shown once more first.
                if (MessageBox.Show(this, made.ReadBack(tasks.Now) + "\n\nStart it?", "Jarvis", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) { problem.Text = ""; return; }
                tasks.Add(made);
                Leave();
            }
            catch (ToolException e) { problem.Text = e.Message; }
        }
        Row(Make(isShortcut ? "Save" : "Start…", () => _ = Save()), Make("Back", Leave));
    }
}
