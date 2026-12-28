using System.Text;

namespace Jarvis.Core;

/// Compares what was typed with what is in the box, whatever the app has made of its quotes, capitals and spaces.
public static class TypedText
{
    public enum States { Arrived, Nothing, Missing, Gaps, Other }
    /// `Rest`: the end that isn't there yet.
    public readonly record struct State(States Kind, string Rest = "");

    private static bool Counts(Rune r, bool hasLetters) => hasLetters ? Rune.IsLetterOrDigit(r) : !Rune.IsWhiteSpace(r);
    private static string Fold(string text) => text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
    private static bool HasLetters(string text) => text.EnumerateRunes().Any(Rune.IsLetterOrDigit);
    private static string Flat(string text, bool hasLetters)
    {
        var kept = new StringBuilder();
        foreach (var r in text.EnumerateRunes()) if (Counts(r, hasLetters)) kept.Append(r.ToString());
        return Fold(kept.ToString());
    }

    /// Letters and digits only. What has neither, such as an emoji, counts as it is.
    public static string Core(string text) => Flat(text, HasLetters(text));

    public static State Compare(string typed, string before, string after)
    {
        bool hasLetters = HasLetters(typed);
        string want = Core(typed), old = Flat(before, hasLetters), now = Flat(after, hasLetters);
        if (want.Length == 0) return new(States.Arrived);
        if (Count(want, now) > Count(want, old)) return new(States.Arrived);
        if (before == after) return new(now.Contains(want, StringComparison.Ordinal) ? States.Other : States.Nothing);   // typed over the very same text, perhaps
        if (Added(old, now) is not { Length: > 0 } added) return new(States.Other);
        // As it stands there, so that no space or comma is typed twice.
        if (Added(before, after) is { } raw && Plain(raw) is { Length: > 0 } there && Plain(typed).StartsWith(there, StringComparison.Ordinal) && there.Length < typed.Length)
            return new(States.Missing, typed[there.Length..]);
        if (want.StartsWith(added, StringComparison.Ordinal)) return Rest(typed, added.Length, hasLetters) is { } rest ? new(States.Missing, rest) : new(States.Other);
        return new(IsPart(added, want) ? States.Gaps : States.Other);
    }

    /// Pages use a space of their own at the end of a line, and Windows two characters for a line break.
    private static string Plain(string text) => text.Replace('\u00A0', ' ').Replace("\r\n", "\n").Replace('\r', '\n');

    private static int Count(string part, string text)
    {
        int count = 0;
        for (int at = 0; (at = text.IndexOf(part, at, StringComparison.Ordinal)) >= 0; at += part.Length) count++;
        return count;
    }

    /// What is new, if it was put in at one place.
    public static string? Added(string old, string now)
    {
        if (now.Length < old.Length) return null;
        int start = 0;
        while (start < old.Length && old[start] == now[start]) start++;
        return now.AsSpan(start).EndsWith(old.AsSpan(start)) ? now[start..(now.Length - (old.Length - start))] : null;
    }

    /// The typed text after so many letters, with the spaces in front of it.
    private static string? Rest(string typed, int letters, bool hasLetters)
    {
        int seen = 0, at = 0;
        foreach (var r in typed.EnumerateRunes())
        {
            if (seen >= letters) break;
            if (Counts(r, hasLetters)) seen += Fold(r.ToString()).Length;
            at += r.Utf16SequenceLength;
        }
        return seen == letters && at < typed.Length ? typed[at..] : null;
    }

    private static bool IsPart(string part, string whole)
    {
        int at = 0;
        foreach (var c in whole) if (at < part.Length && c == part[at]) at++;
        return at == part.Length;
    }
}
