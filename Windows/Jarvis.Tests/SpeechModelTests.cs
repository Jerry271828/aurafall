using System.Net;
using System.Security.Cryptography;
using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class SpeechModelTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-models-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    /// Hands out what it is given for each file name, and counts what is asked for.
    private sealed class Network(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public List<string> Asked = [];
        public Func<Task>? During;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var name = request.RequestUri!.Segments[^1];
            lock (Asked) Asked.Add(name);
            if (During is { } during) await during();
            return files.TryGetValue(name, out var bytes) ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) } : new(HttpStatusCode.NotFound);
        }
    }

    private static readonly byte[] one = [1, 2, 3, 4, 5], two = [.. Enumerable.Range(0, 200_000).Select(i => (byte)i)];
    private static ModelFile File(string name, byte[] bytes) => new(name, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    private static readonly SpeechModel model = new("test", "Test model", "MIT", "https://example.com/models/", [File("a.onnx", one), File("b.txt", two)]);

    [Fact] public async Task FetchesChecksAndKeeps()
    {
        var network = new Network(new() { ["a.onnx"] = one, ["b.txt"] = two });
        var store = new ModelStore(folder, network);
        Assert.False(store.Has(model));
        double last = 0;
        await store.Fetch(model, new Progress<double>(p => last = p), default);
        Assert.True(store.Has(model));
        Assert.Equal(two, System.IO.File.ReadAllBytes(store.PathOf(model, model.Files[1])));
        await Task.Delay(100);
        Assert.Equal(1, last);
        // What is there isn't fetched again.
        network.Asked.Clear();
        await store.Fetch(model, null, default);
        Assert.Empty(network.Asked);
        store.Remove(model);
        Assert.False(store.Has(model));
    }

    [Fact] public async Task WrongBytesAreThrownAway()
    {
        var wrong = (byte[])two.Clone();
        wrong[1000] ^= 1;
        var store = new ModelStore(folder, new Network(new() { ["a.onnx"] = one, ["b.txt"] = wrong }));
        var e = await Assert.ThrowsAsync<ToolException>(() => store.Fetch(model, null, default));
        Assert.Contains("isn't the file it should be", e.Message);
        Assert.False(store.Has(model));
        Assert.DoesNotContain(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), f => f.EndsWith("b.txt") || f.EndsWith(".part"));
    }

    [Fact] public async Task TooMuchIsThrownAway()
    {
        var store = new ModelStore(folder, new Network(new() { ["a.onnx"] = [.. one, 6], ["b.txt"] = two }));
        await Assert.ThrowsAsync<ToolException>(() => store.Fetch(model, null, default));
        Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
    }

    [Fact] public async Task AMissingFileIsSaidClearly()
    {
        var store = new ModelStore(folder, new Network(new() { ["a.onnx"] = one }));
        var e = await Assert.ThrowsAsync<ToolException>(() => store.Fetch(model, null, default));
        Assert.Contains("404", e.Message);
        Assert.False(store.Has(model));
    }

    [Fact] public async Task AStoppedDownloadLeavesNothingHalf()
    {
        using var stop = new CancellationTokenSource();
        var network = new Network(new() { ["a.onnx"] = one, ["b.txt"] = two });
        network.During = () => { if (network.Asked.Count == 2) stop.Cancel(); return Task.CompletedTask; };
        var store = new ModelStore(folder, network);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.Fetch(model, null, stop.Token));
        Assert.False(store.Has(model));
        Assert.DoesNotContain(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), f => f.EndsWith(".part"));
    }

    [Fact] public void TheEnglishModelIsFixedAndChecked()
    {
        var m = SpeechModel.English;
        Assert.Matches(@"^https://huggingface\.co/[^/]+/[^/]+/resolve/[0-9a-f]{40}/$", m.Source);   // one version, never "main"
        Assert.All(m.Files, f => Assert.Matches("^[0-9a-f]{64}$", f.Sha256));
        Assert.InRange(m.Size, 250_000_000, 320_000_000);
        Assert.Equal("about 290 MB", m.SizeText);
        Assert.Contains("MIT", m.Licence);
    }
}
