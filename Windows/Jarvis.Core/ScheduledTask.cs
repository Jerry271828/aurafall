using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Jarvis.Core;

/// "When the download is there, open it. Check every 5 minutes, give up after 2 hours." Done once.
public sealed record ScheduledTask
{
    public enum States { Waiting, Acting, Done, Expired, Failed, Stopped }

    public int Id { get; init; }
    public WhenKind When { get; init; }
    public DateTimeOffset? At { get; init; }
    public string Condition { get; init; } = "";
    /// Where to look: the name of an app, or a folder.
    public string Place { get; init; } = "";
    /// Minutes between looks.
    public int? Every { get; init; }
    /// What to do, in the user's words.
    public string Action { get; init; } = "";
    public DateTimeOffset GiveUp { get; init; }
    public TaskMessage? Message { get; init; }
    public bool KeepsAwake { get; init; } = true;
    /// The phone it came from, if it did.
    public string? Phone { get; init; }
    /// The shortcut it was started from, if any.
    public Guid? Shortcut { get; init; }

    public States State { get; init; }
    public DateTimeOffset Made { get; init; }
    /// What there was to see when the task was made: without it, "has reset" can't be told from "was never used".
    public string? Before { get; init; }
    public DateTimeOffset? NextLook { get; init; }
    public DateTimeOffset? LastLook { get; init; }
    /// What the last look showed, or why it couldn't look.
    public string? Seen { get; init; }
    public string? Problem { get; init; }
    public string? Result { get; init; }
    public DateTimeOffset? Ended { get; init; }

    [JsonIgnore] public bool IsOver => State is not (States.Waiting or States.Acting);
    [JsonIgnore] public string Brief => Action.Length > 60 ? Action[..60].TrimEnd() + "…" : Action;

    /// Why this can't be started, or null. Asking and the settings go by the same rules.
    public string? Trouble(DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(Action)) return "Say what to do.";
        if (Action.Length > TaskShortcut.LongestText || Condition.Length > TaskShortcut.LongestText) return "That is too long.";
        if (When == WhenKind.Condition)
        {
            if (string.IsNullOrWhiteSpace(Condition)) return "Say when to do it.";
            if (Every is not (>= 1 and <= TaskShortcut.MostEvery)) return "Choose how often to check, from 1 minute to 12 hours.";
            if (string.IsNullOrWhiteSpace(Place)) return "Choose where to look.";
        }
        if (When == WhenKind.At)
        {
            if (At is not { } at) return "Choose a time.";
            if (at <= now) return "That time is over.";
            if (GiveUp <= at) return "Giving up has to come after the set time.";
        }
        if (GiveUp <= now) return "The time to give up is over.";
        if (GiveUp > now.AddMinutes(TaskShortcut.LongestWait + 1440)) return "That is more than a week away.";
        if (Message is { } m && (string.IsNullOrWhiteSpace(m.Text) || string.IsNullOrWhiteSpace(m.App) || string.IsNullOrWhiteSpace(m.Chat))) return "A message needs its words, the app and the chat.";
        return null;
    }

    // MARK: In words

    /// All of it, as the user reads it before saying yes.
    public string ReadBack(DateTimeOffset now)
    {
        List<string> parts = When switch
        {
            WhenKind.Condition => ["When: " + Condition, "Then: " + Action, $"Check: every {(Every == 1 ? "minute" : Spans.Say(Every ?? 0))} in {Place}", "Give up: " + Clock(GiveUp, now)],
            WhenKind.At => ["When: " + Clock(At ?? now, now), "Then: " + Action, "Give up: " + Clock(GiveUp, now)],
            _ => ["When: right away", "Then: " + Action],
        };
        parts.Add(Message is { } m ? $"Jarvis will send “{m.Text}” {(m.IsForNewChat ? "in a new chat" : $"to “{m.Chat}”")} in {m.App} without asking again" : "Jarvis won't ask again");
        if (KeepsAwake) parts.Add("Your PC stays awake until then");
        return string.Join(' ', parts.Select(p => ".!?。！？".Contains(p[^1]) ? p : p + "."));
    }

    /// "17:40", "tomorrow 09:00" or "Fri 1 Jan 09:00".
    public static string Clock(DateTimeOffset date, DateTimeOffset now)
    {
        date = date.ToOffset(now.Offset);
        var time = date.ToString("HH:mm", CultureInfo.InvariantCulture);
        return (date.Date - now.Date).Days switch { 0 => time, 1 => "tomorrow " + time, _ => date.ToString("ddd d MMM ", CultureInfo.InvariantCulture) + time };
    }

    /// "23:30" is the next time it is that late; `day` can be today, tomorrow, a weekday or 2026-12-31. Null if it isn't a time.
    public static DateTimeOffset? Date(string time, string? day, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (HourOf(time) is not { } t) return null;
        DateTimeOffset On(DateTime date) { var local = date.Date.AddHours(t.Hour).AddMinutes(t.Minute); return new(local, zone.GetUtcOffset(local)); }
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        day = day?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(day)) return On(today) > now ? On(today) : On(today.AddDays(1));
        if (day == "today") return On(today);
        if (day == "tomorrow") return On(today.AddDays(1));
        string[] names = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
        if (day.Length >= 3 && Array.FindIndex(names, n => n.StartsWith(day, StringComparison.Ordinal)) is >= 0 and var wanted)
        {
            var next = On(today.AddDays((wanted - (int)today.DayOfWeek + 7) % 7));
            return next > now ? next : On(next.Date.AddDays(7));
        }
        return DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? On(date) : null;
    }
    public static (int Hour, int Minute)? HourOf(string time)
    {
        var parts = time.Trim().Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int h) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m) && h < 24 && m < 60 ? (h, m) : null;
    }
}

