using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// The tools, for Claude Code only. A small MCP server ("streamable HTTP") on 127.0.0.1, so that the tools run inside Jarvis.
/// Every Claude that is started gets a key of its own. Once it is stopped its key is worthless, so nothing it still asks for can happen.
public sealed class McpServer : IDisposable
{
    public const string Name = "jarvis";
    private const int MaxHead = 32 * 1024, MaxBody = 8 * 1024 * 1024;

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource closing = new();
    private volatile string? key;

    public int Port { get; private set; }
    public string Address => $"http://127.0.0.1:{Port}/mcp";

    private const string TurnEnd = "/turn-end";
    /// Whether the request is over with the reply given along with the steps. Asked by Claude Code after a do_steps, which saves it from writing another reply.
    public Func<bool> IsFinished { get; set; } = () => false;
    /// Settings that have Claude Code ask here.
    public JsonObject TurnEndSettings(string key) => new()
    {
        ["hooks"] = new JsonObject
        {
            ["PostToolUse"] = new JsonArray(new JsonObject
            {
                ["matcher"] = $"mcp__{Name}__(do_steps|start_agents|point_out)",
                ["hooks"] = new JsonArray(new JsonObject { ["type"] = "http", ["url"] = $"http://127.0.0.1:{Port}{TurnEnd}", ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + key } }),
            }),
        },
    };

    /// The list Claude is shown.
    public Func<JsonArray> List { get; set; } = () => [];
    /// Does one thing. Called on a thread of the server, with the key the call came with, see `IsCurrent`, and Claude's own number for the call.
    public Func<string, JsonObject, string, string?, Task<ToolResult>> Call { get; set; } = (_, _, _, _) => Task.FromResult(ToolResult.Error("Not ready."));

    public void Start()
    {
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Accept();
    }

    /// A key for a new Claude. The one before stops working.
    public string NewKey() => key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public void RevokeKey() => key = null;
    /// Asked again on the thread that acts: a call that was already on its way when the user said stop mustn't count for the next request.
    public bool IsCurrent(string key) => this.key == key;

    public void Dispose()
    {
        RevokeKey();
        closing.Cancel();
        listener.Stop();
    }

    private async Task Accept()
    {
        while (!closing.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(closing.Token); }
            catch (SocketException) { continue; }
            catch { return; }
            _ = Task.Run(async () =>
            {
                using (client)
                {
                    try { await Serve(client.GetStream()); }
                    catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
                }
            });
        }
    }

    private async Task Serve(NetworkStream stream)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        patience.CancelAfter(TimeSpan.FromSeconds(30));   // for the request to arrive, not for the tool
        HttpRequest? request;
        try { request = await HttpRequest.Read(stream, MaxHead, MaxBody, patience.Token); }
        catch (TooLongException) { request = null; }
        var (status, body) = request is null ? ("400 Bad Request", null) : await Answer(request);
        var bytes = body is null ? [] : Encoding.UTF8.GetBytes(body.ToJsonString());
        var head = $"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Length: {bytes.Length}\r\n{(body is null ? "" : "Content-Type: application/json\r\n")}\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), closing.Token);
        await stream.WriteAsync(bytes, closing.Token);
        await stream.FlushAsync(closing.Token);
    }

    private bool IsAllowed(HttpRequest request) =>
        key is { } now && request.Headers.TryGetValue("authorization", out var given)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes("Bearer " + now));

    internal async Task<(string Status, JsonObject? Body)> Answer(HttpRequest request)
    {
        // Web pages can send requests to this computer too, but they can't leave this header out.
        if (request.Headers.ContainsKey("origin")) return ("403 Forbidden", null);
        if (!IsAllowed(request)) return ("401 Unauthorized", null);
        if (request is { Path: TurnEnd, Method: "POST" }) return ("200 OK", IsFinished() ? new() { ["continue"] = false, ["stopReason"] = "finished" } : []);
        if (request.Path != "/mcp") return ("404 Not Found", null);
        if (request.Method != "POST") return ("405 Method Not Allowed", null);
        JsonObject? message;
        try { message = JsonNode.Parse(request.Body) as JsonObject; } catch (JsonException) { message = null; }
        if (message?.Text("method") is not { } method) return ("400 Bad Request", null);
        if (message["id"] is not { } id) return ("202 Accepted", null);   // it only tells us something

        var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone() };
        var parameters = message["params"] as JsonObject ?? [];
        switch (method)
        {
            case "initialize":
                reply["result"] = new JsonObject
                {
                    ["protocolVersion"] = parameters.Text("protocolVersion") ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = Name, ["version"] = "1.0" },
                };
                break;
            case "ping": reply["result"] = new JsonObject(); break;
            case "tools/list": reply["result"] = new JsonObject { ["tools"] = List() }; break;
            case "tools/call" when parameters.Text("name") is { } tool:
                ToolResult result;
                try { result = await Call(tool, parameters["arguments"] as JsonObject ?? [], request.Headers["authorization"]["Bearer ".Length..], (parameters["_meta"] as JsonObject)?.Text("claudecode/toolUseId")); }
                catch (ToolException e) { result = ToolResult.Error(e.Message); }
                catch (OperationCanceledException) { result = ToolResult.Error(new StoppedException().Message); }
                catch (Exception e) { result = ToolResult.Error($"That didn't work ({e.GetType().Name})."); }
                reply["result"] = result.ToJson();
                break;
            default: reply["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"Method not found: {method}" }; break;
        }
        return ("200 OK", reply);
    }
}

/// A request whose body is longer than allowed.
internal sealed class TooLongException() : IOException("The request is too long.");

internal sealed record HttpRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
    /// Null if it isn't a request we can read, or too long.
    public static Task<HttpRequest?> Read(Stream stream, int maxHead, int maxBody, CancellationToken stop) => Read(stream, maxHead, _ => maxBody, stop);
    /// `maxBody`: how long the body may be, for a request whose head has arrived.
    public static async Task<HttpRequest?> Read(Stream stream, int maxHead, Func<HttpRequest, int> maxBody, CancellationToken stop)
    {
        var buffer = new byte[maxHead];
        int have = 0, end;
        while ((end = buffer.AsSpan(0, have).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (have == buffer.Length) return null;
            int read = await stream.ReadAsync(buffer.AsMemory(have), stop);
            if (read == 0) return null;
            have += read;
        }
        var lines = Encoding.UTF8.GetString(buffer, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 3) return null;
        var headers = new Dictionary<string, string>();
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) return null;
            // Sent twice, it is joined, so that it can't pass for either value.
            string name = line[..colon].ToLowerInvariant(), value = line[(colon + 1)..].Trim();
            headers[name] = headers.TryGetValue(name, out var before) ? before + "," + value : value;
        }
        if (headers.ContainsKey("transfer-encoding")) return null;
        int length = 0;
        if (headers.TryGetValue("content-length", out var text) && (!int.TryParse(text, out length) || length < 0)) return null;
        if (length > maxBody(new(first[0], first[1].Split('?')[0], headers, []))) throw new TooLongException();
        var body = new byte[length];
        int already = Math.Min(length, have - end - 4);
        buffer.AsSpan(end + 4, already).CopyTo(body);
        await stream.ReadExactlyAsync(body.AsMemory(already), stop);
        return new(first[0], first[1].Split('?')[0], headers, body);
    }
}
