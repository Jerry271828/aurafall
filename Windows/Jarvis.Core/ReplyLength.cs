using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// Learns how long replies should be from what the user says about them. For each request it picks a length, mostly the one that has done best, sometimes a neighbour,
/// and notes how likely that pick was. Only the user's own words teach it, read by rules, never anything Claude wrote or judged. The worst it can do is a reply that is a bit too long or short.
public sealed partial class ReplyLength(ReactionLog log, SettingsStore settings)
{
    public enum Lengths { Short, Normal, Detailed }
    /// People want different things after "open Edge" and after "why is it slow?".
    public enum Situations { Task, Question }
    /// Which side of the comparison a reply is on, once something other than today's length is preferred.
    public enum Sides { Learned, Before }
    public sealed record Choice(Situations Situation, Lengths Length, double Chance, Lengths Preferred, Sides? Side);
    public enum Verdict { TooLong, TooShort }
    public enum Comparison { TooEarly, Better, Worse, NoDifference }

    /// 1 in 10 while today's length is preferred. After that 1 in 4 stay as they were, until it is clear whether the change was for the better.
    private const double TryOut = 0.1, KeepAsBefore = 0.25;
    /// Replies needed on each side before anything is said about which is better.
    public const int EnoughLearned = 300, EnoughBefore = 100;
    private static readonly Lengths[] all = [Lengths.Short, Lengths.Normal, Lengths.Detailed];

    public Func<double> Random { get; set; } = System.Random.Shared.NextDouble;   // tests decide
    public bool IsOn => settings.Now.LearnsFromReactions && settings.Now.TriesLengths;

    // MARK: Picking

    /// Null if the user has already said how long replies should be, in general or for this one: then that counts and nothing is tried.
    public Choice? Choose(string request)
    {
        if (!IsOn || MentionsLength(request) || IsTold) return null;
        var situation = SituationOf(request);
        var best = Preferred(situation);
        var chances = Chances(best, isSettled: Compare(situation) == Comparison.Better);
        double left = Random();
        var length = best;
        foreach (var one in all) { left -= chances.GetValueOrDefault(one); if (left < 0) { length = one; break; } }
        return new(situation, length, chances.GetValueOrDefault(length), best, best == Lengths.Normal ? null : length == Lengths.Normal ? Sides.Before : Sides.Learned);
    }

    /// The user has said how long replies should be.
    public bool IsTold => log.Rules.Where(r => !r.IsOff).Select(r => r.Text).Concat(settings.Now.Taught.Corrections.All.Select(c => c.Comment)).Concat(settings.Now.Instructions.Split('\n')).Concat(settings.Now.Memory.Split('\n')).Any(IsInstruction);

    internal static Dictionary<Lengths, double> Chances(Lengths best, bool isSettled)
    {
        if (best == Lengths.Normal) return new() { [Lengths.Short] = TryOut / 2, [Lengths.Normal] = 1 - TryOut, [Lengths.Detailed] = TryOut / 2 };
        double others = isSettled ? TryOut : KeepAsBefore;
        return new() { [best] = 1 - others, [Lengths.Normal] = others };   // never from short straight to detailed
    }

