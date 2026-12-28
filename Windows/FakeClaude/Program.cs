using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

// Stands in for Claude Code in tests: takes the same arguments, writes the same kind of lines and calls Jarvis's tools for real.
// What the user "asks" is a script, one command per line:
//   say <text> · call <tool> <json> · wait <ms> · crash <text> · die <ms> · signed-out · limit · offline · hang · recall (repeats all it was sent) · prompt (repeats its instructions)

Console.OutputEncoding = new UTF8Encoding(false);
Console.InputEncoding = new UTF8Encoding(false);
if (args is ["auth", "status"])
{
    bool isOut = File.Exists(Path.Combine(AppContext.BaseDirectory, "signed-out"));
    Console.WriteLine(new JsonObject { ["loggedIn"] = !isOut, ["authMethod"] = isOut ? "none" : "claude.ai" });
    return isOut ? 1 : 0;
}

string? After(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
void Write(JsonObject line) { Console.WriteLine(line.ToJsonString()); Console.Out.Flush(); }

var server = JsonNode.Parse(File.ReadAllText(After("--mcp-config")!))!["mcpServers"]!["jarvis"]!;
if (After("--tools") != "") { Console.Error.WriteLine("The built-in tools weren't switched off."); return 2; }
using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
http.DefaultRequestHeaders.Add("Authorization", (string)server["headers"]!["Authorization"]!);
int id = 0;
async Task<JsonNode?> Rpc(string method, JsonObject parameters)
{
    var reply = await http.PostAsync((string)server["url"]!, new StringContent(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = method, ["params"] = parameters }.ToJsonString(), Encoding.UTF8, "application/json"));
    return reply.IsSuccessStatusCode ? (await reply.Content.ReadFromJsonAsync<JsonObject>())!["result"] : new JsonObject { ["refused"] = (int)reply.StatusCode };
}
await Rpc("initialize", new JsonObject { ["protocolVersion"] = "2025-06-18" });
var tools = (await Rpc("tools/list", []))?["tools"] as JsonArray ?? [];
Write(new() { ["type"] = "system", ["subtype"] = "init", ["tools"] = new JsonArray([.. tools.Select(t => (JsonNode)("mcp__jarvis__" + t!["name"]))]) });

while (Console.In.ReadLine() is { } line)
{
    var content = JsonNode.Parse(line)!["message"]!["content"]!.AsArray();
    var sent = string.Join("\n", content.Where(c => (string?)c!["type"] == "text").Select(c => (string)c!["text"]!));
    int pictures = content.Count(c => (string?)c!["type"] == "image");
    string last = "";
    bool isOver = false;
    void Say(string text)
    {
        last = text;
        Write(new() { ["type"] = "stream_event", ["event"] = new JsonObject { ["type"] = "message_start" } });
        foreach (var piece in text.Chunk(7)) Write(new() { ["type"] = "stream_event", ["event"] = new JsonObject { ["type"] = "content_block_delta", ["delta"] = new JsonObject { ["type"] = "text_delta", ["text"] = new string(piece) } } });
        Write(new() { ["type"] = "assistant", ["message"] = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["usage"] = new JsonObject { ["input_tokens"] = 100 } } });
    }
    void Fail(string text, string? error = null)
    {
        isOver = true;
        Write(new() { ["type"] = "result", ["subtype"] = "success", ["is_error"] = true, ["result"] = text, ["api_error"] = error });
    }
    foreach (var command in sent.Split('\n').Select(l => l.Trim()))
    {
        var (word, rest) = command.IndexOf(' ') is > 0 and var at ? (command[..at], command[(at + 1)..]) : (command, "");
        switch (word)
        {
            case "say": Say(rest); break;
            case "recall": Say(sent.Replace("\n", " / ")); break;
            case "pictures": Say(pictures + " pictures"); break;
            case "prompt": Say(File.ReadAllText(After("--system-prompt-file")!)); break;
            case "tools": Say(string.Join(" ", tools.Select(t => t!["name"]))); break;
            case "wait": await Task.Delay(int.Parse(rest)); break;
            case "call":
                var (tool, json) = rest.IndexOf(' ') is > 0 and var gap ? (rest[..gap], rest[(gap + 1)..]) : (rest, "{}");
                Write(new() { ["type"] = "assistant", ["message"] = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "tool_use", ["id"] = "t" + id, ["name"] = "mcp__jarvis__" + tool, ["input"] = JsonNode.Parse(json) }) } });
                var result = await Rpc("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = JsonNode.Parse(json) });
                last = result?["content"]?[0]?["text"]?.ToString() ?? result?.ToJsonString() ?? "nothing";
                if ((result?["content"] as JsonArray)?.Count > 1) last += " +picture";
                break;
            case "crash": Console.Error.WriteLine(rest); return 3;
            case "die":   // ends by itself after so many milliseconds, whatever it is doing then
                _ = Task.Run(async () => { await Task.Delay(int.Parse(rest)); Console.Error.WriteLine("Segmentation fault"); Console.Error.Flush(); Environment.Exit(3); });
                break;
            case "signed-out": Say("Not logged in · Please run /login"); Fail("Not logged in · Please run /login"); break;
            case "limit": Fail("You've hit your limit · resets 3am"); break;
            case "offline": Fail("API Error: Unable to connect to API", "connection_failed"); break;
            case "hang": await Task.Delay(Timeout.Infinite); break;
        }
        if (isOver) break;
    }
    if (!isOver) Write(new() { ["type"] = "result", ["subtype"] = "success", ["is_error"] = false, ["result"] = last });
}
return 0;
