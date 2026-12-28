using System.Speech.Synthesis;
using Jarvis.Core;
using NAudio.Wave;

namespace Jarvis.App;

/// The voices that come with Windows. Nothing to download, and nothing that is said leaves the PC.
/// The voice writes its sound into memory and Jarvis plays it: stopping a player is immediate, stopping Windows' voice took up to a second.
internal sealed class WindowsVoice : ISpeaker, IDisposable
{
    private readonly Func<IWavePlayer> makePlayer;
    private readonly Lock guard = new();
    private string name;
    private int turn;
    private IWavePlayer? player;
    private SpeechSynthesizer? making;

    /// Speaking began or ended. On any thread.
    public event Action<bool>? Speaking;

    /// `player`: what plays the sound; tests give their own.
    public WindowsVoice(string name, Func<IWavePlayer>? player = null) => (this.name, makePlayer) = (name, player ?? (() => new WaveOutEvent { DesiredLatency = 150 }));

    public static IReadOnlyList<string> Names()
    {
        using var all = new SpeechSynthesizer();
        return [.. all.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name)];
    }

    /// Empty, or one that isn't there any more: Windows' default voice. Counts from the next answer on.
    public void Choose(string name) => this.name = name;

    public bool IsSpeaking { get { lock (guard) return making is not null || player is not null; } }

    public void Speak(string text)
    {
        Stop();
        int now;
        var voice = new SpeechSynthesizer();
        lock (guard) { now = ++turn; making = voice; }
        Speaking?.Invoke(true);
        _ = Task.Run(() =>
        {
            var sound = new MemoryStream();
            try
            {
                if (name.Length > 0 && voice.GetInstalledVoices().Any(v => v.Enabled && v.VoiceInfo.Name == name)) voice.SelectVoice(name);
                voice.SetOutputToWaveStream(sound);
                voice.Speak(text);
                sound.Position = 0;
                lock (guard)
                {
                    if (turn != now) return;   // stopped meanwhile
                    making = null;
                    var playing = makePlayer();
                    playing.Init(new WaveFileReader(sound));
                    playing.PlaybackStopped += (_, _) => Ended(now, playing);
                    player = playing;
                    playing.Play();
                }
            }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or NAudio.MmException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
            {
                Ended(now, null);   // stopped, or no speakers: then it stays in the bar
            }
            finally { voice.Dispose(); }
        });
    }

    private void Ended(int which, IWavePlayer? playing)
    {
        lock (guard)
        {
            if (turn != which) return;
            if (playing is not null && player != playing) return;
            (making, player) = (null, null);
        }
        playing?.Dispose();
        Speaking?.Invoke(false);
    }

    /// Quiet at once: the player stops, and what is still being made is dropped.
    public void Stop()
    {
        IWavePlayer? playing;
        SpeechSynthesizer? voice;
        bool was;
        lock (guard)
        {
            was = making is not null || player is not null;
            turn++;
            (playing, voice, player, making) = (player, making, null, null);
        }
        playing?.Stop();
        playing?.Dispose();
        try { voice?.SpeakAsyncCancelAll(); } catch (ObjectDisposedException) { }
        if (was) Speaking?.Invoke(false);
    }

    public void Dispose() => Stop();
}