/// Something the user has to be asked first.
internal sealed class MissingException(string question) : Exception { public string Question { get; } = question; }

/// Reads what Claude passed on about tasks and shortcuts.
internal static class TaskWords
{
    public static string? Words(this JsonObject a, string name) => a.Text(name)?.Trim() is { Length: > 0 } s ? s : null;

    public static int? Minutes(this JsonObject a, string name)
    {
        if (a[name] is null) return null;
        return a.Number(name) is > 0 and <= TaskShortcut.LongestWait and var n ? Math.Max(1, (int)Math.Round(n)) : throw new ToolException($"{name} has to be a number of minutes, up to a week.");
    }

    private const string Both = "How often should I check, and when should I give up? I suggest every 5 minutes, for 2 hours.";
    public static void NeedsSpans(int? every, bool hasEnd)
    {
        if (every is null && !hasEnd) throw new MissingException(Both);
        if (every is null) throw new MissingException("How often should I check? I suggest every 5 minutes.");
        if (!hasEnd) throw new MissingException("When should I give up? I suggest after 2 hours.");
    }

    public static string? Place(JsonObject a, string? old)
    {
        if (a.Words("page_url") is not null) throw new ToolException("On Windows Jarvis can't look into a page in the background. If the page can stay in front in its own browser window, use look_in with the browser's name; otherwise tell the user that this can't be done here.");
        var place = a.Words("look_in") ?? old;
        if (place?.ToLowerInvariant() is "chatgpt usage" or "gpt usage" or "codex usage") throw new ToolException("On Windows Jarvis can't see the usage limit of ChatGPT or Codex. Tell the user, and suggest a set time instead.");
        if (place is not null && PasswordApps.Has(place)) throw new ToolException(PasswordApps.Refusal);
        return place;
    }

    public static TaskMessage? Message(JsonObject a, TaskMessage? old)
    {
        if ((a.Words("message") ?? old?.Text) is not { } words) return null;
        // A new instruction without its message would send the old one.
        if (a.Words("then") is not null && a.Words("message") is null && old is not null) throw new ToolException("Give message, message_app and message_chat too, as they belong to then.");
        return new(words, a.Words("message_app") ?? old?.App ?? throw new ToolException("Give message_app and message_chat too. If you can't tell which chat, ask the user."), a.Words("message_chat") ?? old?.Chat ?? throw new ToolException("Give message_app and message_chat too. If you can't tell which chat, ask the user."));
    }

