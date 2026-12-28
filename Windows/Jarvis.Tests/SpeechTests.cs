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

public sealed class SpeechTests
{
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
