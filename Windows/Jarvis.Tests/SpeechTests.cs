using System.Buffers.Binary;
using Jarvis.Core;
using Jarvis.Speech;

namespace Jarvis.Tests;

/// Runs only where the model is, as it is too big to fetch for every test run: JARVIS_SPEECH_MODELS is a folder that has it,
/// JARVIS_SPEECH_SAMPLES one with computer-made speech, a .wav and a .txt with what it says for each. Shown as skipped otherwise.
public sealed class SpeechFactAttribute : FactAttribute
{
    public SpeechFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("JARVIS_SPEECH_MODELS") is not { Length: > 0 }) Skip = "No speech model here (JARVIS_SPEECH_MODELS).";
    }
}

public sealed class SpeechTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// The recognizer misses a last word that ends with the recording, so there is a moment of quiet around it, as with people.
    private static float[] Quiet(float[] speech) => [.. new float[Wave.Rate / 4], .. speech, .. new float[Wave.Rate / 2]];

    /// What the natural voice says has to be understood by the recognizer, which has never heard of it. Names and words it has no entry for are the hard part.
    [SpeechFact] public async Task TheNaturalVoiceIsUnderstood()
    {
        var store = new ModelStore(Models);
        using var ears = Recognizer.Load(store, SpeechModel.English)!;
        using var voice = NaturalVoice.Load(store) ?? throw new InvalidOperationException("The voice isn't in " + Models);
        (string Text, string Heard)[] plain =
        [
            ("I opened your notes and added the shopping list.", "I opened your notes and added the shopping list."),
            ("All of the tests passed, and one was skipped.", "All of the tests passed and one was skipped."),
            ("The printer is offline. Shall I save it as a file instead?", "The printer is offline shall I save it as a file instead"),
            ("I couldn't send it, because the internet went away.", "I couldn't send it because the internet went away"),
            ("Your calendar is free for the rest of the day.", "Your calendar is free for the rest of the day"),
            ("Notepad is on the left half and the browser is on the right.", "Notepad is on the left half and the browser is on the right"),
        ];
        int wrong = 0, all = 0;
        foreach (var (id, _, _) in NaturalVoice.Voices)
            foreach (var (text, wanted) in plain)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var sound = voice.Say(text, id, 1);
                output.WriteLine($"{id}: {clock.Elapsed.TotalSeconds:0.0} s to make {(double)sound.Length / voice.Rate:0.0} s");
                foreach (var speed in new[] { 1, 1.5 })
                {
                    all++;
                    var heard = await ears.Recognize(Quiet(Wave.Resample(Tempo.Change(sound, speed, voice.Rate), voice.Rate)), default);
                    if (Plain(heard) != Plain(wanted)) { wrong++; output.WriteLine($"{id} {speed}: {text} → {heard}"); }
                }
            }
        Assert.True(wrong <= 3, $"{wrong} of {all} sentences weren't understood");
    }

    [SpeechFact] public async Task TheNaturalVoiceSaysNamesAndNumbers()
    {
        var store = new ModelStore(Models);
        using var ears = Recognizer.Load(store, SpeechModel.English)!;
        using var voice = NaturalVoice.Load(store)!;
        (string Text, string Part)[] hard =
        [
            ("It costs $19.99 and arrives on the 3rd.", "third"), ("212 tests passed in 14 seconds.", "seconds"), ("The meeting is at 3:45 pm.", "meeting"), ("The download is at 72% now.", "percent"), ("I found it in auth.ts, on line 40.", "line"),
            ("Jarvis saved it on GitHub.", "saved"), ("The API returned a PDF.", "returned"), ("I sent Jerry the screenshot.", "screenshot"), ("npm install has finished on localhost.", "finished"), ("Spotify is playing on your PC.", "playing"),
        ];
        var missing = new List<string>();
        foreach (var (text, part) in hard)
        {
            var heard = await ears.Recognize(Quiet(Wave.Resample(voice.Say(text, NaturalVoice.Voices[0].Id, 1), voice.Rate)), default);
            output.WriteLine($"{text} [{SpeakableText.Of(text, voice.Knows)}] → {heard}");
            if (!heard.Contains(part, StringComparison.OrdinalIgnoreCase)) missing.Add(text);
        }
        Assert.True(missing.Count <= 1, string.Join("; ", missing));
        Assert.Empty(voice.Say("🙂 …", NaturalVoice.Voices[0].Id, 1));
    }

    private static string Models => Environment.GetEnvironmentVariable("JARVIS_SPEECH_MODELS")!;

    private static readonly string[] numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];
    /// Spaces, punctuation and capitals don't count: "note pad" and "Notepad." are the same here, and so are "ten" and "10", "example dot com" and "example.com".
    private static string Plain(string text) =>
        string.Concat(text.ToLowerInvariant().Split((char[])[' ', ',', '.', '?', '!'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w != "dot").Select(w => Array.IndexOf(numbers, w) is >= 0 and var n ? n.ToString() : w).SelectMany(w => w.Where(char.IsLetterOrDigit)));

    [SpeechFact] public async Task UnderstandsComputerVoices()
    {
        var samples = Environment.GetEnvironmentVariable("JARVIS_SPEECH_SAMPLES") ?? throw new InvalidOperationException("JARVIS_SPEECH_SAMPLES is missing.");
        using var recognizer = Recognizer.Load(new ModelStore(Models), SpeechModel.English) ?? throw new InvalidOperationException("The model isn't in " + Models);
        var files = Directory.GetFiles(samples, "*.wav").Order().ToList();
        Assert.True(files.Count >= 5, "Too few samples.");
        var wrong = new List<string>();
        foreach (var file in files)
        {
            var said = File.ReadAllText(Path.ChangeExtension(file, "txt")).Trim();
            var heard = await recognizer.Recognize(Wave.Read(File.ReadAllBytes(file)), default);
            if (Plain(heard) != Plain(said)) wrong.Add($"\"{said}\" became \"{heard}\"");
        }
        // Computer voices are clear, so nearly all must be right. People will do worse.
        Assert.True(wrong.Count <= files.Count / 6, string.Join("\n", wrong));
    }

    /// The sound that says it listens is heard by the microphone too, while the user may already be talking.
    [SpeechFact] public async Task TheStartSoundIsNoWord()
    {
        var store = new ModelStore(Models);
        using var ears = Recognizer.Load(store, SpeechModel.English)!;
        using var voice = NaturalVoice.Load(store)!;
        var chime = Wave.Resample(Chime.Samples(isBeginning: true), Chime.Rate);
        var alone = await ears.Recognize([.. chime.Select(s => s * 0.4f), .. new float[Wave.Rate]], default);
        output.WriteLine("The sound alone: " + alone);
        var said = Wave.Resample(voice.Say("Please open the calendar and show me tomorrow.", NaturalVoice.Voices[0].Id, 1), voice.Rate);
        foreach (int after in new[] { 0, Wave.Rate / 5 })
        {
            var both = new float[after + said.Length + Wave.Rate / 2];
            said.CopyTo(both, after);
            for (int i = 0; i < chime.Length; i++) both[i] += chime[i] * 0.4f;   // as loud as speakers near a microphone
            var heard = await ears.Recognize(both, default);
            output.WriteLine($"{after}: {heard}");
            Assert.Equal(Plain("Please open the calendar and show me tomorrow."), Plain(heard));
        }
    }

    [SpeechFact] public async Task SilenceSaysLittle()
    {
        using var recognizer = Recognizer.Load(new ModelStore(Models), SpeechModel.English)!;
        var heard = await recognizer.Recognize(new float[Wave.Rate * 2], default);
        Assert.True(Plain(heard).Length <= 12, heard);
        Assert.Equal(Plain("Open example dot com, and wait ten minutes."), Plain("open example.com and wait 10 minutes"));
    }

    [SpeechFact] public async Task AStoppedRecognitionSaysNothing()
    {
        using var recognizer = Recognizer.Load(new ModelStore(Models), SpeechModel.English)!;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => recognizer.Recognize(new float[Wave.Rate], new CancellationToken(true)));
    }

    [Fact] public void WithoutTheModelThereIsNoRecognizer() => Assert.Null(Recognizer.Load(new ModelStore(Path.Combine(Path.GetTempPath(), "jarvis-nothing-" + Guid.NewGuid())), SpeechModel.English));

    private static byte[] WavFile(short[] samples, int rate, int channels)
    {
        var bytes = new byte[44 + samples.Length * 2];
        "RIFF"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        "WAVEfmt "u8.CopyTo(bytes.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), rate * channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), (short)(channels * 2));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 16);
        "data"u8.CopyTo(bytes.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), samples.Length * 2);
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(44 + 2 * i), samples[i]);
        return bytes;
    }

    [Fact] public void ReadsWavFilesOfAnyRate()
    {
        // One second of stereo at 48 kHz, louder on the left.
        var stereo = Enumerable.Range(0, 48000).SelectMany(_ => new short[] { 16384, 0 }).ToArray();
        var mono = Wave.Read(WavFile(stereo, 48000, 2));
        Assert.Equal(Wave.Rate, mono.Length);
        Assert.All(mono, s => Assert.Equal(0.25f, s, 3));
        Assert.Equal(0.25f, Wave.Peak(mono), 3);
        Assert.Equal(Wave.Rate, Wave.Read(WavFile(new short[Wave.Rate], Wave.Rate, 1)).Length);
        Assert.Throws<InvalidDataException>(() => Wave.Read([1, 2, 3]));
        Assert.Equal(0, Wave.Peak([]));
    }
}
