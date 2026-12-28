using System.Globalization;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// Keeps the PC and its screen on for a while, because the user asked for it. Not with the lid closed: whether a laptop goes on then is up to the laptop.
public sealed class StayAwake(SettingsStore settings, Action<bool> hold, Func<(int? Percent, bool IsPluggedIn)> power, TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private DateTimeOffset until;
    public bool IsOn { get; private set; }
    /// Null: no limit.
    public TimeSpan? Left => !IsOn || until == DateTimeOffset.MaxValue ? null : until - clock.GetUtcNow() is { Ticks: > 0 } left ? left : TimeSpan.Zero;
    public event Action? Changed;
    /// It ended by itself, and why.
    public event Action<string>? Ended;

    /// `minutes` 0: no limit. While it is on already, this gives it a new time.
    public string Start(int minutes)
    {
        minutes = Math.Clamp(minutes, 0, TaskShortcut.LongestWait);
        if (IsLow) return $"Your battery is at {power().Percent} %, so I can't keep the PC awake. Plug it in, or choose a lower limit in the settings.";
        (IsOn, until) = (true, minutes == 0 ? DateTimeOffset.MaxValue : clock.GetUtcNow().AddMinutes(minutes));
        hold(true);
        Changed?.Invoke();
        return minutes == 0 ? "I'll keep your PC awake until you say stop." : $"I'll keep your PC awake for {Spans.Say(minutes)}.";
    }
    public string More(int minutes)
    {
        if (!IsOn || until == DateTimeOffset.MaxValue) return IsOn ? "It has no time limit already." : Start(minutes);
        until = until.AddMinutes(minutes);
        Changed?.Invoke();
        return $"{Spans.Say(minutes)} more, until {TimeZoneInfo.ConvertTime(until, clock.LocalTimeZone):HH:mm}.";
    }
    public string Stop()
    {
        if (!IsOn) return "Your PC sleeps as usual.";
        End();
        return "Okay, your PC may sleep as usual again.";
    }
    private void End() { IsOn = false; hold(false); Changed?.Invoke(); }

    private bool IsLow => power() is { IsPluggedIn: false, Percent: { } p } && p <= settings.Now.AwakeBattery;

    /// Called now and then.
    public void Look()
    {
        if (!IsOn) return;
        if (IsLow) { End(); Ended?.Invoke($"Your battery is at {power().Percent} %, so I let your PC sleep as usual again."); }
        else if (Left == TimeSpan.Zero) End();   // as agreed, so nothing is said
        else Changed?.Invoke();
    }

    /// "Awake 1:59", for the bar.
    public string Label => !IsOn ? "" : Left is { } left ? $"Awake {(int)Math.Ceiling(left.TotalMinutes) / 60}:{(int)Math.Ceiling(left.TotalMinutes) % 60:00}" : "Awake";
}

/// "Keep my PC awake for two hours", in English or Chinese. Only whole requests of that kind, so "keep it awake until the download is done" goes to Claude.
public sealed record StayAwakeRequest(StayAwakeRequest.Kinds Kind, int? Minutes, bool HasNoLimit)
{
    public enum Kinds { On, More, Off, Lid }

    private const string Number = @"(?:\d+(?:\.\d+)?|an?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty|thirty|forty-five|forty five|forty|fifty|sixty|ninety|half an|half a|a couple of|a few)";
    private const string Hanzi = @"(?:\d+(?:\.\d+)?|半|[一二两三四五六七八九十]+)";
    private const string Length = $@"(?:\s*\b(?:for|by)(?: the next| another)?)?\s*(?:\b(?:another )?{Number}(?: and a half)? ?(?:more )?(?:hours?|hrs?|h|minutes?|mins?|days?)\b(?: and a half)?(?: (?:and )?{Number} (?:minutes?|mins?))?)|(?:{Hanzi}个?半?(?:小时|钟头|分钟|天)(?:半|{Hanzi}分钟?)?)";
    private const string Pc = @"(?:(?:my|the|this) )?(?:pc|computer|laptop|notebook|screen|display|mac(?:book)?)";
    private static readonly (Kinds Kind, Regex Says)[] kinds = new (Kinds, string)[]
    {
        (Kinds.Off, $"stop keeping {Pc} awake|(?:turn|switch) off stay awake|(?:turn|switch) stay awake off|(?:let|allow) {Pc} (?:go to )?sleep(?: again| normally)?|you can (?:let {Pc} )?sleep now|(?:停止|取消|关闭|关掉|不用|不要再)(?:让(?:电脑|屏幕))?(?:保持)?(?:唤醒|常亮|清醒)(?:模式)?了?|(?:可以)?让电脑(?:正常)?(?:睡眠|休眠|睡觉)(?:了|吧)?"),
        (Kinds.Lid, "(?:turn|switch) on away mode|(?:turn|switch) away mode on|(?:打开|开启)离开模式"),
        (Kinds.More, $"(?:stay|keep (?:{Pc}|it)) awake (?:a bit |a little )?(?:longer|more)|add(?: more)? to stay awake|(?:再)?(?:多|延长)(?:保持)?唤醒"),
        (Kinds.On, $"(?:keep|leave) {Pc} (?:awake|on|from sleeping|from locking)|keep it awake|stay awake|(?:turn|switch) on stay awake|(?:turn|switch) stay awake on|(?:don't|do not|never) let {Pc} (?:sleep|go to sleep|fall asleep|lock)|(?:stop|prevent) {Pc} (?:from )?(?:sleeping|locking|going to sleep)|(?:请)?(?:让|把)?(?:我的)?(?:电脑|屏幕|它)?(?:保持)(?:唤醒|常亮|清醒|开着|亮着)|(?:请)?(?:别|不要)让(?:我的)?(?:电脑|屏幕|它)(?:睡眠|休眠|睡着|锁屏|锁定|熄灭)|(?:打开|开启)(?:保持唤醒|防休眠)(?:模式)?"),
    }.Select(k => (k.Item1, new Regex($"^(?:{k.Item2})$", RegexOptions.CultureInvariant))).ToArray();

