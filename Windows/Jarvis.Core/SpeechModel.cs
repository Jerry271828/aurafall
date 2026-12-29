using System.Security.Cryptography;

namespace Jarvis.Core;

/// A file of a model, where it comes from, and what it has to be.
public sealed record ModelFile(string Name, long Size, string Sha256);

/// A model that runs on this PC. Never part of the installer: downloaded only after the user has said yes, and checked byte for byte.
public sealed record SpeechModel(string Folder, string Title, string Licence, string Source, IReadOnlyList<ModelFile> Files)
{
    public long Size => Files.Sum(f => f.Size);
    public string SizeText => $"about {Math.Round(Size / 1_000_000.0 / 10) * 10:0} MB";
    public Uri Address(ModelFile file) => new(Source + file.Name);

    /// Moonshine Base for English by Useful Sensors (MIT), in the form sherpa-onnx reads. A fixed version, so that its files can't change under us.
    /// Chosen over the smaller ones after a test with computer voices: Tiny wrote "note pad" and "shocking list", the newer Base heard "Stop" as "Stog".
    public static readonly SpeechModel English = new("moonshine-base-en", "Moonshine Base (English)", "MIT, Useful Sensors",
        "https://huggingface.co/csukuangfj/sherpa-onnx-moonshine-base-en-int8/resolve/052b0798ad1bf046a140fdd4efcd9426530fa3f5/",
        [
            new("preprocess.onnx", 14077290, "ffa630d395c5ccf76f5d4954be5b882df76aaf6491519ec01fd82ea7a3819fb2"),
            new("encode.int8.onnx", 50311494, "7e38770f776f2e5583a53b052936005df2ba5c833d7e09c2a5fd796b94bf73e2"),
            new("uncached_decode.int8.onnx", 122120451, "c01f4b35093bcac20d352d23a75a539e772964579f9d024a90e5e6f09cae9987"),
            new("cached_decode.int8.onnx", 99983837, "2db74e51cedf64a8b1be3c8192e0bb5e4923af0e90bd9e87f8e8771873f8ea03"),
            new("tokens.txt", 436688, "1165c2aeb9f72f457a83be2d459a09054f27490acd9b41bd43794dfd25e296ea"),
        ]);

    /// Kokoro 1.0 by hexgrad (Apache-2.0), in the form sherpa-onnx reads: the voice the Mac has too. Only the English parts are fetched.
    /// Not the compressed one, although it is a third of the size: on the test machines it took 1.2 seconds for each second of speech, this one half a second.
    public static readonly SpeechModel Kokoro = new("kokoro-en", "Kokoro", "Apache-2.0, hexgrad",
        "https://huggingface.co/csukuangfj/kokoro-multi-lang-v1_0/resolve/8da34122463e59320677a45b8b86ff182ba07c82/",
        [
            new("tokens.txt", 687, "6ebb6bb288f20f3ae8d004d3c2ca27697da27c037d75e81a60e2a6a663f95425"),
            new("lexicon-us-en.txt", 5956885, "7daaab53a181be9885b853a8582bf1838186317e5dadacbcef9c426d6fa0da14"),
            new("voices.bin", 28200960, "1c5a5b983d3d50d8586d437a51f3faa2da7919ce76a013c081e65671a3447c29"),
            new("model.onnx", 325560556, "b40f62b166ac8164b0627ef48a0b358eda0985e272fb03ef5252e7206305da11"),
        ]);
}

/// Where models are kept, and fetching them.
public sealed class ModelStore(string folder, HttpMessageHandler? network = null)
{
    public string Folder { get; } = folder;

    public string PathOf(SpeechModel model, ModelFile file) => System.IO.Path.Combine(Folder, model.Folder, file.Name);

    /// All its files are there, at their size. Their bytes were checked when they came.
    public bool Has(SpeechModel model) => model.Files.All(f => new FileInfo(PathOf(model, f)) is { Exists: true } info && info.Length == f.Size);

    /// Fetches what is missing. Each file is written beside its place first and only put there once its bytes are right,
    /// so a stopped or broken download never leaves a file that looks complete. `progress` goes from 0 to 1.
    public async Task Fetch(SpeechModel model, IProgress<double>? progress, CancellationToken stop)
    {
        Directory.CreateDirectory(System.IO.Path.Combine(Folder, model.Folder));
        using var http = network is null ? new HttpClient() : new HttpClient(network, disposeHandler: false);
        http.Timeout = Timeout.InfiniteTimeSpan;   // big files; `stop` ends it
        long done = model.Files.Where(f => new FileInfo(PathOf(model, f)) is { Exists: true } i && i.Length == f.Size).Sum(f => f.Size);
        foreach (var file in model.Files)
        {
            var place = PathOf(model, file);
            if (new FileInfo(place) is { Exists: true } there && there.Length == file.Size) continue;
            var part = place + ".part";
            try
            {
                using var response = await http.GetAsync(model.Address(file), HttpCompletionOption.ResponseHeadersRead, stop);
                if (!response.IsSuccessStatusCode) throw new ToolException($"The download of {model.Title} failed ({(int)response.StatusCode}). Try again later.");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long got = 0;
                await using (var from = await response.Content.ReadAsStreamAsync(stop))
                await using (var to = File.Create(part))
                {
                    var buffer = new byte[1 << 16];
                    int read;
                    while ((read = await from.ReadAsync(buffer, stop)) > 0)
                    {
                        got += read;
                        if (got > file.Size) throw new ToolException($"{file.Name} is bigger than it should be, so it was thrown away.");
                        hash.AppendData(buffer, 0, read);
                        await to.WriteAsync(buffer.AsMemory(0, read), stop);
                        progress?.Report((double)(done + got) / model.Size);
                    }
                }
                if (got != file.Size || !Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(file.Sha256, StringComparison.Ordinal))
                    throw new ToolException($"{file.Name} isn't the file it should be, so it was thrown away. Try again later.");
                File.Move(part, place, overwrite: true);
                done += file.Size;
            }
            catch (HttpRequestException e) { throw new ToolException($"The download of {model.Title} failed: {e.Message} Check the internet connection and try again."); }
            finally { if (File.Exists(part)) File.Delete(part); }
        }
        progress?.Report(1);
    }

    /// Takes it off this PC again.
    public void Remove(SpeechModel model)
    {
        var place = System.IO.Path.Combine(Folder, model.Folder);
        if (Directory.Exists(place)) Directory.Delete(place, recursive: true);
    }
}
