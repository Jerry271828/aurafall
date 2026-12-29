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

    public static byte[] ToPcm16(ReadOnlySpan<float> samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2 * i), (short)Math.Clamp(samples[i] * 32767f, -32768, 32767));
        return bytes;
    }

    /// A WAV file with 16-bit samples, mono.
    public static byte[] Write(ReadOnlySpan<float> samples, int rate) => Write(ToPcm16(samples), rate);
    public static byte[] Write(byte[] pcm, int rate)
    {
        var file = new byte[44 + pcm.Length];
        var span = file.AsSpan();
        void Text(int at, string word) => System.Text.Encoding.ASCII.GetBytes(word).CopyTo(file, at);
        Text(0, "RIFF"); Text(8, "WAVE"); Text(12, "fmt "); Text(36, "data");
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], file.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], rate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], pcm.Length);
        pcm.CopyTo(file, 44);
        return file;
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

    public static float[] Resample(float[] samples, int rate) => Resample(samples, rate, Rate);
    public static float[] Resample(float[] samples, int rate, int wanted)
    {
        if (rate == wanted || samples.Length == 0) return samples;
        if (rate > wanted) return Lowered(samples, rate, wanted);
        // Upwards, straight lines between the samples are plenty for speech.
        var result = new float[(int)((long)samples.Length * wanted / rate)];
        for (int i = 0; i < result.Length; i++)
        {
            double at = (double)i * rate / wanted;
            int left = (int)at;
            float right = left + 1 < samples.Length ? samples[left + 1] : samples[left];
            result[i] = (float)(samples[left] + (right - samples[left]) * (at - left));
        }
        return result;
    }

    /// To a lower rate. What is too high for it has to go first: left in, it comes back as other sounds, and "shopping" is heard as "sopping".
    private static float[] Lowered(float[] samples, int rate, int wanted)
    {
        const int reach = 12;   // zero crossings on each side
        double step = (double)rate / wanted, cut = 0.95 / step, half = reach / cut;
        var result = new float[(int)((long)samples.Length * wanted / rate)];
        Parallel.For(0, result.Length, i =>
        {
            double at = i * step, sum = 0, weight = 0;
            for (int n = Math.Max(0, (int)Math.Ceiling(at - half)); n <= Math.Min(samples.Length - 1, (int)(at + half)); n++)
            {
                double x = n - at, w = 0.5 + 0.5 * Math.Cos(Math.PI * x / half), y = Math.PI * x * cut, s = Math.Abs(y) < 1e-9 ? w : w * Math.Sin(y) / y;
                sum += samples[n] * s;
                weight += s;
            }
            result[i] = (float)(sum / weight);
        });
        return result;
    }

    /// How loud it is at its loudest, from 0 to 1. Windows hands out silence when it doesn't let an app use the microphone.
    public static float Peak(float[] samples) => samples.Length == 0 ? 0 : samples.Max(Math.Abs);
}
