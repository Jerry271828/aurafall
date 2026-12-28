using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// A message the user has agreed to beforehand, so nobody has to say yes when it is sent. Only these words, only there, only once.
public sealed record TaskMessage(string Text, string App, string Chat)
{
    /// Every new chat is called that, so there it counts that nothing has been said in it.
    [JsonIgnore] public bool IsForNewChat => Chat.Trim().ToLowerInvariant() is "new chat" or "a new chat" or "new conversation" or "a new conversation" or "新聊天" or "新对话" or "新的聊天" or "新的对话";
}

public enum WhenKind { Now, At, Condition }

/// A task saved under a number from 10 to 99. Saying or typing the number starts it, after one yes, as a scheduled task like any other. Saving one starts nothing.
public sealed partial record TaskShortcut
{
    /// Stays the same when the number changes.
    public Guid Id { get; init; } = Guid.NewGuid();
    public int Number { get; init; }
    public WhenKind When { get; init; }
    /// For At: the next time it is that late, once for each start.
    public int Hour { get; init; }
    public int Minute { get; init; }
    public string Condition { get; init; } = "";
    /// What to do, in the user's words.
    public string Action { get; init; } = "";
    /// Minutes between looks, only for a condition.
    public int? Every { get; init; }
    /// How long it may go on: for a condition from the yes, for a set time after that time. Nothing for right away.
    public int? GiveUpMinutes { get; init; }
    /// Where to look: an app, or a folder.
    public string Place { get; init; } = "";
    public TaskMessage? Message { get; init; }
    public bool KeepsAwake { get; init; } = true;

    public const int First = 10, Last = 99;
    /// Right away still waits for a PC that is free and unlocked, but not for long.
    public static readonly TimeSpan RightAwayLimit = TimeSpan.FromMinutes(15);

    /// Without what doesn't belong to its kind of When.
    [JsonIgnore] public TaskShortcut Tidied
    {
        get
        {
            var tidy = this with { Action = Action.Trim(), Condition = When == WhenKind.Condition ? Condition.Trim() : "" };
            if (When != WhenKind.Condition) tidy = tidy with { Every = null, Place = "" };
            if (When != WhenKind.At) tidy = tidy with { Hour = 0, Minute = 0 };
            return When == WhenKind.Now ? tidy with { GiveUpMinutes = null } : tidy;
        }
    }

    public const int LongestText = 1000, LongestWait = 7 * 1440, MostEvery = 720;

    /// Why this can't be saved, or null. Asking and the settings go by the same rules.
    public string? Problem()
    {
        if (Number is < First or > Last) return "A shortcut's number is from 10 to 99.";
        if (string.IsNullOrWhiteSpace(Action)) return "Say what to do.";
        if (Action.Length > LongestText || Condition.Length > LongestText || Place.Length > LongestText) return "That is too long.";
        if (When == WhenKind.At && (Hour is < 0 or > 23 || Minute is < 0 or > 59)) return "That isn't a time of day.";
        if (When == WhenKind.At && GiveUpMinutes is null) return "Choose how long it may still try.";
        if (When == WhenKind.Condition)
        {
            if (string.IsNullOrWhiteSpace(Condition)) return "Say when to do it.";
            if (Every is not (>= 1 and <= MostEvery)) return "Choose how often to check, from 1 minute to 12 hours.";
            if (string.IsNullOrWhiteSpace(Place)) return "Choose where to look.";
            if (GiveUpMinutes is null) return "Choose when to give up.";
        }
        if (GiveUpMinutes is < 1 or > LongestWait) return "Giving up has to be from 1 minute to a week.";
        if (Message is { } m && (string.IsNullOrWhiteSpace(m.Text) || string.IsNullOrWhiteSpace(m.App) || string.IsNullOrWhiteSpace(m.Chat) || m.Text.Length > 4000 || m.App.Length > 200 || m.Chat.Length > 200)) return "A message needs its words, the app and the chat.";
        return null;
    }

    // MARK: In words

    /// All of it, as the user reads it before saying yes to saving it, or to starting it then.
    public string ReadBack(bool isStarting = false)
    {
        var span = GiveUpMinutes is { } g ? Spans.Say(g) : "";
        List<string> parts = [$"Shortcut {Number}"];
        parts.AddRange(When switch
        {
            WhenKind.Now => ["When: right away", "Then: " + Action],
            WhenKind.At => [$"When: at {Hour:00}:{Minute:00}, the next time it comes", "Then: " + Action, $"Give up: {span} after that"],
            _ => ["When: " + Condition, "Then: " + Action, $"Check: every {(Every == 1 ? "minute" : Spans.Say(Every ?? 0))} in {Place}", "Give up: after " + span],
        });
        if (Message is { } m)
        {
            var chat = m.IsForNewChat ? "in a new chat" : $"to “{m.Chat}”";
            parts.Add(isStarting ? $"Jarvis will send “{m.Text}” {chat} in {m.App} without asking again" : $"It sends “{m.Text}” {chat} in {m.App}");
        }
        else if (isStarting) parts.Add("Jarvis won't ask again");
        if (KeepsAwake && When != WhenKind.Now) parts.Add("Your PC stays awake until then");
        return string.Join(' ', parts.Select(p => ".!?。！？".Contains(p[^1]) ? p : p + "."));
    }