    public static StayAwakeRequest? Parse(string text)
    {
        var s = Routines.Core(text).ToLowerInvariant().Replace('’', '\'').Trim(' ', '.', '!', '?', '。', '！', '？', '\n', '\t');
        if (s.Length is 0 or >= 120) return null;
        bool Take(string pattern) { var m = Regex.Match(s, pattern); if (!m.Success) return false; s = s[..m.Index] + " " + s[(m.Index + m.Length)..]; return true; }
        bool withLid = Take(@"[\s,]*(?:even )?(?:with|when|while|if) (?:the |my |i )?(?:lid(?: is)? (?:closed|shut|down)|close the lid)|[，,]?\s*(?:即使|就算)?(?:合上?盖子?|盖上盖子|合盖)(?:的时候|时|后|也)*");
        bool noLimit = Take(@"[\s,]*(?:with(?:out| no) (?:a |any )?(?:time )?limit|indefinitely|forever|until i (?:say stop|turn it off))|[，,]?\s*(?:不限时间?|一直)");
        int? minutes = null;
        if (Regex.Match(s, Length) is { Success: true } span)
        {
            minutes = MinutesIn(span.Value);
            if (minutes is not (>= 1 and <= TaskShortcut.LongestWait)) return null;
            s = s[..span.Index] + " " + s[(span.Index + span.Length)..];
        }
        bool isChinese = s.Any(c => c is >= '\u4e00' and <= '\u9fff');
        s = Regex.Replace(s, @"[\s,，]+", isChinese ? "" : " ").Trim();
        if (kinds.FirstOrDefault(k => k.Says.IsMatch(s)) is not { Says: not null } found) return null;
        var kind = found.Kind == Kinds.On && withLid ? Kinds.Lid : found.Kind;
        return new(kind, kind == Kinds.More ? minutes ?? 30 : minutes, noLimit);
    }

    internal static int? MinutesIn(string text)
    {
        double total = 0;
        bool isFound = false;
        foreach (Match m in Regex.Matches(text, $@"({Number})( and a half)? ?(?:more )?(hours?|hrs?|h|minutes?|mins?|days?)\b( and a half)?|({Hanzi})(个?半)?个?(小时|钟头|分钟?|天)(半)?"))
        {
            string? Part(int n) => m.Groups[n].Success ? m.Groups[n].Value : null;
            if ((Part(1) is { } w ? English(w) : Part(5) is { } c ? Chinese(c) : null) is not { } count || (Part(3) ?? Part(7)) is not { } unit) return null;
            double half = Part(2) is not null || Part(4) is not null || Part(6)?.Contains('半') == true || Part(8) is not null ? 0.5 : 0;
            total += (count + half) * (unit.StartsWith('h') || unit is "小时" or "钟头" ? 60 : unit.StartsWith('d') || unit == "天" ? 1440 : 1);
            isFound = true;
        }
        return isFound ? (int)Math.Round(total) : null;
    }

    private static double? English(string word) => double.TryParse(word, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) ? n : word switch
    {
        "a" or "an" or "one" => 1, "two" or "a couple of" => 2, "three" or "a few" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10, "eleven" => 11, "twelve" => 12, "fifteen" => 15,
        "twenty" => 20, "thirty" => 30, "forty" => 40, "forty-five" or "forty five" => 45, "fifty" => 50, "sixty" => 60, "ninety" => 90, "half an" or "half a" => 0.5, _ => null,
    };
    private static double? Chinese(string word)
    {
        if (double.TryParse(word, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)) return n;
        if (word == "半") return 0.5;
        static int One(string s) => s.Length == 0 ? -1 : s == "两" ? 2 : "一二三四五六七八九".IndexOf(s[0]) + 1;
        var parts = word.Split('十');
        if (parts.Length == 1) return parts[0].Length == 1 ? One(parts[0]) : null;
        return parts.Length > 2 || parts[0].Length > 1 || parts[1].Length > 1 ? null : (parts[0].Length == 0 ? 1 : One(parts[0])) * 10 + (parts[1].Length == 0 ? 0 : One(parts[1]));
    }
}
