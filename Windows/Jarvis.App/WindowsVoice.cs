using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using Jarvis.Core;

namespace Jarvis.App;

/// The voices that come with Windows. Nothing to download, and nothing that is said leaves the PC.
internal static class WindowsVoice
{
    public const int Rate = 22050;

    public static IReadOnlyList<string> Names()
    {
        using var all = new SpeechSynthesizer();
        return [.. all.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name)];
    }

    /// Windows counts speed in steps from -10 to 10, where 10 is three times as fast.
    internal static int Steps(double speed) => (int)Math.Round(Math.Clamp(10 * Math.Log(speed, 3), -10, 10));

    /// Makes the sound in memory. `name` empty, or one that isn't there any more: Windows' default voice.
    public static (float[] Sound, int Rate) Say(string text, string name, double speed, CancellationToken stop)
    {
        using var voice = new SpeechSynthesizer();
        if (name.Length > 0 && voice.GetInstalledVoices().Any(v => v.Enabled && v.VoiceInfo.Name == name)) voice.SelectVoice(name);
        voice.Rate = Steps(speed);
        using var sound = new MemoryStream();
        voice.SetOutputToAudioStream(sound, new SpeechAudioFormatInfo(Rate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
        voice.Speak(text);
        voice.SetOutputToNull();
        stop.ThrowIfCancellationRequested();
        return (Tempo.WithoutLead(Wave.FromPcm16(sound.ToArray()), Rate), Rate);
    }
}
