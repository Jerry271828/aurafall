using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class SoundTests
{
    [Theory]
    [InlineData("tell clawed code to run the tests", "tell Claude Code to run the tests")]
    [InlineData("open chat GPT", "open ChatGPT")]
    [InlineData("ask cloud to fix it", "ask Claude to fix it")]
    [InlineData("push it to git hub", "push it to GitHub")]
    [InlineData("open note pad and write a list", "open Notepad and write a list")]
    [InlineData("go to local host 3000", "go to localhost 3000")]
    [InlineData("tell codecs and claude to look", "tell Codex and Claude to look")]
    // What means what it says:
    [InlineData("close the window", "close the window")]
    [InlineData("open the clock app", "open the clock app")]
    [InlineData("save it in the cloud", "save it in the cloud")]
    [InlineData("the code is on the left", "the code is on the left")]
    public void NamesOfToolsArePutRight(string heard, string meant) => Assert.Equal(meant, HeardNames.Correct(heard));

    /// What is too high for a lower rate has to be gone, not come back as another sound; the rest stays as it is.
    [Theory] [InlineData(48000)] [InlineData(24000)] [InlineData(22050)]
    public void ALowerRateAddsNoSounds(int rate)
    {
        float[] Tone(double pitch) => [.. Enumerable.Range(0, rate).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * pitch * i / rate)))];
        static float Loud(float[] s) => MathF.Sqrt(s.Skip(500).SkipLast(500).Average(x => x * x));
        Assert.InRange(Loud(Wave.Resample(Tone(1000), rate)), 0.34f, 0.36f);
        Assert.InRange(Loud(Wave.Resample(Tone(5000), rate)), 0.33f, 0.36f);
        Assert.True(Loud(Wave.Resample(Tone(10500), rate)) < 0.01f);
        Assert.Equal(Wave.Rate, Wave.Resample(Tone(1000), rate).Length);
    }

    [Fact] public void ASoundSurvivesItsFile()
    {
        var chime = Chime.Samples(isBeginning: true);
        Assert.InRange(Wave.Peak(chime), 0.2f, 1f);
        Assert.NotEqual(chime.Take(20_000), Chime.Samples(isBeginning: false).Take(20_000));
        var back = Wave.Read(Wave.Write(Wave.Resample(chime, Chime.Rate), Wave.Rate));
        Assert.InRange(back.Length, (int)(0.59 * Wave.Rate), (int)(0.61 * Wave.Rate));
        Assert.InRange(Wave.Peak(back), 0.2f, 1f);
    }
}

public sealed class SpeakableTests
{
    private static readonly HashSet<string> known = new(StringComparer.OrdinalIgnoreCase) { "the", "git", "hub", "notepad", "ok", "it's", "drive", "one" };
    [Theory]
    [InlineData("It costs $19.99.", "It costs nineteen dollars and ninety-nine.")] [InlineData("$1 or €2.5 million", "one dollar or two point five million euros")]
    [InlineData("at 3:45 pm", "at three forty-five P M")] [InlineData("at 15:05", "at fifteen oh five")] [InlineData("at 9:00", "at nine o'clock")]
    [InlineData("72% of 1,250 files", "seventy-two percent of one thousand two hundred and fifty files")] [InlineData("1 GB and 20 MB", "one gigabyte and twenty megabytes")]
    [InlineData("since 1998, in 2026 and 2005", "since nineteen ninety-eight, in twenty twenty-six and two thousand and five")] [InlineData("the 3rd and 21st", "the third and twenty-first")] [InlineData("it is -5 °C", "it is minus five degrees Celsius")]
    [InlineData("call 0171 234 5678", "call zero one seven one two three four five six seven eight")] [InlineData("version 2.0.4", "version two point zero point four")]
    [InlineData("open auth.ts", "open auth dot ts")] [InlineData("on GitHub", "on Git Hub")] [InlineData("a PDF and two APIs", "a P D F and two A P I's")] [InlineData("OK, it’s “done”", "OK, it's \"done\"")] [InlineData("🙂", "")]
    public void IsSaidTheWayPeopleSayIt(string text, string said) => Assert.Equal(said, SpeakableText.Of(text, known.Contains));

