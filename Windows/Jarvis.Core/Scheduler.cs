using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// The PC and Claude, as the scheduler needs them. Tests play both.
public sealed class SchedulerHands
{
    /// What an app or a folder shows. Throws a ToolException if that can't be seen.
    public Func<string, Task<string>> Look { get; init; } = _ => throw new ToolException("Not here.");
    /// One question to the small model, with these instructions.
    public Func<string, string, Task<string>> Ask { get; init; } = (_, _) => throw new ToolException("Not here.");
    public Func<bool> IsLocked { get; init; } = () => false;
    /// Nothing is going on that this would get in the way of.
    public Func<bool> IsFree { get; init; } = () => true;
    /// The user has the mouse or keyboard in their hands.
    public Func<bool> IsUserBusy { get; init; } = () => false;
    /// Tells the user something, as soon as nothing else is going on: on the phone it came from, or here.
    public Action<string, string?> Announce { get; init; } = (_, _) => { };
    public Action<bool> HoldAwake { get; init; } = _ => { };
    /// Percent of the battery, and whether it is charging. Null: there is none.
    public Func<(int? Percent, bool IsPluggedIn)> Power { get; init; } = () => (null, true);
    /// Has the work done and says how it went.
    public Func<ScheduledTask, string, Task<(ScheduledTask.States State, string? Reply)>> Perform { get; init; } = (_, _) => Task.FromResult<(ScheduledTask.States, string?)>((ScheduledTask.States.Done, null));
    public Action StopWork { get; init; } = () => { };
}

/// Waits for the time or the condition of what the user scheduled, keeps the PC awake for it, and has it done once. Everything here belongs to the thread of the bar.
public sealed class Scheduler
{
    public const int MostWaiting = 20, KeptOver = 20;
    /// How long the user has to have left the mouse and keyboard alone before a task begins.
    public static readonly TimeSpan HandsOff = TimeSpan.FromSeconds(3);
    /// A condition that was true this long ago is looked at again before anything is done about it.
    private static readonly TimeSpan staleAfter = TimeSpan.FromMinutes(2);
    public const string NotDone = "Not done:";

    private readonly SettingsStore settings;
    private readonly SchedulerHands hands;
    private readonly TimeProvider clock;
    private readonly string? file;
    private readonly Dictionary<int, DateTimeOffset> met = [];
    private readonly List<DateTimeOffset> declined = [];
    private (int Id, bool IsSent, bool HasNewChat)? acting;
    private bool isStepping;

    public IReadOnlyList<ScheduledTask> Tasks { get; private set; } = [];
    public event Action? Changed;
    /// The user is changing it, so it mustn't start with half of the changes.
    public int? Editing { get; set; }
    public bool IsActing => acting is not null;
    /// Why the PC isn't kept awake although a task asks for it.
    public string? LetsSleep { get; private set; }
    public IReadOnlyList<ScheduledTask> Open => [.. Tasks.Where(t => !t.IsOver)];

