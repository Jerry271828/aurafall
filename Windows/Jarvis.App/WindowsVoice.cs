using System.Speech.Synthesis;
using Jarvis.Core;

namespace Jarvis.App;

/// The voices that come with Windows. Nothing to download, and nothing that is said leaves the PC.
internal sealed class WindowsVoice : ISpeaker, IDisposable
{
    private readonly SpeechSynthesizer voice = new();
    private bool hasOutput;

    /// Speaking began or ended. On the thread the voice uses, not on the bar's.
    public event Action<bool>? Speaking;

    /// `output`: where the sound goes instead of the speakers. Only tests set it.
    public WindowsVoice(string name, Stream? output = null)
    {
        if (output is not null) { voice.SetOutputToWaveStream(output); hasOutput = true; }
        Choose(name);
        voice.SpeakStarted += (_, _) => Speaking?.Invoke(true);
        voice.SpeakCompleted += (_, _) => Speaking?.Invoke(false);
    }

    public static IReadOnlyList<string> Names()
    {
        using var all = new SpeechSynthesizer();
        return [.. all.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name)];
    }

    /// Empty, or one that isn't there any more: Windows' default voice.
    public void Choose(string name)
    {
        if (name.Length > 0 && voice.GetInstalledVoices().Any(v => v.Enabled && v.VoiceInfo.Name == name)) voice.SelectVoice(name);
    }

    public bool IsSpeaking => voice.State == SynthesizerState.Speaking;

    public void Speak(string text)
    {
        voice.SpeakAsyncCancelAll();
        try
        {
            // Picked when it speaks, so that headphones plugged in later are used.
            if (!hasOutput) voice.SetOutputToDefaultAudioDevice();
            voice.SpeakAsync(text);
        }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception) { }   // no speakers: then it stays in the bar
    }

    public void Stop() => voice.SpeakAsyncCancelAll();

    public void Dispose()
    {
        voice.SpeakAsyncCancelAll();
        voice.Dispose();
    }
}
