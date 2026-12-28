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

    public void Dispose() { lock (guard) { player?.Dispose(); player = null; } }
}
