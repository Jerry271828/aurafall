namespace Jarvis.Core;

/// Lengths of time in words.
public static class Spans
{
    /// A day, in minutes.
    public const int Longest = 1440;
    public static string Say(int minutes)
    {
        static string? Count(int n, string unit) => n == 0 ? null : $"{n} {unit}{(n == 1 ? "" : "s")}";
        return string.Join(" and ", new[] { Count(minutes / 60, "hour"), Count(minutes % 60, "minute") }.OfType<string>()) is { Length: > 0 } s ? s : "0 minutes";
    }
}
