using System.Buffers.Binary;

namespace Jarvis.Core;

/// Turns speech into text. Samples are mono, at `Wave.Rate`, between -1 and 1.
public interface ISpeechToText
{
    Task<string> Recognize(float[] samples, CancellationToken stop);
}

/// Sound as the speech model takes it.
public static class Wave
{
    public const int Rate = 16000;

    /// 16-bit samples as they come from the microphone.
    public static float[] FromPcm16(ReadOnlySpan<byte> bytes)
    {
        var samples = new float[bytes.Length / 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes[(2 * i)..]) / 32768f;
        return samples;
    }

    /// A WAV file with 16-bit samples, at any rate, mono or stereo. Brought to mono at `Rate`.
    public static float[] Read(byte[] file)
    {
        var span = file.AsSpan();
        if (span.Length < 12 || !span[..4].SequenceEqual("RIFF"u8) || !span[8..12].SequenceEqual("WAVE"u8)) throw new InvalidDataException("Not a WAV file.");
        int channels = 0, rate = 0, bits = 0, at = 12;
        while (at + 8 <= span.Length)
        {
            var id = span.Slice(at, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(span[(at + 4)..]);
            var body = span.Slice(at + 8, Math.Min(size, span.Length - at - 8));
            if (id.SequenceEqual("fmt "u8))
            {
                if (BinaryPrimitives.ReadInt16LittleEndian(body) is not (1 or -2)) throw new InvalidDataException("Only plain PCM.");
                channels = BinaryPrimitives.ReadInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadInt16LittleEndian(body[14..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (bits != 16 || channels < 1) throw new InvalidDataException("Only 16-bit samples.");
                var all = FromPcm16(body);
                var mono = new float[all.Length / channels];
                for (int i = 0; i < mono.Length; i++) { float sum = 0; for (int c = 0; c < channels; c++) sum += all[i * channels + c]; mono[i] = sum / channels; }
                return Resample(mono, rate);
            }
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException("The WAV file has no sound in it.");
    }

    /// Straight lines between the samples: plenty for speech.
    public static float[] Resample(float[] samples, int rate)
    {
        if (rate == Rate || samples.Length == 0) return samples;
        var result = new float[(int)((long)samples.Length * Rate / rate)];
        for (int i = 0; i < result.Length; i++)
        {
            double at = (double)i * rate / Rate;
            int left = (int)at;
            float right = left + 1 < samples.Length ? samples[left + 1] : samples[left];
            result[i] = (float)(samples[left] + (right - samples[left]) * (at - left));
        }
        return result;
    }

    /// How loud it is at its loudest, from 0 to 1. Windows hands out silence when it doesn't let an app use the microphone.
    public static float Peak(float[] samples) => samples.Length == 0 ? 0 : samples.Max(Math.Abs);
}