    /// Puts what Claude passed on over `old`, or makes a new one.
    public static ScheduledTask Task(JsonObject a, ScheduledTask? old, DateTimeOffset now, TimeZoneInfo zone)
    {
        var task = old ?? new ScheduledTask();
        bool isSet = old is not null;
        if (a.Words("at") is { } time)
        {
            var date = ScheduledTask.Date(time, a.Words("day"), now, zone) ?? throw new ToolException($"at has to be HH:MM, and day today, tomorrow, a weekday or YYYY-MM-DD. It is {ScheduledTask.Clock(now, now)} on {now:yyyy-MM-dd} now.");
            (task, isSet) = (task with { When = WhenKind.At, At = date, Condition = "" }, true);
        }
        else if (a.Minutes("in_minutes") is { } span) (task, isSet) = (task with { When = WhenKind.At, At = now.AddMinutes(span), Condition = "" }, true);
        else if (a.Words("condition") is { } condition) (task, isSet) = (task with { When = WhenKind.Condition, Condition = condition, At = null }, true);
        if (!isSet) throw new MissingException("When should I do it?");
        task = task with { Action = a.Words("then") ?? old?.Action ?? throw new MissingException("What should I do then?") };

        var every = a.Minutes("check_minutes") ?? old?.Every;
        var start = task.At ?? now;
        DateTimeOffset? end = a.Minutes("give_up_minutes") is { } minutes ? start.AddMinutes(minutes) : null;
        if (end is null && a.Words("give_up_at") is { } until) end = ScheduledTask.Date(until, null, start, zone) ?? throw new ToolException("give_up_at has to be HH:MM.");
        // A new time moves the end along; the user chose how long, not until when.
        if (end is null && old is { At: { } before } && task.At is { } at) end = at + (old.GiveUp - before);
        end ??= old?.GiveUp;
        if (task.When == WhenKind.Condition) NeedsSpans(every, end is not null);
        else if (end is null) throw new MissingException("If your PC isn't ready then, how long may I still try? I suggest 1 hour.");
        bool looks = task.When == WhenKind.Condition;
        var place = looks ? Place(a, old?.Place is { Length: > 0 } p ? p : null) ?? throw new ToolException("Give look_in: where the condition can be seen. If you don't know, ask the user.") : "";
        task = task with { Every = looks ? every : null, Place = place, GiveUp = end!.Value, Message = Message(a, old?.Message), KeepsAwake = a["keep_awake"] is null ? task.KeepsAwake : a.Flag("keep_awake") };
        return task.Trouble(now) is { } why ? throw new ToolException(why) : task;
    }

    public static TaskShortcut Shortcut(JsonObject a, TaskShortcut? old, int number)
    {
        var made = old ?? new TaskShortcut();
        WhenKind? when = old?.When;
        if (a.Flag("right_away")) when = WhenKind.Now;
        else if (a.Words("at") is { } time)
        {
            var (hour, minute) = ScheduledTask.HourOf(time) ?? throw new ToolException("at has to be HH:MM.");
            (when, made) = (WhenKind.At, made with { Hour = hour, Minute = minute });
        }
        else if (a.Words("condition") is { } condition) (when, made) = (WhenKind.Condition, made with { Condition = condition });
        if (when is not { } kind) throw new MissingException("When should it be done: right away, at a set time, or when something happens?");
        var action = a.Words("then") ?? old?.Action ?? throw new MissingException("What should I do then?");
        bool isSame = old?.When == kind;
        var every = a.Minutes("check_minutes") ?? (isSame ? old!.Every : null);
        var giveUp = a.Minutes("give_up_minutes") ?? (isSame ? old!.GiveUpMinutes : null);
        if (kind == WhenKind.Condition) NeedsSpans(every, giveUp is not null);
        else if (kind == WhenKind.At && giveUp is null) throw new MissingException("If your PC isn't ready then, how long may I still try? I suggest 1 hour.");
        var place = kind == WhenKind.Condition ? Place(a, isSame ? old!.Place : null) ?? throw new ToolException("Give look_in: where the condition can be seen. If you don't know, ask the user.") : "";
        made = (made with { Number = number, When = kind, Action = action, Every = every, GiveUpMinutes = giveUp, Place = place, Message = Message(a, old?.Message), KeepsAwake = a["keep_awake"] is null ? made.KeepsAwake : a.Flag("keep_awake") }).Tidied;
        return made.Problem() is { } why ? throw new ToolException(why) : made;
    }