    public Scheduler(SettingsStore settings, SchedulerHands hands, string? folder, TimeProvider? clock = null)
    {
        (this.settings, this.hands, this.clock) = (settings, hands, clock ?? TimeProvider.System);
        if (folder is null) return;
        file = Path.Combine(folder, "tasks.json");
        try { Tasks = JsonSerializer.Deserialize<List<ScheduledTask>>(File.ReadAllText(file)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        // What was under way can't be taken up again, as it may be half done.
        foreach (var task in Tasks.Where(t => t.State == ScheduledTask.States.Acting).ToList()) Finish(task.Id, ScheduledTask.States.Failed, "Jarvis was closed while doing it.", tell: true);
    }

    public DateTimeOffset Now => clock.GetLocalNow();
    public TimeZoneInfo Zone => clock.LocalTimeZone;

    private void Set(IReadOnlyList<ScheduledTask> tasks)
    {
        Tasks = tasks;
        if (file is not null)
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file + ".new", JsonSerializer.Serialize(tasks));
                File.Move(file + ".new", file, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // it still counts until Jarvis is closed
        Changed?.Invoke();
    }
    private void Change(int id, Func<ScheduledTask, ScheduledTask> how) => Set([.. Tasks.Select(t => t.Id == id ? how(t) : t)]);
    private ScheduledTask? Find(int id) => Tasks.FirstOrDefault(t => t.Id == id);

    // MARK: Making and changing

    /// Looks once, so that the user hears now if that place can't be seen, and later looks can tell what has changed.
    public async Task<ScheduledTask> Prepared(ScheduledTask task)
    {
        task = task with { State = ScheduledTask.States.Waiting, Made = Now, LastLook = null, Seen = null, Problem = null, Result = null, Ended = null, Before = null, NextLook = task.When == WhenKind.Condition ? Now : null };
        return task.When != WhenKind.Condition ? task : task with { Before = ConditionCheck.Shortened(await hands.Look(task.Place), ConditionCheck.BeforeLimit) };
    }

    /// Only for what the user has agreed to: with a yes, or with Start in the settings.
    public ScheduledTask Add(ScheduledTask task)
    {
        if (task.Trouble(Now) is { } why) throw new ToolException(why);
        if (task.Id != 0 && Find(task.Id) is { } old)
        {
            if (old.State != ScheduledTask.States.Waiting) throw new ToolException("It has already started, so it can only be stopped.");
            Set([.. Tasks.Select(t => t.Id == task.Id ? task : t)]);
        }
        else
        {
            if (Open.Count >= MostWaiting) throw new ToolException($"There are already {MostWaiting} tasks waiting. Cancel one first.");
            task = task with { Id = Tasks.Select(t => t.Id).DefaultIfEmpty().Max() + 1 };
            var over = Tasks.Where(t => t.IsOver).Select(t => t.Id).ToList();
            var gone = over.Take(Math.Max(0, over.Count - KeptOver)).ToHashSet();
            Set([.. Tasks.Where(t => !gone.Contains(t.Id)), task]);
        }
        met.Remove(task.Id);
        KeepAwake();
        return task;
    }

    /// Ends one that waits, or stops one that is under way.
    public void Cancel(int id)
    {
        if (Find(id) is not { IsOver: false }) return;
        bool wasActing = acting?.Id == id;
        Finish(id, ScheduledTask.States.Stopped, null, tell: false);
        if (wasActing) hands.StopWork();
    }
    public void Remove(int id) { Cancel(id); Set([.. Tasks.Where(t => t.Id != id)]); }

    /// Its time has simply come.
    public void RunNow(int id) => Change(id, t => t.State == ScheduledTask.States.Waiting ? t with { When = WhenKind.At, At = Now, NextLook = null } : t);

    private void Finish(int id, ScheduledTask.States state, string? result, bool tell)
    {
        if (Find(id) is not { IsOver: false } task) return;
        met.Remove(id);
        Change(id, t => t with { State = state, Result = result ?? t.Result, Ended = Now, NextLook = null, Before = null });   // what a window showed isn't kept longer than needed
        if (tell && result is not null) hands.Announce(result, task.Phone);
        KeepAwake();
    }

    /// Its own hold, so that Stay awake keeps doing just what the user chose there.
    private void KeepAwake()
    {
        bool isWanted = Tasks.Any(t => t is { KeepsAwake: true, IsOver: false });
        var (percent, isPluggedIn) = hands.Power();
        LetsSleep = !isPluggedIn && percent is { } p && p <= settings.Now.AwakeBattery ? "the battery is low" : null;
        hands.HoldAwake(isWanted && LetsSleep is null);
    }
    /// When Jarvis is closed.
    public void LetGo() => hands.HoldAwake(false);

    // MARK: Waiting

    /// Goes once through everything that waits. Called every other second.
    public async Task Step()
    {
        if (isStepping || Open.Count == 0) return;
        isStepping = true;
        try
        {
            KeepAwake();
            foreach (var task in Tasks.Where(t => t.State == ScheduledTask.States.Waiting && Editing != t.Id).ToList())
            {
                if (Find(task.Id) != task) continue;
                if (Now >= task.GiveUp) { Expire(task); continue; }
                if (task.When == WhenKind.Now || task.When == WhenKind.At && Now >= task.At) Begin(task.Id);
                else if (task.When == WhenKind.Condition)
                {
                    if (met.TryGetValue(task.Id, out var since) && Now - since < staleAfter) Begin(task.Id);
                    else if (met.ContainsKey(task.Id) || Now >= (task.NextLook ?? Now)) { await Look(task); if (met.ContainsKey(task.Id)) Begin(task.Id); }
                }
            }
        }
        finally { isStepping = false; }
    }

    private async Task Look(ScheduledTask task)
    {
        met.Remove(task.Id);
        var next = Now.AddMinutes(task.Every ?? 5);
        ConditionCheck.Finding? finding = null;
        string? problem = null;
        if (hands.IsLocked()) (problem, next) = ("The PC is locked.", Now.AddSeconds(15));   // unlocking it is what the user would do
        else
            try
            {
                var sight = ConditionCheck.Shortened(await hands.Look(task.Place), ConditionCheck.TextLimit);
                finding = ConditionCheck.Read(await hands.Ask(ConditionCheck.Question(task, sight, Now), ConditionCheck.Instructions), sight);
                if (finding is null) problem = "Claude gave no clear answer.";
            }
            catch (ToolException e) { problem = e.Message; }
        // Changed, cancelled or opened for editing meanwhile: then this was about something else.
        if (Find(task.Id) != task || Editing == task.Id) return;
        Change(task.Id, t => t with
        {
            LastLook = Now, NextLook = next, Seen = finding is { Seen.Length: > 0 } ? finding.Seen : problem is null ? t.Seen : null,
            Problem = problem ?? (finding?.Answer == ConditionCheck.Answers.Unsure ? $"Couldn't tell from {t.Place}." : null),
        });
        if (finding?.Answer == ConditionCheck.Answers.Met) met[task.Id] = Now;
    }

    private void Expire(ScheduledTask task)
    {
        // Not having been able to look isn't the same as it not having happened.
        var why = task.When != WhenKind.Condition ? "your PC wasn't ready in time" : task.Problem is { } problem ? $"I couldn't check ({problem.TrimEnd('.')})" : $"it hadn't happened by {ScheduledTask.Clock(task.GiveUp, Now)}";
        Finish(task.Id, ScheduledTask.States.Expired, $"I skipped “{task.Brief}”: {why}.", tell: true);
    }

    // MARK: Doing it

    /// The user has agreed to all of it already, so nothing is asked now. It only waits until they take their hands off the mouse and keyboard for a moment.
    private void Begin(int id)
    {
        if (acting is not null || hands.IsLocked() || !hands.IsFree() || hands.IsUserBusy() || Editing == id || Find(id) is not { State: ScheduledTask.States.Waiting } task) return;
        _ = Act(task);
    }

    public static string Note(ScheduledTask task)
    {
        var text = $"[The user scheduled this earlier, and now is the time: {(task.When switch { WhenKind.Condition => $"\"{task.Condition}\" has just been checked and is true.", WhenKind.Now => "they have just started it.", _ => "it is the set time." })} Do it now, once. They have agreed to it and want no more questions, and may not be at the PC. ";
        if (task.Message is { } m)
            text += $"They agreed to one message being sent without being asked again: exactly \"{m.Text}\", in {m.App}, "
                + (m.IsForNewChat ? "in a new, empty chat. Open one with ctrl+n, and look to check that it is empty." : $"to \"{m.Chat}\". Look first: if that chat is open already, stay in it. Otherwise open it by clicking its name in the list, never by typing a name and pressing enter, and look again to check its name.")
                + " Then type exactly those words without a line break, then call confirm_action with the one step press_keys enter. If it says that something doesn't match, put that right and try again. If the app shows that it can't take a message now, don't send. ";
        return text + $"Do only what they agreed to. If you couldn't do it, begin your reply with \"{NotDone}\" and say why in one sentence.]";
    }

    private async Task Act(ScheduledTask task)
    {
        acting = (task.Id, false, false);
        met.Remove(task.Id);
        Change(task.Id, t => t with { State = ScheduledTask.States.Acting, Problem = null });
        (ScheduledTask.States State, string? Reply) outcome;
        try { outcome = await hands.Perform(task, Note(task)); }
        catch (Exception e) { outcome = (ScheduledTask.States.Failed, $"Something went wrong ({e.GetType().Name})."); }
        acting = null;
        // The reply is in the bar already, so it is only announced to a phone.
        Finish(task.Id, outcome is { State: ScheduledTask.States.Done, Reply: { } r } && r.StartsWith(NotDone, StringComparison.OrdinalIgnoreCase) ? ScheduledTask.States.Failed : outcome.State, outcome.Reply, tell: task.Phone is not null && outcome.State != ScheduledTask.States.Stopped);
    }

    // MARK: What was agreed to beforehand

    private ScheduledTask? Current => acting is { } now ? Find(now.Id) : null;

    public static bool IsApp(string app, string wanted)
    {
        static string Bare(string s) => new([.. (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s).ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        string a = Bare(app), w = Bare(wanted);
        return a.Length > 0 && w.Length > 0 && (a == w || a.Contains(w, StringComparison.Ordinal) || w.Contains(a, StringComparison.Ordinal) && a.Length >= 4 || a is "msteams" && w.Contains("teams", StringComparison.Ordinal) || a is "olk" && w.Contains("outlook", StringComparison.Ordinal));
    }

    /// Whether something that sends, buys or deletes was agreed to with the task. Null: yes, otherwise why not. Never asks the user, who may not be there.
    /// `what`: what Claude says it is, `steps`: what it really is. `field`: what is in the box that has the keyboard, null if that can't be read. `names`: the title of the window in front and of the page in it.
    public async Task<string?> Refusal(string what, IReadOnlyList<(string Name, JsonObject Arguments)> steps, string described, string? app, string? field, IReadOnlyList<string> names)
    {
        if (acting is not { } now || Current is not { } task) return "Not done: this task is over.";
        if (task.Message is { } message && app is not null && IsApp(app, message.App))
        {
            // The one message is looked up here, word for word, and not left to what Claude says it is.
            if (steps.Count != 1 || steps[0].Name != "press_keys" || !IsReturn(steps[0].Arguments)) return "Not done: for the message, call confirm_action with exactly one step, press_keys enter, once the words are in the field.";
            if (now.IsSent) return "Not done: that message has been sent already, and it was agreed to once.";
            if (field is null) return "Not done: the message field couldn't be read. Click into it, type the words and try again.";
            if (field.Trim() != message.Text.Trim()) return "Not done: the field doesn't have exactly the agreed words in it. Empty it, type them and try again.";
            bool isThere = message.IsForNewChat ? now.HasNewChat : names.Any(n => Names(n, message.Chat));
            if (!isThere) return message.IsForNewChat ? "Not done: it isn't sure that the open chat is an empty one. Open a new chat with ctrl+n, type the words and try again." : $"Not done: the open chat isn't surely “{message.Chat}”. Open that one first. If its name isn't in the window's title, it can't be checked: then reply that it wasn't done and why.";
            acting = (now.Id, true, now.HasNewChat);
            return null;
        }
        var agreed = task.Message is null ? task.Action : $"{task.Action} (One message is sent by other means. No other message was agreed to.)";
        if (task.When == WhenKind.Condition) agreed = $"When {task.Condition}: {agreed}";
        string reply;
        try { reply = await hands.Ask(ConditionCheck.CoverQuestion(agreed, $"{what}\nWhat it does on the PC: {described}\nWindow in front: {string.Join(", ", names.Prepend(app ?? "none"))}"), ConditionCheck.CoverRules); }
        catch (ToolException) { reply = ""; }
        if (ConditionCheck.IsYes(reply) && acting?.Id == now.Id) return null;
        return "Not done: the user didn't agree to this when they scheduled the task, and may not be there to be asked. Leave it out, and say so in your reply.";
    }

    /// Whether a title names this chat, as whole words: "Sam" isn't "Samantha".
    internal static bool Names(string title, string chat) =>
        chat.Trim() is { Length: > 0 } wanted && System.Text.RegularExpressions.Regex.IsMatch(title, $@"(?<![\p{{L}}\p{{N}}]){System.Text.RegularExpressions.Regex.Escape(wanted)}(?![\p{{L}}\p{{N}}])", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static bool IsReturn(JsonObject a) { try { return KeyCombo.Parse(a.Text("keys") ?? "").Name is "enter" or "return"; } catch (ToolException) { return false; } }

    /// While a task has a message to send, Return in that app may send whatever is in the field, such as the name of a chat that was meant for its search. So it takes the approval above.
    public string? Refuses(string name, JsonObject a, string? app)
    {
        if (acting is not { } now || Current?.Message is not { } message || app is null || !IsApp(app, message.App)) return null;
        if (now.IsSent && name is "type_text" or "ui_set_value") return "Not done: the user agreed to the message word for word, so nothing may be added to it or sent after it.";
        if (name == "type_text" && a.Text("text")?.TrimEnd().Contains('\n') == true) return "Not done: a line break may send what is in the field. Type exactly the agreed words, without one.";
        if (name == "press_keys" && IsReturn(a)) return $"Not done: in {message.App} nothing may be sent before confirm_action has approved it, and Return could send what is in the field. To open a chat, click its name in the list instead.";
        return null;
    }

    /// What was just done in the app of the message: a new chat is only surely new as long as nothing else was opened in it.
    public void Did(string name, JsonObject a, string? app)
    {
        if (acting is not { } now || Current?.Message is not { IsForNewChat: true } message || app is null || !IsApp(app, message.App)) return;
        if (name is "press_keys")
        {
            string keys; try { keys = KeyCombo.Parse(a.Text("keys") ?? "").ToString(); } catch (ToolException) { return; }
            acting = now with { HasNewChat = keys is "Ctrl+N" or "Ctrl+Shift+O" || now.HasNewChat && keys is "Ctrl+A" or "Backspace" or "Delete" };
        }
        else if (name is "click" or "ui_press" or "open_app" or "browser_navigate" or "browser_switch_tab") acting = now with { HasNewChat = false };
    }

    // MARK: From Claude

    /// Asks the user. `question` has all of it.
    public Func<string, CancellationToken, Task<bool>> Confirm { get; set; } = (_, _) => Task.FromResult(false);
    /// The phone the request comes from, if one does.
    public Func<string?> Phone { get; set; } = () => null;

    internal ToolResult Declined(string nothing)
    {
        // Asked the same thing over and over, nobody gets out of it.
        declined.RemoveAll(d => Now - d >= TimeSpan.FromMinutes(3));
        declined.Add(Now);
        return ToolResult.Error(declined.Count >= 3 ? $"{nothing}, for the third time. Don't ask again. Tell the user so in one sentence, and that they can do it themselves in Jarvis's settings under Tasks."
            : $"{nothing}: the user didn't say yes. Only if their next message says what to change, call this again with that change; otherwise leave it.");
    }

    public async Task<ToolResult> Schedule(JsonObject a, CancellationToken pass)
    {
        if (IsActing) throw new ToolException("A scheduled task can't schedule others.");
        return await Agree(Read(a, null) with { Phone = Phone() }, pass);
    }

    private ScheduledTask Read(JsonObject a, ScheduledTask? old)
    {
        try { return TaskWords.Task(a, old, Now, Zone); }
        catch (MissingException m) { throw new ToolException($"Not scheduled yet. Ask the user with ask_user, in one question: \"{m.Question}\" Then call this again with everything, using only what they say or agree to."); }
    }

    private async Task<ToolResult> Agree(ScheduledTask wanted, CancellationToken pass)
    {
        var task = await Prepared(wanted);
        Gate.Check(pass);
        if (!await Confirm(task.ReadBack(Now) + "\n\nSet it up?", pass)) { Gate.Check(pass); return Declined("Not scheduled"); }
        Gate.Check(pass);
        declined.Clear();
        return new($"Scheduled as number {Add(task).Id}. It shows in Jarvis's settings under Tasks. Tell the user in one short sentence that it is set, without repeating the details.");
    }

    public async Task<ToolResult> Manage(JsonObject a, CancellationToken pass)
    {
        var action = a.Text("action");
        if (action == "list")
        {
            var rows = Open.Select(t => $"Number {t.Id}, {t.State.ToString().ToLowerInvariant()}: {t.ReadBack(Now)}{(t.Seen is { } s ? $" Last seen: {s}." : "")}{(t.Problem is { } p ? $" Problem: {p}" : "")}{(t.NextLook is { } n ? $" Next look {ScheduledTask.Clock(n, Now)}." : "")}")
                .Concat(Tasks.Where(t => t.IsOver).TakeLast(5).Select(t => $"Number {t.Id}, over ({t.State.ToString().ToLowerInvariant()}): {t.Brief}. {t.Result}")).ToList();
            return new(rows.Count == 0 ? "Nothing is scheduled." : string.Join('\n', rows));
        }
        if (action is not ("change" or "cancel" or "run_now")) throw new ToolException("action has to be list, change, cancel or run_now.");
        if (IsActing) throw new ToolException("A scheduled task can't change others.");
        var task = (a.Whole("number") is { } id ? Open.FirstOrDefault(t => t.Id == id) : Open.Count == 1 ? Open[0] : null)
            ?? throw new ToolException(Open.Count == 0 ? "Nothing is waiting." : "Which one? Call it with list first, and ask the user if it isn't clear.");
        if (action == "cancel") { Cancel(task.Id); return new("Cancelled."); }
        if (action == "run_now") { RunNow(task.Id); return new("It starts as soon as you have replied and the user leaves the mouse and keyboard alone. Say so in a few words."); }
        Editing = task.Id;   // it mustn't begin while the user decides
        try { return await Agree(Read(a, task), pass); }
        finally { if (Editing == task.Id) Editing = null; }
    }
}
