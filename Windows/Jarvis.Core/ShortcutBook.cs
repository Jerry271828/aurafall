using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// The saved shortcuts, and what is done with them by asking. Starting one makes a scheduled task, so it is waited for and done like any other. They are part of the settings.
public sealed class ShortcutBook(SettingsStore settings, Scheduler scheduler)
{
    public IReadOnlyList<TaskShortcut> All => settings.Now.TaskShortcuts.All;
    public TaskShortcut? With(int number) => All.FirstOrDefault(s => s.Number == number);
    private static readonly int[] numbers = [.. Enumerable.Range(TaskShortcut.First, TaskShortcut.Last - TaskShortcut.First + 1)];

    /// The first free number after `near`, or from the lowest one.
    public int? Free(int? near = null)
    {
        var used = All.Select(s => s.Number).ToHashSet();
        return numbers.Where(n => n > (near ?? 0)).Concat(numbers).Where(n => !used.Contains(n)).Select(n => (int?)n).FirstOrDefault();
    }

    /// What is under that number, said so that the user can choose another one.
    private string? Taken(int number, Guid? other = null) => With(number) is { } there && there.Id != other ? $"{number} is taken by “{Brief(there)}”.{(Free(number) is { } free ? $" {free} is free." : "")}" : null;
    private static string Brief(TaskShortcut s) => s.Action.Length > 60 ? s.Action[..60] + "…" : s.Action;

    /// Saving is all it does: nothing starts. A number that is taken by another one is never written over.
    public void Save(TaskShortcut shortcut)
    {
        shortcut = shortcut.Tidied;
        if ((shortcut.Problem() ?? Taken(shortcut.Number, shortcut.Id)) is { } why) throw new ToolException(why);
        settings.Change(s => s with { TaskShortcuts = new([.. s.TaskShortcuts.All.Where(x => x.Id != shortcut.Id).Append(shortcut).OrderBy(x => x.Number)]) });
    }
    public void Remove(Guid id) => settings.Change(s => s with { TaskShortcuts = new([.. s.TaskShortcuts.All.Where(x => x.Id != id)]) });

    /// A task started from it that isn't over.
    public ScheduledTask? Started(TaskShortcut s) => scheduler.Open.FirstOrDefault(t => t.Shortcut == s.Id);

    /// The task one start makes. The time to give up counts from `now`, which is when the user said yes.
    private static ScheduledTask Task(TaskShortcut s, DateTimeOffset now, TimeZoneInfo zone)
    {
        var task = new ScheduledTask { When = s.When, Action = s.Action, Message = s.Message, KeepsAwake = s.KeepsAwake, Shortcut = s.Id, Made = now };
        var span = TimeSpan.FromMinutes(s.GiveUpMinutes ?? 0);
        if (s.When == WhenKind.Now) return task with { GiveUp = now + TaskShortcut.RightAwayLimit };
        if (s.When == WhenKind.Condition) return task with { Condition = s.Condition, Place = s.Place, Every = s.Every, GiveUp = now + span };
        var at = ScheduledTask.Date($"{s.Hour}:{s.Minute}", null, now, zone) ?? throw new ToolException("That isn't a time of day.");
        return task with { At = at, GiveUp = at + span };
    }

    /// The number alone was said or typed. One yes, then it waits and does it like any scheduled task, without asking again. Returns what to tell the user.
    public async Task<string> Start(int number, string? phone, CancellationToken pass)
    {
        if (With(number) is not { } shortcut) return $"There is no shortcut {number}.";
        if (Started(shortcut) is { } going) return $"Shortcut {number} is already {(going.State == ScheduledTask.States.Waiting ? "waiting" : "running")}.";
        ScheduledTask prepared;
        try { prepared = await scheduler.Prepared(Task(shortcut, scheduler.Now, scheduler.Zone)); }
        catch (ToolException e) { return $"Shortcut {number} didn't start: {e.Message}"; }
        Gate.Check(pass);
        if (!await scheduler.Confirm(shortcut.ReadBack(isStarting: true) + "\n\nStart it?", pass)) { Gate.Check(pass); return $"Okay, shortcut {number} isn't started."; }
        Gate.Check(pass);
        if (Started(shortcut) is not null) return $"Shortcut {number} has started already.";
        var now = scheduler.Now;
        ScheduledTask task;
        try { task = scheduler.Add(Task(shortcut, now, scheduler.Zone) with { Before = prepared.Before, NextLook = shortcut.When == WhenKind.Condition ? now : null, Phone = phone }); }
        catch (ToolException e) { return $"Shortcut {number} didn't start: {e.Message}"; }
        return task.When switch
        {
            WhenKind.Now => $"Starting shortcut {number}.",
            WhenKind.At => $"Okay, shortcut {number} is set for {ScheduledTask.Clock(task.At!.Value, now)}.",
            _ => $"Okay, shortcut {number} is waiting: I'll check every {(task.Every == 1 ? "minute" : Spans.Say(task.Every ?? 5))} until {ScheduledTask.Clock(task.GiveUp, now)}.",
        };
    }

