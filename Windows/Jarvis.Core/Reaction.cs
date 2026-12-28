using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// What the user's words say about something that was just done: praise, "no", a correction. Rules only, for clear phrases in English and Chinese, the same as on the Mac.
/// Missing one is better than seeing one that isn't there, so anything doubtful is null or `Unclear`.
public sealed record Reaction(Reaction.Kinds Kind, Reaction.Targets Target, double Sure, string? Meant = null, bool IsWhole = true)
{
    public enum Kinds { Praise, Wrong, Correction, Undone, Again, Stopped, Manner, Unclear }
    /// What it is about, so that "too long" never counts against a task that went well.
    public enum Targets { Heard, Action, Reply }

    [JsonIgnore] public double Reward => Math.Round(Sure * Kind switch { Kinds.Praise => 1, Kinds.Wrong => -1, Kinds.Undone => -0.8, Kinds.Correction => -0.7, Kinds.Again or Kinds.Manner => -0.5, Kinds.Stopped => -0.3, _ => 0 }, 2);

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static bool Has(string pattern, string text) => Regex.IsMatch(text, pattern, Options);
    private static string? Part(int n, string pattern, string text) => Regex.Match(text, pattern, Options) is { Success: true } m && m.Groups[n].Success ? m.Groups[n].Value : null;
    private static bool IsQuestion(string text) => Has("[吗呢？?]$", text);
    private static readonly char[] edges = [.. " \t\r\n.,;:!?\"'()[]{}-…。，！？；：、“”‘’「」『』（）《》·—"];
    private static bool IsChinese(string text) => text.Any(c => c is >= '\u3400' and <= '\u9fff');

    // MARK: Reading

    /// `isAnswer`: the last reply ended with a question, so a plain "no" is an answer to it.
    public static Reaction? Read(string text, bool isAnswer = false)
    {
        if (text.Length > 160) return null;
        if (Teaching.IsCorrection(text)) return new(Kinds.Manner, Targets.Reply, 0.95);
        var said = text.Replace('’', '\'').Trim(edges);
        if (said.Length == 0) return null;
        if (isAnswer && Has(@"^(?:no|nope|nah|yes|yeah|yep|not)\b|^(?:不|是|对|好)", said)) return null;
        return IsChinese(said) ? Chinese(said) : English(said);
    }

    /// "Don't learn from that": the last entry goes.
    public static bool AsksToForget(string text) => Has("""^\W*(?:please\s+)?(?:forget\s+(?:that|this)|don['’]?t\s+(?:learn\s+from|remember|log|save)\s+(?:that|this|it))\W*$|^\W*(?:请)?(?:(?:别|不要)(?:记住?|学)(?:这个|这次|刚才的)?|忘掉(?:这个|这次|刚才的))\W*$""", text);

    private static readonly string opener = """(?:(?:yes|yeah|yep|ok|okay|oh|wow|ah|hey|ha|haha|well|jarvis|aurafall)[\s,.!]+)*""";
    private static readonly string praise = """(?:perfect(?:ly done)?|(?:(?:very|really|so|pretty|super) )?(?:great|good|nice|excellent|amazing|awesome|fantastic)(?: (?:job|work|one|stuff))?|spot on|(?:that |this |it )?looks (?:good|great|right|perfect|nice)|great|excellent|awesome|amazing|fantastic|wonderful|brilliant|superb|lovely|nicely done|nice|good|well done|(?:i )?love (?:it|that|this)|exactly(?: right)?|(?:that|this|it)(?:'s| is| was) (?:so |really |very |just |absolutely |exactly )*(?:it|the one|right|correct|perfect|great|good|nice|amazing|awesome|excellent|brilliant|what i (?:wanted|meant|asked for))|(?:that|it|this) work(?:s|ed)(?: (?:now|great|well|perfectly))?|not bad|you(?:'re| are) (?:the best|amazing|great|awesome))""";
    private static readonly string thanks = """(?:thank(?:s| you)(?: so much| very much| a lot)?|cheers)""";
    private static readonly string broken = """\b(?:broken?|wrong|worse|gone|lost|crash\w*|frozen|stuck|error|fail\w*|not|isn't|doesn't|didn't|won't|can't)\b|坏|不对|错|没了|不见|不行|没用|崩|卡|报错|更差""";


