using System.Text;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// Turns English text into the sounds Kokoro was taught. Its dictionary has "open" and "arrive", but not "opened" and "arrives", and a word without an entry would simply be left out.
/// So endings are added by rule, as Kokoro's own software misaki does (Apache-2.0, hexgrad), and what is left is spelled out or read by its letters: a name said a little wrong is better than none.
public sealed class Pronunciation
{
    private readonly Dictionary<string, string> words = new(180_000, StringComparer.OrdinalIgnoreCase);

    /// Names and words of computers that the dictionary doesn't have.
    private static readonly Dictionary<string, string> own = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jarvis"] = "ʤˈɑɹvɪs", ["jerry"] = "ʤˈɛɹi", ["github"] = "ɡˈɪthˌʌb", ["gitlab"] = "ɡˈɪtlˌæb", ["chatgpt"] = "ʧˌætʤˌipˌitˈi", ["openai"] = "ˌOpənˌAˈI", ["spotify"] = "spˈɑtəfˌI", ["vercel"] = "vɜɹsˈɛl", ["supabase"] = "sˈupəbˌAs",
        ["wifi"] = "wˈIfˌI", ["iphone"] = "ˈIfˌOn", ["ipad"] = "ˈIpˌæd", ["youtube"] = "jˈutˌub", ["gmail"] = "ʤˈimˌAl", ["whatsapp"] = "wˈʌtsˌæp", ["onedrive"] = "wˈʌndɹˌIv", ["linkedin"] = "lˈɪŋktˌɪn", ["localhost"] = "lˈOkᵊlhˌOst",
        ["sql"] = "sˈikwəl", ["jpeg"] = "ʤˈApˌɛɡ", ["png"] = "pˌiˌɛnʤˈi", ["app"] = "ˈæp", ["bluetooth"] = "blˈutˌuθ", ["todo"] = "tədˈu", ["async"] = "ˈAsˌɪŋk", ["config"] = "kˈɑnfˌɪɡ", ["repo"] = "ɹˈipO", ["admin"] = "ˈædmˌɪn",
    };
    private static readonly string[] letters = ["ˈA", "bˈi", "sˈi", "dˈi", "ˈi", "ˈɛf", "ʤˈi", "ˈAʧ", "ˈI", "ʤˈA", "kˈA", "ˈɛl", "ˈɛm", "ˈɛn", "ˈO", "pˈi", "kjˈu", "ˈɑɹ", "ˈɛs", "tˈi", "jˈu", "vˈi", "dˈʌbᵊljˌu", "ˈɛks", "wˈI", "zˈi"];
    private const string Vowels = "AIOQSTWYaeiouæɑɐɒɔəɚɛɜɪɨʊʌᵊᵻ";

    /// `lines`: a word and its sounds on each, apart from each other.
    public Pronunciation(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            int at = line.IndexOf(' ');
            if (at > 0) words.TryAdd(line[..at], line[(at + 1)..].Replace(" ", ""));
        }
    }

    /// Whether it is a word, or one with an ending, so that it needn't be spelled out.
    public bool Knows(string word) => Known(word) is not null;

    private string? Known(string word)
    {
        word = word.Trim('\'').ToLowerInvariant();
        if (word.Length == 0) return null;
        return own.GetValueOrDefault(word) ?? words.GetValueOrDefault(word) ?? Plural(word) ?? Past(word) ?? Going(word);
    }
    private string? Stem(string word) => word.Length < 2 ? null : own.GetValueOrDefault(word) ?? words.GetValueOrDefault(word);

    private string? Plural(string w)
    {
        if (w.Length < 3 || !w.EndsWith('s')) return null;
        var stem = (w.EndsWith("ss") ? null : Stem(w[..^1])) ?? (w.EndsWith("'s") || w.Length > 4 && w.EndsWith("es") && !w.EndsWith("ies") ? Stem(w[..^2]) : null) ?? (w.Length > 4 && w.EndsWith("ies") ? Stem(w[..^3] + "y") : null);
        return stem is null ? null : stem + ("ptkfθ".Contains(stem[^1]) ? "s" : "szʃʒʧʤ".Contains(stem[^1]) ? "ᵻz" : "z");
    }
    private string? Past(string w)
    {
        if (w.Length < 4 || !w.EndsWith('d')) return null;
        var stem = (w.EndsWith("dd") ? null : Stem(w[..^1])) ?? (w.EndsWith("ed") && !w.EndsWith("eed") ? Stem(w[..^2]) ?? (w.Length > 5 && w[^3] == w[^4] ? Stem(w[..^3]) : null) ?? (w.EndsWith("ied") ? Stem(w[..^3] + "y") : null) : null);
        if (stem is null) return null;
        if ("pkfθʃsʧ".Contains(stem[^1])) return stem + "t";
        return stem[^1] switch { 'd' => stem + "ᵻd", 't' => IsTapped(stem) ? stem[..^1] + "ɾᵻd" : stem + "ᵻd", _ => stem + "d" };
    }
    private string? Going(string w)
    {
        if (w.Length < 5 || !w.EndsWith("ing")) return null;
        var stem = (w.Length > 5 ? Stem(w[..^3]) : null) ?? Stem(w[..^3] + "e") ?? (w.Length > 5 && w[^4] == w[^5] ? Stem(w[..^4]) : null);
        return stem is null ? null : IsTapped(stem) ? stem[..^1] + "ɾɪŋ" : stem + "ɪŋ";
    }
    private static bool IsTapped(string stem) => stem.Length > 1 && stem[^1] == 't' && "AIOWYiuæɑəɛɪɹʊʌ".Contains(stem[^2]);

    /// Two words written as one, such as "localhost".
    private string? Joined(string w)
    {
        for (int i = w.Length - 3; i >= 3; i--) if (Stem(w[..i]) is { } a && Known(w[i..]) is { } b) return a + b.Replace('ˈ', 'ˌ');
        return null;
    }

    private static string Spelled(string w) => string.Join(' ', w.ToLowerInvariant().Where(char.IsAsciiLetter).Select(c => letters[c - 'a']));

    // The longest that fits counts. `^` only at the beginning, `$` only at the end.
    private static readonly (string Written, string Said)[] rules =
    [
        ("tion$", "ʃən"), ("sion$", "ʒən"), ("^kn", "n"), ("^wr", "ɹ"), ("^ps", "s"), ("igh", "I"), ("ough", "O"), ("augh", "ɔ"), ("tch", "ʧ"), ("dge", "ʤ"), ("sch", "sk"), ("ch", "ʧ"), ("sh", "ʃ"), ("th", "θ"), ("ph", "f"), ("ck", "k"), ("qu", "kw"), ("wh", "w"), ("ng$", "ŋ"), ("gh", "ɡ"),
        ("ee", "i"), ("ea", "i"), ("oo", "u"), ("ou", "W"), ("ow$", "O"), ("ow", "W"), ("oi", "Y"), ("oy", "Y"), ("ai", "A"), ("ay", "A"), ("ey$", "i"), ("ei", "A"), ("ie$", "i"), ("ie", "i"), ("au", "ɔ"), ("aw", "ɔ"), ("ew", "u"), ("ue$", "u"), ("ar", "ɑɹ"), ("er$", "əɹ"), ("er", "ɜɹ"), ("ir", "ɜɹ"), ("or", "ɔɹ"), ("ur", "ɜɹ"),
        ("bb", "b"), ("cc", "k"), ("dd", "d"), ("ff", "f"), ("gg", "ɡ"), ("ll", "l"), ("mm", "m"), ("nn", "n"), ("pp", "p"), ("rr", "ɹ"), ("ss", "s"), ("tt", "t"), ("zz", "z"), ("ce", "sɛ"), ("ci", "sɪ"), ("cy", "si"), ("ge$", "ʤ"), ("^x", "z"),
        ("a$", "ə"), ("e$", ""), ("i$", "i"), ("o$", "O"), ("u$", "u"), ("y$", "i"), ("^y", "j"),
        ("a", "æ"), ("b", "b"), ("c", "k"), ("d", "d"), ("e", "ɛ"), ("f", "f"), ("g", "ɡ"), ("h", "h"), ("i", "ɪ"), ("j", "ʤ"), ("k", "k"), ("l", "l"), ("m", "m"), ("n", "n"), ("o", "ɑ"), ("p", "p"), ("q", "k"), ("r", "ɹ"), ("s", "s"), ("t", "t"), ("u", "ʌ"), ("v", "v"), ("w", "w"), ("x", "ks"), ("y", "ɪ"), ("z", "z"),
    ];
    /// By its letters, for names nobody has written down.
    private static string Read(string w)
    {
        w = new([.. w.ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(char.IsAsciiLetter)]);
        var said = new StringBuilder();
        for (int at = 0; at < w.Length;)
        {
            var (written, sound) = rules.First(r =>
            {
                var bare = r.Written.Trim('^', '$');
                return string.CompareOrdinal(w, at, bare, 0, bare.Length) == 0 && (r.Written[0] != '^' || at == 0) && (r.Written[^1] != '$' || at + bare.Length == w.Length && at > 0);
            });
            said.Append(sound);
            at += written.Trim('^', '$').Length;
        }
        int first = said.ToString().IndexOfAny(Vowels.ToCharArray());
        return first < 0 ? Spelled(w) : said.Insert(first, 'ˈ').ToString();
    }

    private static readonly Regex pieces = new(@"[\p{L}\p{M}]+(?:'[\p{L}]+)*'?|[.,!?;:]", RegexOptions.CultureInvariant);

    /// The sounds of a text that `SpeakableText` has made speakable, one after the other; " " between words.
    public IReadOnlyList<string> Of(string text)
    {
        var said = new StringBuilder();
        var all = pieces.Matches(text).Select(m => m.Value).ToList();
        for (int i = 0; i < all.Count; i++)
        {
            var w = all[i];
            if (!char.IsLetter(w[0])) { said.Append(w); continue; }
            var next = all.Skip(i + 1).FirstOrDefault(p => char.IsLetter(p[0])) is { } n ? Sound(n) : "";
            bool isBeforeVowel = next.TrimStart('ˈ', 'ˌ') is { Length: > 0 } s && Vowels.Contains(s[0]);
            if (said.Length > 0) said.Append(' ');
            said.Append(w.ToLowerInvariant() switch
            {
                "a" when w == "a" || i == 0 => "ɐ", "the" => isBeforeVowel ? "ði" : "ðə", "to" => isBeforeVowel ? "tʊ" : "tə", "i" => "ˌI",
                _ => Sound(w),
            });
        }
        return [.. said.ToString().EnumerateRunes().Select(r => r.ToString())];
    }

    private string Sound(string w)
    {
        if (w.Length == 1 && char.IsAsciiLetter(w[0])) return letters[char.ToLowerInvariant(w[0]) - 'a'];
        if (Known(w) is { } known) return known;
        // Without a vowel, or in capitals, it is an abbreviation.
        var bare = w.EndsWith("'s") ? w[..^2] : w;
        if (bare.Length <= 5 && (!bare.ToLowerInvariant().Any(c => "aeiouy".Contains(c)) || bare.All(char.IsUpper))) return Spelled(bare) + (bare == w ? "" : "z");
        return Joined(w.ToLowerInvariant()) ?? Read(w);
    }
}