    private static TaskShortcut Read(JsonObject a, TaskShortcut? old, int number)
    {
        try { return TaskWords.Shortcut(a, old, number); }
        catch (MissingException m) { throw new ToolException($"Not saved yet. Ask the user with ask_user, in one question: \"{m.Question}\" Then call this again with everything, using only what they say or agree to."); }
    }

    public async Task<ToolResult> Handle(JsonObject a, CancellationToken pass)
    {
        if (scheduler.IsActing) throw new ToolException("A scheduled task can't use shortcuts.");
        var number = a.Whole("number");
        TaskShortcut Existing() => With(number ?? throw new ToolException("Give number.")) ?? throw new ToolException(All.Count == 0 ? "There are no shortcuts." : $"There is no shortcut {number}. Used: {string.Join(", ", All.Select(s => s.Number))}.");
        string Going(TaskShortcut s) => Started(s) is { } t ? $" A task started from it is {(t.State == ScheduledTask.States.Waiting ? "waiting" : "running")}." : "";
        async Task<bool> Asks(string question) { bool isYes = await scheduler.Confirm(question, pass); Gate.Check(pass); return isYes; }
        const string nothing = "Nothing changed";
        switch (a.Text("action"))
        {
            case "list": return new(All.Count == 0 ? "There are no shortcuts." : string.Join('\n', All.Select(s => s.ReadBack() + Going(s))));
            case "show": return new(Existing().ReadBack() + Going(Existing()));
            case "start": return new(await Start(Existing().Number, scheduler.Phone(), pass) + " Tell the user this in one short sentence.");
            case "save":
            {
                int n = number ?? Free() ?? throw new ToolException("All numbers from 10 to 99 are used. Tell the user.");
                var made = Read(a, null, n);
                var there = With(n);
                if (there is not null && !a.Flag("replace")) throw new ToolException($"Nothing is saved: {Taken(n)} Tell the user what is there, and ask with ask_user whether to use {Free(n)?.ToString() ?? "another number"} instead, or to replace it. Then call this again.");
                if (!await Asks(made.ReadBack() + (there is null ? "" : $" It replaces “{Brief(there)}”.") + "\n\nSave it?")) return scheduler.Declined(nothing);
                if (there is not null) Remove(there.Id);
                Save(made);
                return new($"Saved as shortcut {n}. Saving starts nothing; saying or typing {n} starts it. Tell the user in one short sentence.");
            }
            case "change":
            {
                var old = Existing();
                var changed = Read(a, old, old.Number);
                if (changed == old) return new("That is how it is already. Nothing changed.");
                if (!await Asks(changed.ReadBack() + "\n\nSave it?")) return scheduler.Declined(nothing);
                Save(changed);
                return new("Saved." + (Started(old) is null ? "" : " A task started from it earlier keeps the version they confirmed then; tell them that the change counts from the next start.") + " Tell the user in one short sentence.");
            }
            case "move":
            {
                var old = Existing();
                if (a.Whole("to") is not (>= TaskShortcut.First and <= TaskShortcut.Last and var to)) throw new ToolException("to has to be the new number, from 10 to 99.");
                if (to == old.Number) return new($"It is number {to} already.");
                if (Taken(to) is { } taken) throw new ToolException($"Not moved: {taken} Tell the user, and suggest the free one.");
                var moved = old with { Number = to };
                if (!await Asks($"Shortcut {old.Number} becomes shortcut {to}. {moved.ReadBack()}\n\nSave it?")) return scheduler.Declined(nothing);
                Save(moved);
                return new($"Moved to {to}. Tell the user in one short sentence.");
            }
            case "delete":
            {
                var old = Existing();
                if (!await Asks($"Delete shortcut {old.Number}: “{Brief(old)}”?")) return scheduler.Declined(nothing);
                bool goesOn = Started(old) is not null;
                Remove(old.Id);
                return new("Deleted." + (goesOn ? " A task started from it earlier goes on; it can be cancelled with scheduled_tasks." : "") + " Tell the user in one short sentence.");
            }
            default: throw new ToolException("action has to be save, change, move, delete, show, list or start.");
        }
    }
}
