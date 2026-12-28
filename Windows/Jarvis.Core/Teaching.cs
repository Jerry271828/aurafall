using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// One thing that was asked, what came of it, and what the user would have wanted to hear.
public sealed record Lesson(int Id, string Request, string Facts, string Wanted);
/// "Too long", said about a real reply.
public sealed record Correction(string Request, string Reply, string Comment);
/// How often Claude picks what the user picked, in situations it wasn't shown: without the guide and with it.
public sealed record Fit(int Before, int After, int Of);
/// What to say after something quick and obvious, such as opening an app.
public enum Brief { Full, Done, Silent }

/// What has been learned about how the user wants to be told things. Part of the settings, so that it is saved, exported and undone with them.
public sealed record Taught
{
    public static readonly Taught Nothing = new();
    public Items<Lesson> Lessons { get; init; } = Items<Lesson>.None;
    public Items<Correction> Corrections { get; init; } = Items<Correction>.None;
    public string Guide { get; init; } = "";
    public Brief Brief { get; init; } = Brief.Full;
    public Fit? Fit { get; init; }

    [JsonIgnore] public Situation? Next => Situation.All.FirstOrDefault(s => Lessons.All.All(l => l.Id != s.Id));

    public Taught Answered(Situation about, string wanted)
    {
        wanted = wanted.Trim();
        var lesson = new Lesson(about.Id, about.Request, about.Facts, wanted[..Math.Min(wanted.Length, Teaching.WantedLimit)]);
        return this with { Lessons = new([.. Lessons.All.Where(l => l.Id != about.Id).Append(lesson).OrderBy(l => l.Id)]) };
    }
    public Taught WithoutLast() => this with { Lessons = new([.. Lessons.All.SkipLast(1)]) };
    /// Kept word for word, so it counts from the next request on. The next "Learn" works it into the guide.
    public Taught Corrected(string comment, string request, string reply)
    {
        static string Cut(string s, int most) => s.Length > most ? s[..most] : s;
        return this with { Corrections = new([.. Corrections.All.Append(new(Cut(request, 200), Cut(reply, 300), Cut(comment, 200))).TakeLast(Teaching.KeptCorrections)]) };
    }
}

/// Learns how the user wants to be told things. Claude itself can't be retrained, so what is learned from their choices goes into its instructions:
/// a short guide, a few examples and their latest corrections.
public static partial class Teaching
{
    public const int Enough = 10, KeptCorrections = 10, Shown = 6, GuideLimit = 1500, WantedLimit = 400;

    /// Writes the guide from most of the answers, checks it on the rest, then writes it again from all of them. `ask` is one question to a fresh Claude without tools; it takes five.
    public static async Task<Taught> Learn(Taught now, Func<string, Task<string>> ask)
    {
        var all = now.Lessons.All;
        if (all.Count < Enough) throw new ToolException($"Answer at least {Enough} first.");
        var held = HeldBack(all);
        var shown = all.Except(held).ToList();
        var trial = ask(GuidePrompt(shown, now.Corrections.All));
        var plain = ask(ChoicePrompt(held, null, []));
        var guide = Clean(await trial);
        var better = ask(ChoicePrompt(held, guide, Examples(shown)));
        var final = ask(GuidePrompt(all, now.Corrections.All));
        var whole = Clean(await final);
        if (whole.Length == 0) throw new ToolException("Claude sent back nothing.");
        return now with { Fit = new(Matches(await plain, held), Matches(await better, held), held.Count), Guide = whole, Brief = BriefOf(all) };
    }

    /// Every fifth answer, so that each kind of situation is checked.
    internal static List<Lesson> HeldBack(IReadOnlyList<Lesson> lessons) => [.. lessons.Where((l, i) => i % 5 == 3 && Situation.With(l.Id) is not null)];

    /// The user's own words teach the most, then a spread over the rest.
    internal static List<Lesson> Examples(IReadOnlyList<Lesson> lessons)
    {
        var spoken = lessons.Where(l => l.Wanted.Length > 0).ToList();
        var own = spoken.Where(l => Situation.With(l.Id)?.Choices.Contains(l.Wanted) != true).ToList();
        var rest = spoken.Except(own).ToList();
        int room = Math.Max(0, Shown - own.Count), step = Math.Max(1, rest.Count / Math.Max(1, room));
        return [.. own.TakeLast(Shown), .. rest.Where((_, i) => i % step == 0).Take(room)];
    }

    /// What they chose for the few quick ones; a tie means the longer reply.
    internal static Brief BriefOf(IReadOnlyList<Lesson> lessons)
    {
        var quick = lessons.Where(l => Situation.Quick.Contains(l.Id)).Select(l => l.Wanted.Length == 0 ? Brief.Silent : l.Wanted.Contains(' ') ? Brief.Full : Brief.Done).ToList();
        foreach (var kind in new[] { Brief.Silent, Brief.Done }) if (quick.Count(k => k == kind) * 2 > quick.Count) return kind;
        return Brief.Full;
    }

    private static string List(IEnumerable<Lesson> lessons) => string.Join("\n\n", lessons.Select(l => $"Asked: {l.Request}\nWhat happened: {l.Facts}\nWanted to hear: {(l.Wanted.Length == 0 ? "(nothing)" : l.Wanted)}"));
    private static string List(IEnumerable<Correction> corrections) => string.Join("\n\n", corrections.Select(c => $"Asked: {c.Request}\nThe reply was: {c.Reply}\nThe user said: {c.Comment}"));

