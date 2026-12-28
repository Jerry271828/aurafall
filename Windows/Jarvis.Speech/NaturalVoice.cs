using Jarvis.Core;
using SherpaOnnx;

namespace Jarvis.Speech;

/// Kokoro, a natural-sounding voice that runs on this PC. No text is sent anywhere. The same voices as on the Mac.
public sealed class NaturalVoice : IDisposable
{
    /// The names it goes by in the settings, and its place in the file.
    public static readonly (string Id, string Name, int Place)[] Voices = [("kokoro:af_heart", "Heart (natural)", 3), ("kokoro:af_bella", "Bella (natural)", 2), ("kokoro:am_michael", "Michael (natural)", 16)];
    public static bool Is(string voice) => Voices.Any(v => v.Id == voice);

    private readonly OfflineTts tts;
    private readonly HashSet<string> words;
    private readonly Lock guard = new();
    private bool isOver;

    private NaturalVoice(OfflineTts tts, HashSet<string> words) => (this.tts, this.words) = (tts, words);

    /// Takes a second or two. Null: its files aren't there.
    public static NaturalVoice? Load(ModelStore store)
    {
        var model = SpeechModel.Kokoro;
        if (!store.Has(model)) return null;
        string Of(string name) => store.PathOf(model, model.Files.Single(f => f.Name == name));
        var config = new OfflineTtsConfig { MaxNumSentences = 1 };
        config.Model.Kokoro.Model = Of("model.int8.onnx");
        config.Model.Kokoro.Voices = Of("voices.bin");
        config.Model.Kokoro.Tokens = Of("tokens.txt");
        config.Model.Kokoro.Lexicon = Of("lexicon-us-en.txt");
        config.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        var words = File.ReadLines(Of("lexicon-us-en.txt")).Select(l => l.IndexOf(' ') is > 0 and var at ? l[..at] : "").Where(w => w.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(new OfflineTts(config), words);
    }

    public int Rate => tts.SampleRate;
    /// Whether it can say this word as it is written.
    public bool Knows(string word) => words.Contains(word) || word.Contains('\'') && words.Contains(word[..word.IndexOf('\'')]);

    /// One sentence. Takes about a third of the time it lasts.
    public float[] Say(string sentence, string voice, double speed)
    {
        var text = SpeakableText.Of(sentence, Knows);
        if (!text.Any(char.IsLetter)) return [];
        int place = Voices.FirstOrDefault(v => v.Id == voice, Voices[0]).Place;
        lock (guard)
        {
            ObjectDisposedException.ThrowIf(isOver, this);
            var sound = tts.Generate(text, 1, place);
            float[] samples;
            try { samples = sound.Samples; } finally { sound.Dispose(); }
            // It could talk faster itself, but from 1.5 on it swallows words.
            return Tempo.Change(Tempo.WithoutLead(samples, tts.SampleRate), speed, tts.SampleRate);
        }
    }

    public void Dispose()
    {
        lock (guard)
        {
            if (isOver) return;
            isOver = true;
            tts.Dispose();
        }
    }
}