    private static Reaction? English(string said) {
        if (Has("""^(?:no (?:problem|worries|need|thanks|thank you|idea|rush|more|hurry|way)|not (?:now|yet|today|sure|really|necessarily)|nothing|never mind)\b""", said)) return null;
        if (Has("""^(?:oh|just) (?:great|perfect|wonderful|brilliant|lovely|nice)$|\bthanks for nothing$|^(?:nice|good) try$|^(?:hm+|huh|what|really|seriously|are you (?:sure|serious))$""", said)) return new(Kinds.Unclear, Targets.Action, 0);
        if (Has("""^(?:(?:please|no|jarvis|can you|could you)[\s,.!]+)*(?:undo(?: (?:that|it|this|what you (?:just )?did))?|revert (?:that|it|this)|(?:put|change|turn|switch|move) (?:it|that|them) back|take that back)$""", said)) return new(Kinds.Undone, Targets.Action, 0.9);

        if (Has($"^{opener}(?:{praise}|{thanks})(?:[\\s,.!]+(?:{praise}|{thanks}|jarvis|so much|and))*$", said)) {
            var isOnlyThanks = !Has($"\\b{praise}\\b", said);   // often just politeness
            return new(Kinds.Praise, Targets.Action, isOnlyThanks ? 0.5 : Has($"^{opener}(?:good|nice|not bad)$", said) ? 0.8 : 0.95);
        }
        if (Part(1, $"^{opener}(?:{praise}|{thanks})\\s*(?:[,.!;:]+\\s*|\\s+(?=(?:now|but|and)\\b))(.+)$", said) is { } rest1) return Praised(rest1);

        if (Has("""^(?:(?:no|nope|jarvis)[\s,.!]+)*(?:(?:that|this|it)(?: is|'s|) (?:not|isn't|wasn't) (?:right|correct|it|working|the (?:one|right (?:one|\w+))|what i (?:wanted|meant|asked(?: for)?))|(?:that|this|it) (?:isn't|wasn't) (?:right|correct|it|working|the (?:one|right (?:one|\w+))|what i (?:wanted|meant|asked(?: for)?))|not like (?:that|this)|you (?:just )?(?:\w+) (?:it |the )?wrong(?: \w+)?)$""", said) && !Has("heard", said)) return new(Kinds.Wrong, Targets.Action, 0.95);
        if (Has("""\b(?:you (?:misheard(?: me| it| that)?|heard (?:me |it |that )?wrong)|not what i said)$""", said)) return new(Kinds.Wrong, Targets.Heard, 0.95);
        if (Has("""^(?:no|nope|nah)(?:[\s,.!]+(?:no|nope|nah))*$""", said)) return new(Kinds.Wrong, Targets.Action, 0.8);
        if (Has("""^(?:(?:no|nope|oh|sorry|jarvis)[\s,.!]+)*(?:(?:(?:that|this|it)(?:'s| is| was) |you(?:'re| are| got (?:it|that)) )?(?:all |totally |completely |just |still )?(?:wrong|incorrect|not (?:right|correct|it|that|this|what i (?:wanted|meant|asked(?: for)?)))|(?:that|it|this) (?:didn't|did not|doesn't|does not) work|(?:that's )?(?:the )?wrong (?:one|app|window|tab|file|page|thing|place|button|folder|site)|(?:that|this|it)(?:'s| is| was) (?:bad|terrible|awful))$""", said)) {
            return new(Kinds.Wrong, Targets.Action, 0.95);
        }
        if (Part(1, """^(?:(?:no|nope|nah|wrong|that's wrong)[\s]*[,.!;:]+\s*|(?:no|nope|nah)\s+(?=(?:i (?:meant|said|wanted|asked)|the other|not|use|open|go)\b))(.+)$""", said) is { } rest2) {
            // "No, that's fine" and "no, thanks" turn something down.
            if (Has($"^(?:{thanks}|(?:that|it)(?:'s| is) (?:all|fine|ok|okay|good|it|great)|i'm (?:good|fine|ok)|need|problem|worries|leave it|don't (?:bother|worry))", rest2)) return null;
            if (English(rest2) is { } again && (again.Kind == Kinds.Wrong || again.Kind == Kinds.Correction || again.Kind == Kinds.Undone)) return again;
            return Corrected(rest2, 0.9);
        }
        if (Part(1, """^(?:(?:sorry|actually|jarvis)[\s,]+)*i (meant|said|asked for|wanted) (?!to\b)(.+)$""", said) is { } verb && Part(2, """^(?:(?:sorry|actually|jarvis)[\s,]+)*i (meant|said|asked for|wanted) (?!to\b)(.+)$""", said) is { } what3) {
            return Corrected(what3, 0.9, verb.ToLowerInvariant() == "said" ? Targets.Heard : Targets.Action);
        }
        if (Part(1, """^not (?!only\b|bad\b|too\b).{1,40}?,\s*(?:but )?(.{1,60})$""", said) is { } what4) return Corrected(what4, 0.7);
        if (Has("""^(?:the )?other (?:one|window|tab|app|file)$""", said)) return Corrected(said, 0.7);
        return null;
    }