    internal static string GuidePrompt(IReadOnlyList<Lesson> lessons, IReadOnlyList<Correction> corrections) =>
        $"""
        A voice assistant tells its user what it did on their computer. Below is what this user wanted to hear in {lessons.Count} situations. Work out their taste and write a guide the assistant can follow in new situations.

        Say, as far as the examples really show it: how long a report is; which facts are named and which are left out (numbers, names, places, times, causes); what comes first; how failures are told; whether to offer a next step or ask a question; what to mention when they ask what is on the screen; and where their taste changes with the situation. Describe what they do, don't guess at why. At most 110 words, plain sentences, no headings, no examples, no introduction.

        {List(lessons)}{(corrections.Count == 0 ? "" : "\n\nCorrections they made to real replies, which count more:\n\n" + List(corrections))}
        """;

    internal static string ChoicePrompt(IReadOnlyList<Lesson> lessons, string? guide, IReadOnlyList<Lesson> examples)
    {
        var cases = string.Join("\n\n", lessons.Select((l, n) => $"Case {n + 1}\nAsked: {l.Request}\nWhat happened: {l.Facts}\n" + string.Join('\n', Situation.With(l.Id)!.Choices.Select((c, i) => $"  {i + 1}. {(c.Length == 0 ? "(say nothing)" : c)}"))));
        return $"""
            A voice assistant tells its user what it did. For each case choose the report this user would like best.{(guide is null ? " Nothing is known about their taste, so choose what suits most people." : "\n\nTheir taste: " + guide)}{(examples.Count == 0 ? "" : "\n\nWhat they chose before:\n\n" + List(examples))}

            {cases}

            Reply with only the numbers of your choices, in order, separated by commas.
            """;
    }

    /// How many of Claude's picks are the user's own. Answers in the user's own words can't be picked, so they count as missed both times.
    internal static int Matches(string reply, IReadOnlyList<Lesson> lessons) =>
        Numbers().Matches(reply).Select(m => int.TryParse(m.Value, out int n) ? n : 0).Zip(lessons).Count(p =>
        {
            var choices = Situation.With(p.Second.Id)?.Choices ?? [];
            return p.First >= 1 && p.First <= choices.Length && choices[p.First - 1] == p.Second.Wanted;
        });
    [GeneratedRegex(@"\d+")] private static partial Regex Numbers();

    private static string Clean(string guide)
    {
        var plain = Marks().Replace(guide, "").Trim();
        return plain[..Math.Min(plain.Length, GuideLimit)];
    }
    [GeneratedRegex(@"[*_`#]+")] private static partial Regex Marks();

    /// Added to Claude's instructions; empty until there is something to say.
    public static string Instructions(Taught t)
    {
        var guide = t.Guide.Trim();
        if (guide.Length == 0 && t.Corrections.All.Count == 0) return "";
        var parts = new List<string> { "How this user wants to be told what you did and saw. It replaces the rules above on how long replies are and what they mention, also for `say`; plain text, honesty and asking before risky things stay." };
        if (guide.Length > 0) parts.Add(guide);
        var shown = guide.Length == 0 ? [] : Examples(t.Lessons.All);
        if (shown.Count > 0) parts.Add("Examples of what they wanted:\n\n" + List(shown));
        if (t.Corrections.All.Count > 0) parts.Add("Their latest corrections, which count most:\n\n" + List(t.Corrections.All));
        return string.Join("\n\n", parts);
    }

    private static readonly Regex[] corrections = new[]
    {
        @"^(?:that(?:'s| was| is) |it(?:'s| was) )?(?:way |much |a bit |a little )?too (?:long|short|wordy|detailed|vague|much (?:detail|talking|information))$",
        @"^(?:please )?(?:next time|from now on|in (?:the )?future)[, ]+(?:please |just |only |also |always )*(?:say|tell me|mention|don't (?:say|tell me|mention)|do not (?:say|tell me|mention)|never (?:say|mention)|skip the|leave out|be (?:brief|briefer|shorter|short|more (?:brief|concise|specific|detailed)))\b",
        @"^(?:please )?(?:say|tell me|mention|don't (?:say|tell me|mention)|be (?:brief|briefer|shorter|more (?:brief|concise|specific|detailed))|keep it (?:short|shorter|brief))\b.*\b(?:next time|from now on|in (?:the )?future)$",
        @"^(?:这|这个|刚才)?(?:说得)?(?:太|有点)(?:长|短|啰嗦|详细|简单)了?$",
        @"^(?:请)?(?:以后|下次)(?:请)?(?:只|别|不要|不用)?(?:说|告诉我|提)(?:得)?(?:短|简短|简单|详细|具体)(?:一)?(?:点|些)?$",
        @"^(?:请)?(?:以后|下次)(?:请)?(?:只说|别说|不要说|不用说|别提|不要提).{1,30}$",
    }.Select(p => new Regex(p, RegexOptions.CultureInvariant)).ToArray();

    /// "Too long", "next time just say done": about how something was told, not a new task.
    public static bool IsCorrection(string text)
    {
        var said = text.ToLowerInvariant().Replace('’', '\'').Trim().Trim('.', '!', '?', ',', '。', '！', '？', '，', '…', '"', ' ');
        return said.Length is > 0 and < 160 && corrections.Any(c => c.IsMatch(said));
    }
}