    // MARK: How Claude reads them

    private static JsonObject P(string type, string description) => new() { ["type"] = type, ["description"] = description };
    private static JsonObject Shared() => new()
    {
        ["condition"] = P("string", "what has to be true, e.g. 'the download report.pdf is finished'. Complete, so it makes sense on its own"),
        ["then"] = P("string", "what to do, in one short sentence that is clear on its own later. With message, don't repeat its words or the chat here"),
        ["check_minutes"] = P("number", "how often to check a condition. Only what the user said or agreed to"),
        ["look_in"] = P("string", "where a condition can be seen: the name of an app that is open, or a folder's full path for files and downloads"),
        ["message"] = P("string", "if it is to send a message: its exact words, so it can be sent without asking again"),
        ["message_app"] = P("string", "the app the message is sent in"),
        ["message_chat"] = P("string", "the exact name of the chat or person as shown in that app. If the user means the open chat, read its name from the screen; for a new, empty one: New chat"),
        ["keep_awake"] = P("boolean", "false only if the user doesn't want the PC to stay awake until then"),
    };
    private static JsonObject With(JsonObject all, params (string Name, JsonObject What)[] more) { foreach (var (name, what) in more) all[name] = what; return all; }
    private static JsonObject Tool(string name, string description, JsonObject properties, string needed) => new()
    {
        ["name"] = name, ["description"] = description, ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray(needed) },
    };
    private static JsonObject Times() => With(Shared(),
        ("at", P("string", "a set time instead of a condition: HH:MM, 24 hours")), ("day", P("string", "with at, if not the next time it is that late: today, tomorrow, a weekday or YYYY-MM-DD")), ("in_minutes", P("number", "instead of at: this long from now")),
        ("give_up_minutes", P("number", "how long from now to go on, or with at how long after that time. Only what the user said or agreed to")), ("give_up_at", P("string", "instead of give_up_minutes: HH:MM")));

    public static JsonArray Tools() =>
    [
        Tool("schedule_task", "Do something later, once: at a set time, or when a condition is met (\"when X happens, do Y\", \"at 11 tonight\", \"check if …, and if so …\"). Don't wait or check yourself. If the user didn't say how often to check or when to give up, leave that out: you are told what to ask. The user reads all of it and has to say yes before it starts.", Times(), "then"),
        Tool("scheduled_tasks", "See, change or cancel what the user has scheduled: \"what are you waiting for?\", \"give it another hour\", \"cancel the download task\".", With(Times(),
            ("action", P("string", "list, change, cancel or run_now")), ("number", P("integer", "the task's number from list; not needed if there is only one"))), "action"),
        Tool("task_shortcuts", "The user's shortcuts: saved tasks under a number from 10 to 99, which they start by saying or typing just that number (you aren't needed for that). For \"make shortcut 27: when …, do …\", \"change shortcut 27 to check every 10 minutes\", \"move shortcut 27 to 31\", \"what is shortcut 27?\", \"delete shortcut 27\". Saving starts nothing. If something is missing, you are told what to ask. The user reads it and has to say yes before anything is saved, changed, moved or deleted.", With(Shared(),
            ("action", P("string", "save (a new one), change, move, delete, show, list or start")), ("number", P("integer", "its number. For save leave it out if the user gave none: a free one is suggested to them")), ("to", P("integer", "for move: the new number")),
            ("replace", P("boolean", "for save: true only if the user, told what that number holds, said to replace it")), ("right_away", P("boolean", "true if it is to be done as soon as it is started")), ("at", P("string", "a time of day, HH:MM, 24 hours: each start waits for the next such time, once")),
            ("give_up_minutes", P("number", "how long it may go on: for a condition from the start, for a set time after that time. Not for right away. Only what the user said or agreed to"))), "action"),
        Tool("stay_awake", "Keep the PC and its screen on for a while. It can't keep a laptop running with its lid closed.", new() { ["minutes"] = P("number", "for how long from now; 0 lets the PC sleep as usual again") }, "minutes"),
    ];
}
