namespace Jarvis.Core;

/// Three clear notes rising when it begins to listen, two falling when it stops.
public static class Chime
{
    public const int Rate = 44_100;
    private const float Length = 0.6f, Gap = 0.09f;
    /// In Hz. A speech detector takes lower ones for a voice.
    private static readonly float[] rising = [784, 1047, 1568], falling = [1047, 784];

    /// Short, because the microphone is on while it plays and the user may already be talking.
    public static float[] Samples(bool isBeginning)
    {
        var notes = isBeginning ? rising : falling;
        var sound = new float[(int)(Length * Rate)];
        for (int i = 0; i < sound.Length; i++)
            for (int n = 0; n < notes.Length; n++)
            {
                float time = (float)i / Rate - n * Gap, turn = 2 * MathF.PI * notes[n] * time;
                if (time >= 0) sound[i] += 0.3f * Math.Min(1, time / 0.008f) * MathF.Exp(-14 * time) * (MathF.Sin(turn) + 0.25f * MathF.Sin(2 * turn));
            }
        return sound;
    }
}
