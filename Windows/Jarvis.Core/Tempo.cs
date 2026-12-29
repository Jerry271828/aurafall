namespace Jarvis.Core;

/// Speeds finished speech up or slows it down. The voice doesn't get higher or lower with it: pieces of a few hundredths of a second are laid closer together or further apart, where they fit best.
public static class Tempo
{
    public static float[] Change(float[] sound, double speed, int rate)
    {
        speed = Math.Clamp(speed, SettingsFile.Slowest, SettingsFile.Fastest);
        // Measured with the speech recognizer: other lengths swallow more words.
        int piece = rate * 40 / 1000, seam = rate * 10 / 1000, reach = rate * 8 / 1000, step = piece - seam;
        if (Math.Abs(speed - 1) < 0.01 || sound.Length < piece * 3) return sound;
        var result = new float[(int)(sound.Length / speed) + 2 * piece];
        Array.Copy(sound, result, piece);
        int written = piece, from = 0;
        for (int n = 1; ; n++)
        {
            int ideal = (int)(n * step * speed);
            if (ideal + reach + piece >= sound.Length) break;
            // What would have come next after the last piece is what the new one should begin like.
            int natural = from + step, best = ideal;
            double most = double.NegativeInfinity;
            for (int at = Math.Max(0, ideal - reach); at <= ideal + reach; at++)
            {
                double match = 0, strength = 1e-9;
                for (int i = 0; i < seam; i++) { match += sound[natural + i] * sound[at + i]; strength += sound[at + i] * sound[at + i]; }
                match /= Math.Sqrt(strength);
                if (match > most) (most, best) = (match, at);
            }
            for (int i = 0; i < seam; i++)
            {
                float blend = (float)i / seam;
                result[written - seam + i] = result[written - seam + i] * (1 - blend) + sound[best + i] * blend;
            }
            Array.Copy(sound, best + seam, result, written, step);
            written += step;
            from = best;
        }
        return result[..written];
    }

    /// Without the silence a voice begins with, for which the user would only wait.
    public static float[] WithoutLead(float[] sound, int rate)
    {
        int first = Array.FindIndex(sound, s => Math.Abs(s) > 0.01f);
        return first < 0 ? sound : sound[Math.Max(0, first - rate / 30)..];
    }
}
