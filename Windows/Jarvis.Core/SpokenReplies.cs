using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// A voice on this PC.
public interface ISpeaker
{
    /// Starts reading and returns at once. What was being read before is dropped.
    void Speak(string text);
    /// Silent at once.
    void Stop();
    bool IsSpeaking { get; }
}

/// Reads Jarvis's answers aloud when the user has switched that on. Everything here belongs to the thread of the bar.
public sealed partial class SpokenReplies(ISpeaker speaker, SettingsStore settings)
{
    /// About half a minute of speech: the rest is in the bar.
    public const int Longest = 400;

    /// A request is over and this is its answer.
    public void Answered(string reply)
    {
        if (!settings.Now.SpeaksReplies) return;
        var words = Spoken(reply);
        if (words.Length > 0) speaker.Speak(words);
    }

    /// Stop, Esc Esc, a new request, talking or taking over.
    public void Stop()
    {
        if (speaker.IsSpeaking) speaker.Stop();
    }

    [GeneratedRegex(@"https?://\S+")] private static partial Regex Links();
    [GeneratedRegex(@"`{3}.*?`{3}", RegexOptions.Singleline)] private static partial Regex Code();
    [GeneratedRegex(@"[*_`]+")] private static partial Regex Marks();
    [GeneratedRegex(@"[#>|]+")] private static partial Regex Lines();
    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")] private static partial Regex Named();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();

    /// What is said: without formatting, links or code, and cut at the end of a sentence.
    public static string Spoken(string reply, int longest = Longest)
    {
        var text = Code().Replace(reply, " ");
        text = Named().Replace(text, "$1");
        text = Links().Replace(text, "a link");
        text = Marks().Replace(text, "");
        text = Lines().Replace(text, " ");
        text = Space().Replace(text, " ").Trim();
        if (text.Length <= longest) return text;
        int end = text.LastIndexOfAny(['.', '!', '?', '。', '！', '？'], longest - 1);
        return end >= longest / 3 ? text[..(end + 1)] : text[..longest].TrimEnd() + "…";
    }
}