    [Fact] public void SentencesAreReadOneByOne()
    {
        Assert.Equal(["I sent it to Dr. Lee at 3.5 percent.", "Shall I go on?", "Yes, do it!"], SpeakableText.Sentences("I sent it to Dr. Lee at 3.5 percent. Shall I go on? Yes, do it!"));
        Assert.Equal(["Done. The page is open now."], SpeakableText.Sentences("Done. The page is open now."));
        Assert.Equal(["第一句话在这里已经完整了。", "第二句。"], SpeakableText.Sentences("第一句话在这里已经完整了。第二句。"));
        Assert.Empty(SpeakableText.Sentences("  "));
        // What is waited for is short.
        Assert.Equal(["I opened your notes on the left,", "and the browser with the page you asked for is on the right."], SpeakableText.Sentences("I opened your notes on the left, and the browser with the page you asked for is on the right."));
    }

    [Theory] [InlineData(0.5)] [InlineData(0.75)] [InlineData(1.5)] [InlineData(2)]
    public void AnotherSpeedKeepsThePitch(double speed)
    {
        const int rate = 24000;
        var tone = Enumerable.Range(0, rate * 2).Select(i => 0.5f * MathF.Sin(2 * MathF.PI * 200 * i / rate)).ToArray();
        var changed = Tempo.Change(tone, speed, rate);
        Assert.InRange(changed.Length, tone.Length / speed * 0.96, tone.Length / speed * 1.04);
        int Crossings(float[] s) => s.Zip(s.Skip(1)).Count(p => p.First < 0 && p.Second >= 0);
        Assert.InRange(Crossings(changed) / (changed.Length / (double)rate), 194, 206);   // still 200 Hz
        Assert.InRange(changed.Max(), 0.4f, 0.56f);
        Assert.Same(tone, Tempo.Change(tone, 1, rate));
    }
}

public sealed class PronunciationTests
{
    private static readonly Pronunciation say = new(["open ˈ O p ᵊ n", "arrive ə ɹ ˈ I v", "return ɹ ə t ˈ ɜ ɹ n", "stop s t ˈ ɑ p", "finish f ˈ ɪ n ə ʃ", "wait w ˈ A t", "need n ˈ i d", "try t ɹ ˈ I", "box b ˈ ɑ k s", "make m ˈ A k", "door d ˈ ɔ ɹ", "way w ˈ A", "bell b ˈ ɛ l", "the ð i", "file f ˈ I l", "it ɪ t"]);
    private static string Of(string text) => string.Concat(say.Of(text));

    [Theory]
    [InlineData("opened", "ˈOpᵊnd")] [InlineData("arrives", "əɹˈIvz")] [InlineData("arrived", "əɹˈIvd")] [InlineData("returned", "ɹətˈɜɹnd")] [InlineData("stops", "stˈɑps")] [InlineData("stopped", "stˈɑpt")] [InlineData("stopping", "stˈɑpɪŋ")]
    [InlineData("finished", "fˈɪnəʃt")] [InlineData("finishes", "fˈɪnəʃᵻz")] [InlineData("waited", "wˈAɾᵻd")] [InlineData("waiting", "wˈAɾɪŋ")] [InlineData("needed", "nˈidᵻd")] [InlineData("tried", "tɹˈId")] [InlineData("tries", "tɹˈIz")]
    [InlineData("boxes", "bˈɑksᵻz")] [InlineData("making", "mˈAkɪŋ")] [InlineData("file's", "fˈIlz")]
    [InlineData("the file", "ðə fˈIl")] [InlineData("The opened file.", "ði ˈOpᵊnd fˈIl.")] [InlineData("I wait", "ˌI wˈAt")]
    [InlineData("doorway", "dˈɔɹwˌA")] [InlineData("P C", "pˈi sˈi")] [InlineData("npm", "ˈɛn pˈi ˈɛm")] [InlineData("PDF", "pˈi dˈi ˈɛf")] [InlineData("Jarvis", "ʤˈɑɹvɪs")]
    public void EndingsNamesAndLetters(string text, string sounds) => Assert.Equal(sounds, Of(text));

    /// Whatever it is, something is said: a word that is left out changes what a sentence means.
    [Theory] [InlineData("Zürich")] [InlineData("Kubernetes")] [InlineData("xkcd")] [InlineData("Eunchan")] [InlineData("brrr")] [InlineData("Nguyen's")] [InlineData("a")] [InlineData("Schwarzenegger")]
    public void NoWordIsLeftOut(string word)
    {
        var sounds = say.Of("it " + word + " it");
        Assert.Equal(3, string.Concat(sounds).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 3 ? 3 : 0);
        Assert.All(sounds, s => Assert.Contains(s, " .,!?ˈˌ" + "AIOQSTWYabcdefhijklmnopqrstuvwxyzæɑɐɒɔəɚɛɜɪɨʊʌᵊᵻɡŋɹɾʃʒʧʤθðɫː"));
    }
}