    private static readonly string chinesePraise = """(?:做得(?:很|真|太|非常)?(?:好|棒|不错)|干得(?:好|漂亮|不错)|就是(?:这样|这个)|正是(?:这个|这样)?|没错|(?:非常|真的?|太|很|挺|好)?(?:不错|完美|厉害|棒|赞|牛|漂亮|好用)(?:极)?|(?:非常|真|太|很|挺)(?:好|对|准)|好极|对(?=[了的，。！\s]|$)|可以了)(?:了|啊|呀|哦|的)?""";
    private static readonly string chineseThanks = """(?:(?:太|非常|真是?)?感谢(?:你|您)?了?|谢谢(?:你|您|啦|了)?|多谢(?:了)?|辛苦了)""";
    private static readonly string pause = """[\s，,。.！!；;、]""";


    private static Reaction? Chinese(string said) {
        if (Has("""^对了[\s，,。]+.""", said)) return null;   // "by the way"
        if (Has("""^(?:真的吗|你确定吗?|确定吗|是吗|什么|啊)$""", said)) return new(Kinds.Unclear, Targets.Action, 0);
        if (Has("""^(?:请|帮我)?(?:撤销|撤回|还原|恢复原样|改回[来去]|换回[来去])(?:一下|刚才的?|它)?吧?$""", said)) return new(Kinds.Undone, Targets.Action, 0.9);
        if (Has($"{chinesePraise}|{chineseThanks}", said) && Has($"^(?:{chinesePraise}|{chineseThanks}|{pause}|哇|哦|嗯|好的|可以的)+$", said)) {
            return new(Kinds.Praise, Targets.Action, !Has(chinesePraise, said) ? 0.5 : Has("^对[了的]?$", said) ? 0.6 : 0.95);
        }
        if (Part(1, $"^(?:{chinesePraise}|{chineseThanks}){pause}+(.+)$", said) is { } rest5) return Praised(rest5);

        if (Has("""^(?:你|是不是)?听错了?$|^我(?:没|没有)(?:这么|那么|这样|那样)说$|^我说的不是(?:这个|这样|那个)$""", said)) return new(Kinds.Wrong, Targets.Heard, 0.95);
        if (Has("^(?:不|不是|不对|不好)$", said)) return new(Kinds.Wrong, Targets.Action, Has("^不对$", said) ? 0.95 : 0.8);
        if (Has($"^(?:(?:不|不对|不是|错了){pause}*)*(?:你|这个?|那个|还是|完全|都|又|好像|全)*(?:不对|错|搞错|弄错|做错|打错|打开错|开错|点错|选错|不行|没用|不是(?:这个|那个|这样|那样)(?:窗口|标签页?|文件|页面|软件|应用|按钮)?|不是我(?:想要|要|说|想)的(?:那个)?)(?:了|啊|呀|啦)?$", said)) return new(Kinds.Wrong, Targets.Action, 0.95);
        var own = """^(?:(?:不|不对|不是|错了)[\s，,。.！!]*)?我(说的是|是说|指的是|是指|要的是|想要的是)(.+)$""";
        if (Part(1, own, said) is { } how && Part(2, own, said) is { } what6 && !IsQuestion(what6)) return Corrected(what6, 0.9, how.Contains('说') ? Targets.Heard : Targets.Action);
        if (Part(1, """^不是.{1,15}?[\s，,]*(?:而)?是(.{1,30})$""", said) is { } what7 && !IsQuestion(what7)) return Corrected(what7, 0.8);
        if (Part(1, $"^(?:不对|不是|错了|不){pause}+(.+)$", said) is { } rest8) {
            if (Has($"^(?:{chineseThanks}|用了?|需要|没事|没关系|算了)", rest8)) return null;
            if (Chinese(rest8) is { } again && (again.Kind == Kinds.Wrong || again.Kind == Kinds.Correction || again.Kind == Kinds.Undone)) return again;
            return Corrected(rest8, 0.9);
        }
        return Has("^(?:另外?一个|另外那个)(?:窗口|标签页?|文件)?$", said) ? Corrected(said, 0.7) : null;
    }


