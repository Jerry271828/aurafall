using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// Writes a reply the way it is said, for a voice that only knows words: numbers, times, money, units and names of files.
public static partial class SpeakableText
{
    private static readonly string[] ones = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    public static string Number(long n)
    {
        if (n < 0) return "minus " + (n == long.MinValue ? Digits("9223372036854775808") : Number(-n));
        if (n < 20) return ones[n];
        if (n < 100) return tens[n / 10] + (n % 10 > 0 ? "-" + ones[n % 10] : "");
        if (n < 1000) return ones[n / 100] + " hundred" + (n % 100 > 0 ? " and " + Number(n % 100) : "");
        foreach (var (size, name) in new[] { (1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1000L, "thousand") })
            if (n >= size) return Number(n / size) + " " + name + (n % size > 0 ? (n % size < 100 ? " and " : " ") + Number(n % size) : "");
        return "";
    }
    private static string Digits(string digits) => string.Join(' ', digits.Where(char.IsAsciiDigit).Select(d => ones[d - '0']));
    /// 1900 to 2099 are most often years.
    private static string Year(int y) => y is >= 2000 and < 2010 ? Number(y) : y % 100 == 0 ? Number(y / 100) + " hundred" : $"{Number(y / 100)} {(y % 100 < 10 ? "oh " : "")}{Number(y % 100)}";
    private static string Ordinal(int n)
    {
        if (n >= 20 && n % 10 > 0) return tens[n / 10 % 10] is { Length: > 0 } t && n < 100 ? t + "-" + Ordinal(n % 10) : Number(n - n % 100) + " and " + Ordinal(n % 100);
        return n switch { 1 => "first", 2 => "second", 3 => "third", 5 => "fifth", 8 => "eighth", 9 => "ninth", 12 => "twelfth", 20 => "twentieth", 30 => "thirtieth", _ => Number(n) is var w && w.EndsWith('y') ? w[..^1] + "ieth" : w + "th" };
    }
    private static string Amount(string text)
    {
        text = text.Replace(",", "");
        var parts = text.Split('.');
        if (parts[0].Length > 15) return Digits(text);
        var whole = Number(long.Parse(parts[0], CultureInfo.InvariantCulture));
        return parts.Length == 1 ? whole : whole + " point " + Digits(parts[1]);
    }

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private const string N = @"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?";
    [GeneratedRegex($@"([$€£])\s?({N})(\s(?:million|billion|thousand))?", Options)] private static partial Regex Money();
    [GeneratedRegex(@"\b([01]?\d|2[0-3]):([0-5]\d)(?::[0-5]\d)?\s?(am|pm|a\.m\.|p\.m\.)?(?!\w)", Options)] private static partial Regex Time();
    [GeneratedRegex(@"\b(\d{1,2})(st|nd|rd|th)\b", Options)] private static partial Regex Ordinals();
    [GeneratedRegex($@"(?<![\w.])({N})\s?(%|°C|°F|°|GB|MB|KB|TB|km/h|km|cm|mm|kg|ms|px|x|×)(?!\w)", Options)] private static partial Regex Units();
    [GeneratedRegex(@"(?<![\w.,/-])((?:19|20)\d\d)(?![\w%]|[.,]\d|[/-]\d)", Options)] private static partial Regex Years();
    [GeneratedRegex(@"(?<!\w)-(?=\d)", Options)] private static partial Regex Minus();
    [GeneratedRegex(@"(?<![\w.])\d+(?:\.\d+){2,}(?![\w.]\w)", Options)] private static partial Regex Version();
    [GeneratedRegex(@"\b\d(?:[ -]?\d){6,}\b", Options)] private static partial Regex Long();
    [GeneratedRegex($@"(?<!\d)({N})", Options)] private static partial Regex Any();
    [GeneratedRegex(@"\b([\w-]+)\.(?=[a-z]{1,5}\b)", Options)] private static partial Regex Dots();
    [GeneratedRegex(@"\b([A-Z]{2,5})(s?)\b", RegexOptions.CultureInvariant)] private static partial Regex Initials();
    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])|(?<=\p{L})(?=\d)|(?<=\d)(?=\p{L})|_", RegexOptions.CultureInvariant)] private static partial Regex Joints();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();

    /// `knows`: whether the voice can say a word as it is written.
    public static string Of(string text, Func<string, bool> knows)
    {
        static string Unit(string u, bool isOne) => u.ToLowerInvariant() switch
        {
            "%" => "percent", "°c" => isOne ? "degree Celsius" : "degrees Celsius", "°f" => isOne ? "degree Fahrenheit" : "degrees Fahrenheit", "°" => isOne ? "degree" : "degrees", "gb" => isOne ? "gigabyte" : "gigabytes", "mb" => isOne ? "megabyte" : "megabytes",
            "kb" => isOne ? "kilobyte" : "kilobytes", "tb" => isOne ? "terabyte" : "terabytes", "km/h" => "kilometers per hour", "km" => isOne ? "kilometer" : "kilometers", "cm" => isOne ? "centimeter" : "centimeters", "mm" => isOne ? "millimeter" : "millimeters",
            "kg" => isOne ? "kilogram" : "kilograms", "ms" => isOne ? "millisecond" : "milliseconds", "px" => isOne ? "pixel" : "pixels", _ => "times",
        };
        text = text.Normalize(NormalizationForm.FormKC).Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace("&", " and ").Replace("…", ". ").Replace(" – ", ", ").Replace(" — ", ", ").Replace("—", ", ");
        text = Minus().Replace(text, "minus ");
        text = Version().Replace(text, m => string.Join(" point ", m.Value.Split('.').Select(p => p.Length < 10 ? Number(long.Parse(p)) : Digits(p))));
        text = Money().Replace(text, m =>
        {
            var name = m.Groups[1].Value switch { "$" => "dollar", "€" => "euro", _ => "pound" };
            var amount = m.Groups[2].Value.Replace(",", "");
            if (m.Groups[3].Success) return $"{Amount(amount)}{m.Groups[3].Value} {name}s";
            var parts = amount.Split('.');
            var whole = $"{Amount(parts[0])} {name}{(parts[0] == "1" ? "" : "s")}";
            return parts.Length == 2 && parts[1].Length == 2 && parts[1] != "00" ? $"{whole} and {Number(int.Parse(parts[1]))}" : parts.Length == 2 && parts[1] != "00" ? $"{Amount(amount)} {name}s" : whole;
        });
        text = Time().Replace(text, m =>
        {
            int hour = int.Parse(m.Groups[1].Value), minute = int.Parse(m.Groups[2].Value);
            var half = m.Groups[3].Success ? m.Groups[3].Value[0] is 'a' or 'A' ? " A M" : " P M" : "";
            return minute == 0 ? half.Length > 0 ? Number(hour) + half : Number(hour) + (hour is > 0 and <= 12 ? " o'clock" : " hundred hours") : $"{Number(hour)} {(minute < 10 ? "oh " : "")}{Number(minute)}{half}";
        });
        text = Ordinals().Replace(text, m => Ordinal(int.Parse(m.Groups[1].Value)));
        text = Units().Replace(text, m => $"{Amount(m.Groups[1].Value)} {Unit(m.Groups[2].Value, m.Groups[1].Value == "1")}");
        text = Long().Replace(text, m => Digits(m.Value));
        text = Years().Replace(text, m => Year(int.Parse(m.Value)));
        text = Dots().Replace(text, m => m.Groups[1].Value.Length > 1 && !m.Groups[1].Value.All(char.IsAsciiDigit) ? m.Groups[1].Value + " dot " : m.Value);
        // Words with small and capital letters or digits in them: "OneDrive", "utf8", "auth_test".
        text = string.Join(' ', text.Split(' ').Select(w => knows(w.Trim('.', ',', '!', '?', ':', ';', '"', '(', ')', '\'')) ? w : Joints().Replace(w, " ")));
        text = Any().Replace(text, m => Amount(m.Value));
        // Letters that are no word are said one by one.
        text = Initials().Replace(text, m => knows(m.Value) ? m.Value : string.Join(' ', m.Groups[1].Value.ToCharArray()) + (m.Groups[2].Length > 0 ? "'s" : ""));
        text = new string([.. text.Select(c => char.IsLetter(c) || char.IsWhiteSpace(c) || ".,!?;:'\"-".Contains(c) ? c : ' ')]);
        return Space().Replace(text, " ").Trim();
    }

    // MARK: Sentences

    [GeneratedRegex(@"(?<=[.!?。！？…][""'”’)\]]*)\s+|(?<=[。！？])|\n+")] private static partial Regex Ends();
    private static readonly HashSet<string> shortened = new(StringComparer.OrdinalIgnoreCase) { "e.g.", "i.e.", "etc.", "vs.", "mr.", "mrs.", "ms.", "dr.", "prof.", "st.", "no.", "approx.", "ca.", "fig.", "vol.", "inc.", "ltd.", "jr.", "sr.", "a.m.", "p.m.", "u.s.", "u.k." };

    /// One after the other, so that the first is heard while the others are being made. Very short ones stay with their neighbour.
    public static IReadOnlyList<string> Sentences(string text)
    {
        var all = new List<string>();
        foreach (var piece in Ends().Split(text).Select(p => p.Trim()).Where(p => p.Length > 0))
        {
            var last = all.Count > 0 ? all[^1] : "";
            var word = last.Split(' ')[^1].TrimStart('(', '"', '“');
            // "Dr." and "1." belong to what follows them.
            if (all.Count > 0 && (shortened.Contains(word) || word.Length <= 3 && word.EndsWith('.') && word[..^1].All(char.IsDigit) || word.Length == 2 && char.IsLetter(word[0]) && word[0] != 'I' && word[1] == '.' || last.Length < 12)) all[^1] = last + " " + piece;
            else all.Add(piece);
        }
        // Nothing is heard until the first one is made, so a long one begins at its first pause.
        if (all.Count > 0 && all[0].Length > 60 && all[0].IndexOf(", ", 15, StringComparison.Ordinal) is > 0 and var pause && all[0].Length - pause > 15)
        {
            var first = all[0];
            all[0] = first[..(pause + 1)];
            all.Insert(1, first[(pause + 2)..]);
        }
        return all;
    }
}
