using Jarvis.Core;
using NAudio.Wave;

namespace Jarvis.App;

/// The default microphone of Windows, at the rate the speech model takes. On only between Start and Stop; what it hears stays in memory and is handed over once.
internal sealed class Microphone : IMicrophone, IDisposable
{
    private readonly Lock guard = new();
    private WaveInEvent? input;
    private MemoryStream? heard;
    private ManualResetEventSlim? ended;

    public void Start()
    {
        Stop();
        if (WaveInEvent.DeviceCount == 0) throw new ToolException("No microphone was found. Plug one in, or switch it on in Windows' sound settings.");
        var now = new WaveInEvent { DeviceNumber = -1, WaveFormat = new WaveFormat(Wave.Rate, 16, 1), BufferMilliseconds = 50 };   // -1: the one Windows uses by default
        var done = new ManualResetEventSlim();
        lock (guard) { heard = new(); input = now; ended = done; }
        now.DataAvailable += (_, e) => { lock (guard) if (input == now) heard?.Write(e.Buffer, 0, e.BytesRecorded); };
        now.RecordingStopped += (_, _) => done.Set();
        try { now.StartRecording(); }
        catch (NAudio.MmException e)
        {
            lock (guard) { input = null; heard = null; ended = null; }
            now.Dispose();
            throw new ToolException($"The microphone couldn't be used ({e.Result}). Check that Windows lets apps use it: Settings › Privacy & security › Microphone.");
        }
    }

    public float[] Stop()
    {
        WaveInEvent? was;
        ManualResetEventSlim? done;
        lock (guard) (was, done) = (input, ended);
        if (was is null) return [];
        was.StopRecording();
        done?.Wait(500);   // the last pieces come after stopping
        byte[] bytes;
        lock (guard)
        {
            bytes = heard?.ToArray() ?? [];
            (input, heard, ended) = (null, null, null);
        }
        was.Dispose();
        done?.Dispose();
        return Wave.FromPcm16(bytes);
    }

    public void Dispose() => Stop();
}
