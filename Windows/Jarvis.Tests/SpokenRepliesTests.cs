using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class SpokenRepliesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-test-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    private sealed class Voice : ISpeaker
    {
        public List<string> Said = [];
        public bool IsSpeaking { get; set; }
        public int Stops;
        public void Speak(string text) { Said.Add(text); IsSpeaking = true; }
        public void Stop() { IsSpeaking = false; Stops++; }
    }

    [Fact] public void SilentUntilSwitchedOn()
    {
        var settings = new SettingsStore(folder);
        var voice = new Voice();
        var replies = new SpokenReplies(voice, settings);
        Assert.False(settings.Now.SpeaksReplies);
        replies.Answered("Done.");
        Assert.Empty(voice.Said);
        settings.Change(s => s with { SpeaksReplies = true });
        replies.Answered("Done.");
        Assert.Equal(["Done."], voice.Said);
        replies.Stop();
        Assert.False(voice.IsSpeaking);
        replies.Answered("   ");
        Assert.Single(voice.Said);
    }

    [Fact] public void SaysWordsNotFormatting()
    {
        Assert.Equal("I opened example and the docs: a link", SpokenReplies.Spoken("I **opened** [example](https://example.com) and the `docs`: https://x.org/a?b=1"));
        Assert.Equal("Here it is: Done.", SpokenReplies.Spoken("Here it is:\n```\nrm -rf x\n```\nDone."));
        var many = string.Concat(Enumerable.Repeat("This is one sentence of a long answer. ", 30));
        var said = SpokenReplies.Spoken(many);
        Assert.True(said.Length <= SpokenReplies.Longest);
        Assert.EndsWith("answer.", said);
        Assert.EndsWith("…", SpokenReplies.Spoken(new string('a', 1000)));
    }
}
