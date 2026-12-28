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
