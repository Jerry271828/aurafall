using Jarvis.Core;
using NAudio.Wave;

namespace Jarvis.App;

/// Short sounds of Jarvis's own.
internal sealed class Sounds : IDisposable
{
    private static readonly byte[] begin = Wave.Write(Core.Chime.Samples(isBeginning: true), Core.Chime.Rate), end = Wave.Write(Core.Chime.Samples(isBeginning: false), Core.Chime.Rate);
    private readonly Lock guard = new();
    private WaveOutEvent? player;

    /// Not on the thread of the bar, which the first sound would hold up. Without speakers it stays silent.
    public void Chime(bool isBeginning) => Task.Run(() =>
    {
        lock (guard)
        {
            player?.Dispose();
            player = null;
            try
            {
                var now = new WaveOutEvent { DesiredLatency = 100 };
                player = now;
                now.Init(new WaveFileReader(new MemoryStream(isBeginning ? begin : end)));
                now.Play();
            }
            catch (Exception e) when (e is NAudio.MmException or InvalidOperationException) { }
        }
    });

    /// A recording a phone packed as AAC, as the recognizer takes it. Null if it isn't one, or this Windows can't unpack it.
    public static float[]? Unpack(byte[] aac)
    {
        // Windows recognises this kind of file by its name, so it needs one for a moment.
        var file = Path.Combine(Path.GetTempPath(), $"jarvis-{Guid.NewGuid():N}.aac");
        try
        {
            File.WriteAllBytes(file, aac);
            using var reader = new MediaFoundationReader(file);
            if (reader.TotalTime > TimeSpan.FromSeconds(65)) return new float[70 * Wave.Rate];   // too long, and told so
            var samples = new List<float>();
            var source = reader.ToSampleProvider();
            var buffer = new float[source.WaveFormat.SampleRate * source.WaveFormat.Channels];
            for (int read; (read = source.Read(buffer, 0, buffer.Length)) > 0 && samples.Count < 70 * source.WaveFormat.SampleRate;)
                for (int i = 0; i + source.WaveFormat.Channels <= read; i += source.WaveFormat.Channels) samples.Add(Enumerable.Range(0, source.WaveFormat.Channels).Average(c => buffer[i + c]));
            return Wave.Resample([.. samples], source.WaveFormat.SampleRate);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException or UnauthorizedAccessException or DllNotFoundException or ArgumentException or InvalidCastException) { return null; }
        finally { try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    public void Dispose() { lock (guard) { player?.Dispose(); player = null; } }
}
