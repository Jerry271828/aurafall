using Jarvis.Core;
using NAudio.Wave;

namespace Jarvis.App;

/// Reads answers aloud, sentence by sentence: the first is heard while the others are being made. Whoever makes the sound, Jarvis plays it, so it is quiet at once when stopped.
internal sealed class ReplyVoice(Func<string, CancellationToken, (float[] Sound, int Rate)> make, Func<IWavePlayer>? player = null) : ISpeaker, IDisposable
{
    private readonly Func<IWavePlayer> makePlayer = player ?? (() => new WaveOutEvent { DesiredLatency = 150 });
    private readonly Lock guard = new();
    private CancellationTokenSource? turn;
    private IWavePlayer? playing;

    /// Speaking began or ended. On any thread.
    public event Action<bool>? Speaking;
    public bool IsSpeaking { get { lock (guard) return turn is not null; } }

    /// What is still to be played. Silence as long as more is on its way.
    private sealed class Queue(int rate) : IWaveProvider
    {
        private readonly Lock guard = new();
        private readonly Queue<byte[]> parts = new();
        private int at;
        private bool isWhole;
        public WaveFormat WaveFormat { get; } = new(rate, 16, 1);
        public void Add(byte[] sound) { lock (guard) if (sound.Length > 0) parts.Enqueue(sound); }
        public void End() { lock (guard) isWhole = true; }
        public int Read(byte[] buffer, int offset, int count)
        {
            lock (guard)
            {
                int given = 0;
                while (given < count && parts.TryPeek(out var part))
                {
                    int n = Math.Min(count - given, part.Length - at);
                    Array.Copy(part, at, buffer, offset + given, n);
                    (given, at) = (given + n, at + n);
                    if (at == part.Length) { parts.Dequeue(); at = 0; }
                }
                if (given == count || isWhole) return given;
                Array.Clear(buffer, offset + given, count - given);
                return count;
            }
        }
    }

    public void Speak(string text)
    {
        Stop();
        var now = new CancellationTokenSource();
        lock (guard) turn = now;
        Speaking?.Invoke(true);
        var stop = now.Token;
        _ = Task.Run(() =>
        {
            Queue? queue = null;
            try
            {
                foreach (var sentence in SpeakableText.Sentences(text))
                {
                    stop.ThrowIfCancellationRequested();
                    var (sound, rate) = make(sentence, stop);
                    if (sound.Length == 0) continue;
                    if (queue is null)
                    {
                        queue = new(rate);
                        queue.Add(Wave.ToPcm16(sound));
                        lock (guard)
                        {
                            if (turn != now) return;   // stopped meanwhile
                            var speakers = playing = makePlayer();
                            speakers.Init(queue);
                            speakers.PlaybackStopped += (_, _) => Ended(now);
                            speakers.Play();
                        }
                    }
                    else queue.Add(Wave.ToPcm16(sound));
                }
                if (queue is null) Ended(now);
            }
            // Stopped, or no speakers: then it stays in the bar.
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or NAudio.MmException or System.ComponentModel.Win32Exception or PlatformNotSupportedException or IOException) { if (queue is null) Ended(now); }
            finally { queue?.End(); }
        });
    }

    private void Ended(CancellationTokenSource which)
    {
        IWavePlayer? done;
        lock (guard)
        {
            if (turn != which) return;
            (done, playing, turn) = (playing, null, null);
        }
        done?.Dispose();
        Speaking?.Invoke(false);
    }

    /// Quiet at once: the player stops, and what is still being made is dropped.
    public void Stop()
    {
        IWavePlayer? done;
        CancellationTokenSource? was;
        lock (guard) (was, done, turn, playing) = (turn, playing, null, null);
        if (was is null) return;
        was.Cancel();
        done?.Stop();
        done?.Dispose();
        Speaking?.Invoke(false);
    }

    public void Dispose() => Stop();
}