    // MARK: The number alone

    [GeneratedRegex(@"\d[.,:]\d")] private static partial Regex Fraction();
    private static readonly string[] ones = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];
    private static readonly string[] teens = ["ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// The shortcut's number, if it is all that was said or typed: "27", "shortcut 27 please", "twenty-seven", "two seven", "二十七", "快捷任务二十七号".
    /// "Set the volume to 27" isn't one, nor is a number outside 10 to 99.
    public static int? NumberIn(string text)
    {
        text = text.Normalize(System.Text.NormalizationForm.FormKC);
        if (Fraction().IsMatch(text)) return null;   // 2.7 or 2:30
        var number = text.Any(c => c is >= '\u4e00' and <= '\u9fff' or '〇') ? Chinese(text) : English(text);
        return number is >= First and <= Last ? number : null;
    }

    private static int? English(string text)
    {
        var words = new string([.. text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 0 && words[0] is "ok" or "okay" or "please" or "hey" or "um" or "uh" or "so" or "jarvis") words.RemoveAt(0);
        while (words.Count > 0 && (words[^1] is "please" or "now" or "thanks" || words.Count > 1 && words[^2] == "thank" && words[^1] == "you"))
            words.RemoveRange(words.Count - (words[^1] == "you" ? 2 : 1), words[^1] == "you" ? 2 : 1);
        if (words.Count > 1 && words[0] is "start" or "run" or "do" && words[1] == "shortcut") words.RemoveAt(0);
        if (words.Count > 0 && words[0] == "shortcut") words.RemoveAt(0);
        if (words.Count > 0 && words[0] == "number") words.RemoveAt(0);
        static int? Digit(string w) => Array.IndexOf(ones, w) is >= 0 and var i ? i : w.Length == 1 && w[0] is >= '0' and <= '9' ? w[0] - '0' : null;
        if (words.Count == 1)
        {
            if (words[0].All(char.IsAsciiDigit)) return words[0].Length == 2 ? int.Parse(words[0]) : null;
            if (Array.IndexOf(teens, words[0]) is >= 0 and var t) return 10 + t;
            return Array.IndexOf(tens, words[0]) is >= 2 and var ten ? ten * 10 : null;
        }
        if (words.Count != 2) return null;
        if (Array.IndexOf(tens, words[0]) is >= 2 and var a && Array.IndexOf(ones, words[1]) is > 0 and var b) return a * 10 + b;   // twenty seven
        return Digit(words[0]) is > 0 and var x && Digit(words[1]) is { } y ? x * 10 + y : null;   // two seven
    }

    private static int? Chinese(string text)
    {
        var rest = new string([.. text.Where(char.IsLetterOrDigit)]);
        void Drop(params string[] starts) { if (starts.FirstOrDefault(rest.StartsWith) is { } found) rest = rest[found.Length..]; }
        Drop("请", "麻烦");
        foreach (var end in new[] { "谢谢", "吧", "啊", "呀" }) if (rest.EndsWith(end)) rest = rest[..^end.Length];
        string[] names = ["快捷任务", "快捷方式", "快捷指令", "快捷", "捷径"];
        if (new[] { "运行", "开始", "执行", "启动" }.FirstOrDefault(rest.StartsWith) is { } verb && names.Any(rest[verb.Length..].StartsWith)) rest = rest[verb.Length..];
        Drop(names);
        Drop("第");
        if (rest.EndsWith('号')) rest = rest[..^1];
        if (rest.Length == 2 && rest.All(char.IsAsciiDigit)) return int.Parse(rest);
        static int One(char c) => c is '〇' or '零' ? 0 : c == '两' ? 2 : "一二三四五六七八九".IndexOf(c) is >= 0 and var i ? i + 1 : -1;
        static int Base(char c) => c switch { '廿' => 20, '卅' => 30, _ => 0 };
        return rest.Length switch
        {
            1 => rest[0] == '十' ? 10 : Base(rest[0]) is > 0 and var b ? b : null,
            2 when rest[0] == '十' && One(rest[1]) > 0 => 10 + One(rest[1]),        // 十四
            2 when One(rest[0]) > 1 && rest[1] == '十' => One(rest[0]) * 10,        // 四十
            2 when Base(rest[0]) > 0 && One(rest[1]) > 0 => Base(rest[0]) + One(rest[1]),   // 廿七
            2 when One(rest[0]) > 0 && One(rest[1]) >= 0 => One(rest[0]) * 10 + One(rest[1]),   // 二七
            3 when One(rest[0]) > 1 && rest[1] == '十' && One(rest[2]) > 0 => One(rest[0]) * 10 + One(rest[2]),   // 二十七
            _ => null,
        };
    }
}
