using Jarvis.Core;
using SherpaOnnx;

namespace Jarvis.Speech;

/// Turns English speech into text on this PC. Nothing of it leaves the PC.
public sealed class Recognizer : ISpeechToText, IDisposable
{
    private readonly OfflineRecognizer recognizer;
    private readonly Lock guard = new();
    private bool isOver;

    private Recognizer(OfflineRecognizer recognizer) => this.recognizer = recognizer;

    /// Loads the model, which takes about a second. Null: its files aren't there.
    public static Recognizer? Load(ModelStore store, SpeechModel model)
    {
        if (!store.Has(model)) return null;
        string Of(string name) => store.PathOf(model, model.Files.Single(f => f.Name == name));
        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Tokens = Of("tokens.txt");
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        config.ModelConfig.Moonshine.Preprocessor = Of("preprocess.onnx");
        config.ModelConfig.Moonshine.Encoder = Of("encode.int8.onnx");
        config.ModelConfig.Moonshine.UncachedDecoder = Of("uncached_decode.int8.onnx");
        config.ModelConfig.Moonshine.CachedDecoder = Of("cached_decode.int8.onnx");
        return new(new OfflineRecognizer(config));
    }

    public Task<string> Recognize(float[] samples, CancellationToken stop) => Task.Run(() =>
    {
        stop.ThrowIfCancellationRequested();
        lock (guard)
        {
            ObjectDisposedException.ThrowIf(isOver, this);
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(Wave.Rate, samples);
            recognizer.Decode(stream);
            stop.ThrowIfCancellationRequested();
            return stream.Result.Text.Trim();
        }
    }, stop);

    public void Dispose()
    {
        lock (guard)
        {
            if (isOver) return;
            isOver = true;
            recognizer.Dispose();
        }
    }
}