    /// Added to the request. Nothing for today's length, so that stays exactly as it is.
    public static string? Note(Choice? choice)
    {
        string? how = (choice?.Length, choice?.Situation) switch
        {
            (Lengths.Short, Situations.Task) => "at most six words, just how it turned out",
            (Lengths.Short, _) => "only the answer itself, at most twelve words",
            (Lengths.Detailed, Situations.Task) => "two or three sentences, with the details worth knowing",
            (Lengths.Detailed, _) => "three or four sentences, with the reason or background that helps",
            _ => null,
        };
        return how is null ? null : $"[Length of your final reply or `say` this time: {how}. It changes nothing else: do the task as usual, tell them fully if something failed or needs their decision, and never mention this.]";
    }

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"[?？]$|^(?:(?:hey|hi|ok|okay|so|and|jarvis)[\s,]+)*(?:what|why|how|which|where|when|who|whose|is|are|was|were|does|do|did|has|have|explain|tell me (?:about|why|how|what)|(?:can|could) you (?:explain|tell me))\b|什么|为什么|怎么|怎样|多少|几[点个天号次月]|哪|谁|解释|[吗呢]$", Options)] private static partial Regex Questions();
    internal static Situations SituationOf(string request) => Questions().IsMatch(request.Trim()) ? Situations.Question : Situations.Task;

    // MARK: What the user said about it

    [GeneratedRegex(@"\b(?:next time|from now on|future)\b|以后|下次", Options)] private static partial Regex Lasting();
    [GeneratedRegex(@"\btoo (?:short|vague)\b|(?:太|有点)(?:短|简单)", Options)] private static partial Regex Short();
    [GeneratedRegex(@"\btoo (?:long|wordy|detailed|much)\b|(?:太|有点)(?:长|啰嗦|详细)", Options)] private static partial Regex Long();
    /// "Too long": a judgement of this reply. "Next time say less" is an instruction instead, and isn't learned from but followed.
    public static Verdict? VerdictOf(string text) =>
        !Teaching.IsCorrection(text) || Lasting().IsMatch(text) ? null : Short().IsMatch(text) ? Verdict.TooShort : Long().IsMatch(text) ? Verdict.TooLong : null;

    [GeneratedRegex(@"\b(?:brief(?:ly|er)?|short(?:er|ly)?|concise(?:ly)?|terse|succinct|wordy|long(?:er)?|length|detail(?:s|ed)?|in depth|(?:one|two|three|four|five|a few|\d+) (?:short )?(?:words?|sentences?|lines?|paragraphs?))\b|简短|简单(?:地|点)?(?:说|讲|回答)|简洁|详细|具体(?:一?点|说)|短一?[点些]|长一?[点些]|[一两二三四五几\d]+(?:句|个字|段)", Options)] private static partial Regex LengthWords();
    /// "Explain it in detail": how long this one should be.
    internal static bool MentionsLength(string request) => LengthWords().IsMatch(request);
    [GeneratedRegex(@"^[^,.，。]{1,40}[:：]|^(?:when|if|for|in|after) (?!general|the future|future|all|every)|^(?:当|如果)", Options)] private static partial Regex OnlySome();
    [GeneratedRegex(@"\b(?:repl(?:y|ies)|answers?|respon(?:d|ses?)|say|tell|talk|speak|be|keep it|from now on|next time|always)\b|回复|回答|说|讲|以后|下次", Options)] private static partial Regex AboutReplies();
    /// A lasting rule on how long replies are in general. "Email summaries: one sentence" is about some of them only, and "too long" was about one.
    internal static bool IsInstruction(string line)
    {
        var rule = line.Trim('-', '•', '*', ' ', '\t');
        return VerdictOf(rule) is null && LengthWords().IsMatch(rule) && !OnlySome().IsMatch(rule) && AboutReplies().IsMatch(rule);
    }

    /// The latest judgement of the reply that still counts. "Wrong" is about what was done, not about how it was told; "perfect" is mostly about that too.
    private static (Verdict? Verdict, double Praise)? Judged(LogEntry entry)
    {
        foreach (var said in entry.Said.Reverse().Where(s => s.IsValid && !s.IsUndone && s.By == "rules"))
        {
            if (said.Reaction.Kind == Reaction.Kinds.Manner && VerdictOf(said.Words) is { } verdict) return (verdict, 0);
            if (said.Reaction.Kind == Reaction.Kinds.Praise) return (null, 0.3 * said.Reaction.Sure);
        }
        return null;
    }

    private IEnumerable<(Choice Choice, LogEntry Entry)> Relevant(Situations s) => log.Entries.Where(e => e.Reply?.Situation == s && e.Time > log.LengthSince).Select(e => (e.Reply!, e));

    /// How well each length has done, from 0 to 1. Worked out afresh from the log each time, so what is deleted or taken back there is gone here too.
    private Dictionary<Lengths, double> Scores(Situations situation)
    {
        // Today's length starts ahead: it takes two clear words to prefer another, never one.
        double[] good = [2, 4, 2], bad = [2, 1, 2];
        foreach (var (choice, entry) in Relevant(situation))
        {
            if (Judged(entry) is not { } judged) continue;
            good[(int)choice.Length] += judged.Praise;
            if (judged.Verdict is not { } verdict) continue;
            // What is too long now would be so even more if it were longer, and the next shorter one may be right.
            int step = verdict == Verdict.TooLong ? -1 : 1;
            foreach (var length in all) if (((int)length - (int)choice.Length) * step <= 0) bad[(int)length]++;
            if ((int)choice.Length + step is >= 0 and < 3 and var next) good[next]++;
        }
        return all.ToDictionary(l => l, l => good[(int)l] / (good[(int)l] + bad[(int)l]));
    }

    public Lengths Preferred(Situations situation)
    {
        var scores = Scores(situation);
        var best = all.MaxBy(l => (scores[l], l == Lengths.Normal ? 1 : 0));
        return best != Lengths.Normal && Result(situation, best) == Comparison.Worse ? Lengths.Normal : best;
    }
    /// How many reactions it has to go by.
    public int Reactions(Situations situation) => Relevant(situation).Count(r => Judged(r.Entry) is not null);

    // MARK: Is it any better?

    /// Null while today's length is preferred, as there is nothing to compare.
    public Comparison? Compare(Situations situation) => Preferred(situation) is var best && best == Lengths.Normal ? null : Result(situation, best);

    /// Complaints about length per reply, with the learned length and with today's, at the same time and by chance, so nothing else explains a difference.
    private Comparison Result(Situations situation, Lengths length)
    {
        int Shown(Sides side) => log.LengthShown.Where(s => s.Key.EndsWith(Key(situation, length, side), StringComparison.Ordinal)).Sum(s => s.Value);
        double n = Shown(Sides.Learned), m = Shown(Sides.Before);
        if (n < EnoughLearned || m < EnoughBefore) return Comparison.TooEarly;
        double Complaints(Sides side) => Relevant(situation).Count(r => r.Choice.Preferred == length && r.Choice.Side == side && Judged(r.Entry)?.Verdict is not null);
        double p = Math.Min(1, Complaints(Sides.Learned) / n), q = Math.Min(1, Complaints(Sides.Before) / m), both = (p * n + q * m) / (n + m);
        double spread = Math.Sqrt(both * (1 - both) * (1 / n + 1 / m));
        if (spread <= 0) return Comparison.NoDifference;
        // Strict, because it is looked at again and again.
        double z = (q - p) / spread;
        return z > 2.33 ? Comparison.Better : z < -2.33 ? Comparison.Worse : Comparison.NoDifference;
    }

    private static string Key(Situations situation, Lengths length, Sides side) => $"|{situation}|{length}|{side}";

    /// A reply was given. Only counted, whether or not anything is said about it, and forgotten after as long as the log is kept.
    internal static void Gave(Choice choice, Dictionary<string, int> shown, string day, string first)
    {
        if (choice.Side is not { } side) return;
        foreach (var old in shown.Keys.Where(k => string.CompareOrdinal(k[..10], first) < 0).ToList()) shown.Remove(old);
        var key = day + Key(choice.Situation, choice.Preferred, side);
        shown[key] = shown.GetValueOrDefault(key) + 1;
    }
}
