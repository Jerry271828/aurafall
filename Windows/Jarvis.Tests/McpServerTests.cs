using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class McpServerTests : IDisposable
{
    private readonly McpServer server = new();
    private readonly HttpClient http = new();
    private int calls;

    public McpServerTests()
    {
        server.Call = (name, _, _, _) => { calls++; return name == "bad" ? throw new ToolException("No such luck.") : name == "worse" ? throw new InvalidOperationException("private words") : Task.FromResult(new ToolResult("ok", [255])); };
        server.Start();
    }
    public void Dispose() { http.Dispose(); server.Dispose(); }

    private async Task<(HttpStatusCode, JsonObject?)> Post(string body, string? key, string? origin = null, string path = "/mcp")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}{path}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (origin is not null) request.Headers.Add("Origin", origin);
        using var reply = await http.SendAsync(request);
        var text = await reply.Content.ReadAsStringAsync();
        return (reply.StatusCode, text.Length > 0 ? JsonNode.Parse(text) as JsonObject : null);
    }
    private static string Tool(string name) => """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"NAME","arguments":{}}}""".Replace("NAME", name);

    [Fact] public async Task OnlyTheLatestKeyWorks()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Tool("x"), null)).Item1);
        var first = server.NewKey();
        Assert.Equal(HttpStatusCode.OK, (await Post(Tool("x"), first)).Item1);
        var second = server.NewKey();
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Tool("x"), first)).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Post(Tool("x"), second)).Item1);
        Assert.True(server.IsCurrent(second) && !server.IsCurrent(first));
        server.RevokeKey();
        Assert.False(server.IsCurrent(second));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Tool("x"), second)).Item1);
        Assert.Equal(2, calls);
    }

    [Fact] public async Task WebPagesAreRefused()
    {
        var key = server.NewKey();
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(Tool("x"), key, "https://example.com")).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(Tool("x"), key, path: "/other")).Item1);
        Assert.Equal(0, calls);
    }

    [Fact] public async Task SpeaksTheProtocol()
    {
        var key = server.NewKey();
        var (_, hello) = await Post("""{"jsonrpc":"2.0","id":"a","method":"initialize","params":{"protocolVersion":"2025-06-18"}}""", key);
        Assert.Equal("a", (string?)hello!["id"]);
        Assert.Equal("2025-06-18", (string?)hello["result"]!["protocolVersion"]);
        Assert.Equal(HttpStatusCode.Accepted, (await Post("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", key)).Item1);
        Assert.Equal(-32601, (int)(await Post("""{"jsonrpc":"2.0","id":1,"method":"nonsense"}""", key)).Item2!["error"]!["code"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("not json", key)).Item1);
        var content = (await Post(Tool("x"), key)).Item2!["result"]!["content"]!;
        Assert.Equal("/w==", (string?)content[1]!["data"]);
    }

    [Fact] public async Task MistakesAreToldButNotTheirInsides()
    {
        var key = server.NewKey();
        var bad = (await Post(Tool("bad"), key)).Item2!["result"]!;
        Assert.True((bool)bad["isError"]!);
        Assert.Equal("No such luck.", (string?)bad["content"]![0]!["text"]);
        Assert.DoesNotContain("private words", (await Post(Tool("worse"), key)).Item2!.ToJsonString());
    }

    [Theory]
    [InlineData("GARBAGE\r\n\r\n")]
    [InlineData("POST /mcp HTTP/1.1\r\nContent-Length: 99999999999\r\n\r\n")]
    [InlineData("POST /mcp HTTP/1.1\r\nContent-Length: -5\r\n\r\n")]
    [InlineData("POST /mcp HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n")]
    public async Task BrokenRequestsDontHurt(string raw)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(raw));
        using var reader = new StreamReader(client.GetStream());
        Assert.StartsWith("HTTP/1.1 400", await reader.ReadToEndAsync());
        Assert.Equal(HttpStatusCode.OK, (await Post(Tool("x"), server.NewKey())).Item1);
    }

    [Fact] public async Task CantBeReachedFromOtherComputers()
    {
        using var client = new TcpClient();
        var own = Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (own is null) return;
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(own, server.Port).WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