    /// "Great, now open Safari" is praise and a request, "great, now it's broken" isn't praise, and in "great. No, wait" the end counts.
    private static Reaction Praised(string rest)
    {
        if (Read(rest) is { Kind: not Kinds.Unclear } later) return later with { Sure = Math.Min(later.Sure, 0.9) };
        return Has(broken, rest) ? new(Kinds.Wrong, Targets.Action, 0.6, IsWhole: false) : new(Kinds.Praise, Targets.Action, 0.7, IsWhole: false);
    }

    private static Reaction Corrected(string rest, double sure, Targets target = Targets.Action)
    {
        var what = Regex.Replace(rest, @"^(?:i (?:meant|said|wanted|asked for)|it's|use|but|而是|是|用)\s*", "", Options);
        what = Regex.Replace(what, @"[\s,，]*(?:\b(?:not|instead of)\b.*|，?不是.*|\b(?:instead|please)\b)$", "", Options).Trim(edges);
        return new(Kinds.Correction, Has(@"^i said\b", rest) ? Targets.Heard : target, sure, what.Length == 0 ? null : what[..Math.Min(what.Length, 80)], IsWhole: false);
    }

    // MARK: Asking for the same thing again

    /// The same request in the same words, give or take "please" and "the". Close isn't enough: "open tab 2" isn't "open tab 1" again.
    public static bool IsSameRequest(string a, string b) => SameWords(a, b) && !Has("""\b(?:next|previous|again|more|another|new|back|forward|scroll|down|left|right|louder|quieter|volume|undo|redo|press|click|close|skip|play|pause|refresh|reload|zoom|add|time|weather)\b|下一|上一|再|新|滚|往|翻|大声|小声|音量|按|点|关闭|播放|暂停|刷新|放大|缩小|天气""", a);
    public static bool SameWords(string a, string b) => Plain(a) is { Length: > 0 } words && words == Plain(b);
    private static readonly HashSet<string> fillers = ["the", "a", "an", "my", "please", "just", "jarvis", "up", "can", "could", "would", "you", "me", "for", "i", "want", "need", "to"];
    private static string Plain(string request)
    {
        var bare = Regex.Replace(Routines.Core(request).ToLowerInvariant(), "请|帮我|给我|麻烦你?|能不能|可以|一下|吧|把|你|我想|我要|了", "");
        var words = new string([.. bare.Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !fillers.Contains(w));
        return string.Join(' ', words.Select(w => w is "launch" or "start" or "show" ? "open" : w.Replace("启动", "打开")));
    }

    // MARK: What is kept

    private static readonly (string Pattern, string By)[] hidden =
    [
        ("""[“"「『][^”"」』]*[”"」』]""", "[text]"),
        ("""(?:https?://)?(?:[^\s/@]+@)?((?:[\w-]+\.)+[a-z]{2,})(?::\d+)?[/?#][^\s，。]*""", "$1"),
        ("""\b(pass(?:word|code|phrase)|pin|secret (?:key|code|word)|api key|token|cvv|security code)\b.*""", "$1 [hidden]"), ("(密码|口令|验证码|密钥).*", "$1[hidden]"),
        ("""[\w.+-]+@[\w-]+(?:\.[\w-]+)+""", "[email]"),
        ("""\b(type|dictate|write|enter|paste|jot|note)\b[:\s]+(?!\[).+""", "$1 [text]"),
        ("""\b(send|post|tweet|comment|remind)\b(.*?)\b(that|saying|says|to say)\b.+""", "$1$2$3 [text]"),
        ("""\b(text|tell|message|email|reply|respond|answer)\s+((?:to\s+|with\s+)?(?!me\b)[^\s\[]+)\s+.+""", "$1 $2 [text]"),
        ("(输入|打字|写下|写上|写|记下|记录|粘贴|备注)(?!\\[).+", "$1[text]"),
        ("(给.{1,10}?(?:发|留|写).{0,6}?(?:说|：|:|，|,)).+", "$1[text]"),
        ("(发(?:消息|信息|短信|微信|邮件)?给|告诉|回复|通知)(?!我)(.{1,8}?)(说|：|:|，|,).+", "$1$2$3[text]"),
        ("(告诉|回复|通知)(?!我)([^\\[\\s]{2})[^\\[].*", "$1$2[text]"),
        ("""\d(?:[ -]?\d){5,}""", "[number]"),
    ];
    /// Requests are kept to learn from, but not what is dictated or sent, nor passwords, addresses and long numbers. Rules can miss something, which is why the log is encrypted too.
    public static string Redacted(string text)
    {
        foreach (var (pattern, by) in hidden) text = Regex.Replace(text, pattern, by, Options);
        return text[..Math.Min(text.Length, 300)];
    }
}
