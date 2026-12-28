using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Jarvis.Core;
using TextBox = System.Windows.Controls.TextBox;

namespace Jarvis.App;

/// "Teach": pick what you would have wanted to hear in 30 short situations, see what was learned from it, and what was learned from what you said about replies.
internal sealed class TeachWindow : Window
{
    private readonly SettingsStore store;
    private readonly ReactionLog? log;
    private readonly Func<string, Task<string>> ask;
    private readonly StackPanel all = new() { Margin = new(28, 16, 28, 24) };
    private readonly ScrollViewer pages;
    private Situation? asked;
    private string problem = "";
    private bool isLearning;
    private int shown = 10;

    public TeachWindow(SettingsStore store, ReactionLog? log, Func<string, Task<string>> ask)
    {
        (this.store, this.log, this.ask) = (store, log, ask);
        (Title, Width, Height, MinWidth, MinHeight, WindowStartupLocation, ThemeMode, Icon) = ("Teach", 560, 680, 420, 360, WindowStartupLocation.CenterOwner, ThemeMode.System, Look.Icon);
        Content = pages = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SourceInitialized += (_, _) => Look.HideFromCapture(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; if (asked is null) Close(); else { asked = null; Draw(); } }
            // 1 to 3 pick an answer, so 30 of them go quickly.
            else if (asked is { } now && Keyboard.FocusedElement is not TextBox && e.Key - Key.D1 is >= 0 and < 9 and var n && n < now.Choices.Length) { e.Handled = true; Answer(now.Choices[n]); }
        };
        if (log is not null) log.Changed += Draw;
        Closed += (_, _) => { if (log is not null) log.Changed -= Draw; };
        Draw();
    }

    private Taught Taught => store.Now.Taught;
    private void Change(Func<Taught, Taught> how) => store.Change(s => s with { Taught = how(s.Taught) });

    private T Put<T>(T part) where T : UIElement { all.Children.Add(part); return part; }
    private TextBlock Say(string text, double size = 13, double above = 0, bool isStrong = false, double opacity = 1)
    {
        var block = Put(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, FontWeight = isStrong ? FontWeights.SemiBold : FontWeights.Normal, Opacity = opacity, Margin = new(0, above, 0, 4) });
        if (size >= 16) AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level2);
        return block;
    }
    private static Button Make(string text, Action onClick, bool isEnabled = true, string? name = null)
    {
        var button = new Button { Content = text, Margin = new(0, 6, 8, 0), IsEnabled = isEnabled };
        if (name is not null) AutomationProperties.SetName(button, name);
        button.Click += (_, _) => onClick();
        return button;
    }
    private void Row(params UIElement[] parts) { var row = Put(new WrapPanel()); foreach (var p in parts) row.Children.Add(p); }

    private void Answer(string wanted)
    {
        if (asked is not { } about) return;
        Change(t => t.Answered(about, wanted));
        asked = Taught.Next;
        Draw();
    }

    private void Draw()
    {
        double at = pages.VerticalOffset;
        all.Children.Clear();
        if (asked is { } now) { Practice(now); pages.ScrollToTop(); return; }
        Overview();
        if (log is not null) Feedback(log);
        pages.ScrollToVerticalOffset(at);
    }

    private void Practice(Situation now)
    {
        Say($"{Taught.Lessons.All.Count + 1} of {Situation.All.Count}", 12, opacity: 0.7);
        Say($"You: “{now.Request}”", 17, 4, true);
        Say(now.Facts, opacity: 0.8);
        Say("What would you like to hear?", 14, 10, true);
        for (int i = 0; i < now.Choices.Length; i++)
        {
            var choice = now.Choices[i];
            var button = Put(new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new(12, 8, 12, 8), Margin = new(0, 6, 0, 0), Content = new TextBlock { Text = $"{i + 1}   {(choice.Length == 0 ? "Nothing, I can see it" : choice)}", TextWrapping = TextWrapping.Wrap } });
            button.Click += (_, _) => Answer(choice);
        }
        Say("Or in your own words, then Return", 13, 12);
        var own = Put(new TextBox { MaxLength = Teaching.WantedLimit });
        AutomationProperties.SetName(own, "Your own words");
        own.KeyDown += (_, e) => { if (e.Key == Key.Enter && own.Text.Trim().Length > 0) { e.Handled = true; Answer(own.Text); } };
        Row(Make("Back", () => { Change(t => t.WithoutLast()); asked = Taught.Next; Draw(); }, Taught.Lessons.All.Count > 0), Make("Stop for now", () => { asked = null; Draw(); }));
    }

    private void Overview()
    {
        var t = Taught;
        int count = t.Lessons.All.Count;
        Say("How it reports back", 17, 0, true);
        Say($"Pick the answers you'd like to hear, about five minutes. {Teaching.Enough} are enough to learn from; Claude then writes itself a short guide, which takes a few small requests of your plan.", opacity: 0.8);
        if (count > 0) Say($"{count} of {Situation.All.Count} answered");
        Row(Make(count == 0 ? "Start" : "Go on", () => { asked = Taught.Next; Draw(); }, t.Next is not null), Make(isLearning ? "Asking Claude…" : t.Guide.Length == 0 ? "Learn from my answers" : "Learn again", () => _ = Learn(), !isLearning && count >= Teaching.Enough));
        if (problem.Length > 0) Say(problem, above: 6);
        if (t.Guide.Length > 0)
        {
            Say("What it learned", 16, 16, true);
            if (t.Fit is { } fit) Say($"Picks your answer {fit.After} of {fit.Of} times, before {fit.Before}", opacity: 0.8);
            var guide = Put(new TextBox { Text = t.Guide, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 200, MaxLength = SettingsFile.TextLimit, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            AutomationProperties.SetName(guide, "What it learned");
            guide.LostKeyboardFocus += (_, _) => Change(x => x with { Guide = guide.Text.Replace("\r\n", "\n").Trim() });
        }
        if (t.Corrections.All.Count > 0) Say("What you said", 16, 16, true);
        foreach (var c in t.Corrections.All) Say($"“{c.Comment}”" + (c.Reply.Length > 0 ? $", about: {c.Reply}" : ""));
        if (count > 0 || t.Corrections.All.Count > 0) Row(Make("Forget everything it learned", () => { if (IsSure("Forget your answers and what was learned from them?")) { Change(_ => Taught.Nothing); Draw(); } }));
    }

    private bool IsSure(string question) => MessageBox.Show(this, question, "Jarvis", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async Task Learn()
    {
        var before = Taught;
        (isLearning, problem) = (true, "");
        Draw();
        try
        {
            var learned = await Teaching.Learn(before, ask);
            // Only if nothing has been answered or cleared meanwhile.
            if (Taught.Lessons == before.Lessons && Taught.Corrections == before.Corrections) Change(t => t with { Guide = learned.Guide, Fit = learned.Fit, Brief = learned.Brief });
        }
        catch (ToolException e) { problem = "Jarvis couldn't learn from your answers: " + e.Message; }
        isLearning = false;
        Draw();
    }

    // MARK: What was said about replies

    private CheckBox Switch(string text, bool now, Func<Settings, bool, Settings> set)
    {
        var box = Put(new CheckBox { Content = text, IsChecked = now, Margin = new(0, 6, 0, 0) });
        box.Click += (_, _) => { store.Change(s => set(s, box.IsChecked == true)); Draw(); };
        return box;
    }

    private void Feedback(ReactionLog log)
    {
        Say("Your feedback", 17, 24, true);
        Say($"Say “perfect”, “too much” or “no, I meant Chrome” after a reply. What Jarvis learns from it goes to Claude with your requests, and never changes what it asks you first. Feedback is encrypted and stays on this PC for {ReactionLog.DaysKept} days, what was learned until you undo it. Requests without feedback are only counted.", opacity: 0.8);
        Switch("Learn from my reactions", store.Now.LearnsFromReactions, (s, v) => s with { LearnsFromReactions = v });
        if (log.Problem is { } trouble) Say(trouble);
        if (log.Troubles is { } n) Say($"Corrected, stopped or repeated: {n} of 100 requests", opacity: 0.8);
        if (store.Now.LearnsFromReactions)
        {
            Switch("Try other reply lengths", store.Now.TriesLengths, (s, v) => s with { TriesLengths = v });
            Say("About 1 in 10 replies is then shorter or fuller than usual. Say “too long”, “too short” or “perfect”, and it learns what you like.", 12, opacity: 0.8);
            if (store.Now.TriesLengths && log.Length.IsTold) Say("You have told it how long replies should be, so it follows that.");
            else if (store.Now.TriesLengths)
            {
                Say("After doing something: " + Describe(log.Length, ReplyLength.Situations.Task));
                Say("Answers to questions: " + Describe(log.Length, ReplyLength.Situations.Question));
                Row(Make("Start again", log.StartLengthAgain));
            }
        }
        if (log.Entries.Count > 0 || log.Rules.Count > 0 || log.Problem is not null) Row(Make("Forget all feedback", () => { if (IsSure("Forget all your feedback and what was learned from it?")) log.DeleteAll(); }));

        var known = log.Rules.Where(r => !r.IsOff).Reverse().ToList();
        if (known.Count > 0) Say("What it learned from you", 16, 16, true);
        foreach (var rule in known)
        {
            var row = Put(new DockPanel { Margin = new(0, 2, 0, 2) });
            var forget = Make("Forget", () => log.Forget(rule), name: "Forget: " + rule.Text);
            forget.Margin = new(8, 0, 0, 0);
            DockPanel.SetDock(forget, Dock.Right);
            row.Children.Add(forget);
            row.Children.Add(new TextBlock { Text = rule.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        }

        if (log.Entries.Count == 0) return;
        Say("Your feedback, newest first", 16, 16, true);
        foreach (var entry in log.Entries.Reverse().Take(shown))
        {
            Say($"{entry.Time.LocalDateTime:g} · {(entry.From == "phone" ? "phone" : "PC")}", 12, 10, opacity: 0.7);
            Say($"You asked: “{entry.Request}”");
            if (entry.Apps.Count > 0) Say("Jarvis opened " + string.Join(", ", entry.Apps));
            for (int i = 0; i < entry.Said.Count; i++)
            {
                int which = i;
                var said = entry.Said[i];
                Say($"You said: “{said.Words}”");
                Say("Learned: " + Learned(said, log.RuleOf(said), log.TeachesLength(entry, said)), isStrong: said.IsValid && !said.IsUndone);
                var buttons = new List<UIElement>();
                if (said.IsValid && (log.RuleOf(said) is not null || said.Reaction.Kind == Reaction.Kinds.Manner)) buttons.Add(Make(said.IsUndone ? "Remember it" : "Undo", () => log.Remember(entry.Id, which, said.IsUndone)));
                buttons.Add(Make(said.IsRight == false ? "It was right" : "Wrong?", () => log.Judge(entry.Id, which, said.IsRight == false)));
                Row([.. buttons]);
            }
            Row(Make("Delete this feedback", () => log.Delete(entry.Id)));
        }
        if (log.Entries.Count > shown) Row(Make("Show more", () => { shown += 20; Draw(); }));
    }

    internal static string Describe(ReplyLength learner, ReplyLength.Situations situation)
    {
        int count = learner.Reactions(situation);
        var name = learner.Preferred(situation) switch { ReplyLength.Lengths.Short => "short", ReplyLength.Lengths.Detailed => "fuller", _ => "as usual" };
        var result = learner.Compare(situation) switch
        {
            ReplyLength.Comparison.TooEarly => ", too early to tell whether that is better", ReplyLength.Comparison.Better => ", and you complain less than before",
            ReplyLength.Comparison.Worse => ", no better than before", ReplyLength.Comparison.NoDifference => ", no clear difference yet", _ => "",
        };
        return $"{name}, from {count} reaction{(count == 1 ? "" : "s")}{result}.";
    }

    /// In plain words, and never more than what really follows.
    internal static string Learned(Said said, Rule? rule, bool teachesLength) => said switch
    {
        { IsRight: false } => "Nothing. You said this was misunderstood.",
        { IsUndone: true } => "Nothing. You undid this.",
        _ when rule is not null => rule.Text,
        { Counts: false } => "Nothing, as it wasn't clear enough.",
        _ => said.Reaction.Kind switch
        {
            Reaction.Kinds.Praise => "Keep doing it this way.",
            Reaction.Kinds.Manner => teachesLength ? "Counts towards how long replies are." : said.By == "rules" ? "Replies follow this from now on." : "Nothing for next time.",
            Reaction.Kinds.Correction or Reaction.Kinds.Wrong => "Nothing for next time, only that this was wrong.",
            Reaction.Kinds.Undone => "That this was undone.", Reaction.Kinds.Again => "That you had to ask twice.", Reaction.Kinds.Stopped => "That you stopped it.",
            _ => "Nothing, as it wasn't clear enough.",
        },
    };
}
