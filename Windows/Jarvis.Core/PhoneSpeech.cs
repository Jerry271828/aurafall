using System.Buffers.Binary;
using System.Text;

namespace Jarvis.Core;

/// A reply as sound for a phone, which can have the beginning while the rest is still being made. Safe to use from any thread.
public sealed class PhoneSpeech
{
    public const int Rate = 24_000, Longest = 600;
    /// A phone starts to play once it has a little, so nothing longer is sent in one piece. Bytes.
    private const int Piece = Rate / 2;

    public string Id { get; }
    public string Phone { get; }
    public string Text { get; }
    private readonly Lock guard = new();
    private readonly MemoryStream sound = new();
    private readonly CancellationTokenSource stop = new();
    private TaskCompletionSource more = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool isOver, hasFailed;
    /// What the phone has to read with its own voice, as nothing could be made of it here.
    private string unread = "";

    /// `voice` turns a sentence into sound; it may take a while.
    public PhoneSpeech(string text, string phone, Func<string, CancellationToken, (float[] Sound, int Rate)> voice, string? id = null)
    {
        (Id, Phone, Text) = (id ?? Guid.NewGuid().ToString(), phone, text);
        _ = Task.Run(() =>
        {
            foreach (var sentence in SpeakableText.Sentences(SpokenReplies.Spoken(text, Longest)))
            {
                if (stop.IsCancellationRequested) break;
                if (hasFailed) { unread += " " + sentence; continue; }
                try
                {
                    var (made, rate) = voice(sentence, stop.Token);
                    lock (guard) sound.Write(Wave.ToPcm16(Wave.Resample(made, rate, Rate)));
                }
                catch (Exception e) when (e is not OutOfMemoryException) { (hasFailed, unread) = (true, sentence); }
                Wake();
            }
            unread = unread.Trim();
            isOver = true;
            Wake();
        });
    }

    public void Cancel() => stop.Cancel();
    private void Wake() => Interlocked.Exchange(ref more, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    /// All of it as a file, or null if that didn't work.
    public async Task<byte[]?> Whole(CancellationToken pass)
    {
        for (var next = Volatile.Read(ref more).Task; !Volatile.Read(ref isOver); next = Volatile.Read(ref more).Task) await Task.WhenAny(next, Task.Delay(200, pass));
        pass.ThrowIfCancellationRequested();
        lock (guard) return hasFailed || sound.Length == 0 ? null : Wave.Write(sound.ToArray(), Rate);
    }

    /// The pieces for a phone that has so many bytes of sound already: 1, the length, the sound. The last one begins with 0 and says what the phone has to read itself, mostly nothing.
    public async IAsyncEnumerable<byte[]> Pieces(long from, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken pass)
    {
        static byte[] Framed(byte kind, ReadOnlySpan<byte> content)
        {
            var piece = new byte[5 + content.Length];
            piece[0] = kind;
            BinaryPrimitives.WriteUInt32BigEndian(piece.AsSpan(1), (uint)content.Length);
            content.CopyTo(piece.AsSpan(5));
            return piece;
        }
        for (long at = Math.Max(0, from & ~1L); ;)
        {
            var next = Volatile.Read(ref more).Task;
            bool isLast = Volatile.Read(ref isOver);   // read before the sound, so that none of it is missed
            byte[] part;
            lock (guard) part = at < sound.Length ? sound.GetBuffer().AsSpan((int)at, (int)Math.Min(Piece, sound.Length - at)).ToArray() : [];
            if (part.Length > 0) { at += part.Length; yield return Framed(1, part); }
            else if (isLast) break;
            else await Task.WhenAny(next, Task.Delay(200, pass));
            pass.ThrowIfCancellationRequested();
        }
        yield return Framed(0, Encoding.UTF8.GetBytes(unread));
    }
}
