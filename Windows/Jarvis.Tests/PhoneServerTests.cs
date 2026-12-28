using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Jarvis.Core;

namespace Jarvis.Tests;

/// The phone protocol, over real connections to 127.0.0.1, written by hand so that every header can be left out or wrong.
public sealed class PhoneServerTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("jarvis-phone-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Later;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Later;
    }

    private sealed class Setup : IDisposable
    {
        public readonly SettingsStore Settings;
        public readonly Session Session = new();
        public readonly Clock Clock = new();
        public readonly PhoneServer Server;
        public readonly List<string> Said = [];
        public int Stops;
        public (Guid, bool)? Decided;

        public Setup(string folder)
        {
            Settings = new(folder);
            Server = new(Settings, SynchronizationContext.Current!, Clock) { PcName = "Test PC" };
            Server.Say = text => { Said.Add(text); Session.Reply = "Done: " + text; return text == "stop" ? "stopped" : "accepted"; };
            Server.Stop = () => Stops++;
            Server.Decide = (id, yes) => { Decided = (id, yes); return Session.Confirmation?.Id == id; };
            Session.Changed += () => Server.Publish(Session);
            Server.Start(port: 0);
        }
        public void Dispose() => Server.Dispose();

        /// The status code and the body.
        public async Task<(int Code, string Body)> Raw(string request)
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", Server.ListeningPort);
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.UTF8.GetBytes(request));
            var answer = await new StreamReader(stream).ReadToEndAsync();
            var code = int.Parse(answer.Split(' ')[1]);
            return (code, answer[(answer.IndexOf("\r\n\r\n") + 4)..]);
        }

        public Task<(int Code, string Body)> Ask(string method, string path, string? body = null, string? token = null, Dictionary<string, string>? headers = null, bool isPlain = true)
        {
            var all = new Dictionary<string, string> { ["Host"] = PhoneServer.Host };
            if (method == "POST") all["X-Aurafall"] = "1";
            if (token is not null) all["Authorization"] = "Bearer " + token;
            var bytes = Encoding.UTF8.GetBytes(body ?? "");
            if (method == "POST") all["Content-Length"] = bytes.Length.ToString();
            if (body is not null && isPlain) all["Content-Type"] = "application/json";
            foreach (var (k, v) in headers ?? []) { if (v.Length == 0) all.Remove(k); else all[k] = v; }
            return Raw($"{method} {path} HTTP/1.1\r\n{string.Concat(all.Select(h => $"{h.Key}: {h.Value}\r\n"))}\r\n{body}");
        }

        public async Task<string> Pair(string name = "Pixel")
        {
            var code = Server.NewCode();
            var (status, body) = await Ask("POST", "/v1/pair", $$"""{"code": "{{code}}", "name": "{{name}}", "platform": "android"}""");
            Assert.Equal(200, status);
            return (string)JsonNode.Parse(body)!["token"]!;
        }
    }

    private void Run(Func<Setup, Task> test) => OneThread.Run(async () => { using var s = new Setup(folder); await test(s); });

    [Fact] public void OffAtFirst() => Assert.False(new Settings().PhoneLink);

    [Fact] public void RefusesWhatIsNotForIt() => Run(async s =>
    {
        var token = await s.Pair();
        async Task Is(int code, Task<(int Code, string Body)> asked)
        {
            var (status, body) = await asked;
            Assert.True(code == status, $"{status}: {body}");
            if (status >= 400) Assert.NotNull(JsonNode.Parse(body)!["error"]);   // a sentence for the user
        }
        await Is(200, s.Ask("GET", "/v1/state", token: token));
        await Is(403, s.Ask("GET", "/v1/state", token: token, headers: new() { ["Host"] = "evil.example:47615" }));
        await Is(403, s.Ask("GET", "/v1/state", token: token, headers: new() { ["Host"] = "" }));
        await Is(403, s.Ask("GET", "/v1/state", token: token, headers: new() { ["Origin"] = "https://evil.example" }));
        await Is(403, s.Ask("GET", "/v1/state", token: token, headers: new() { ["Tailscale-Funnel-Request"] = "?1" }));
        await Is(403, s.Ask("POST", "/v1/stop", "", token, new() { ["X-Aurafall"] = "" }));
        await Is(403, s.Ask("POST", "/v1/stop", "", token, new() { ["X-Aurafall"] = "0" }));
        await Is(411, s.Ask("POST", "/v1/stop", "", token, new() { ["Content-Length"] = "" }));
        await Is(413, s.Ask("POST", "/v1/say", new string('x', 70_000), token, new() { ["X-Request-ID"] = "a" }));
        await Is(401, s.Ask("GET", "/v1/state"));
        await Is(401, s.Ask("GET", "/v1/state", token: token + "x"));
        await Is(401, s.Ask("GET", "/v1/state", token: "", headers: new() { ["Authorization"] = token }));
        await Is(404, s.Ask("GET", "/", token: token));
        await Is(404, s.Ask("GET", "/v1/nothing", token: token));
        await Is(404, s.Ask("GET", "/v1/screen", token: token));
        await Is(405, s.Ask("DELETE", "/v1/state", token: token));
        Assert.Equal(400, (await s.Raw("nonsense\r\n\r\n")).Code);
        Assert.Equal(400, (await s.Ask("POST", "/v1/stop", "", token, new() { ["Transfer-Encoding"] = "chunked" })).Code);
        Assert.Equal(0, s.Stops);
        Assert.Empty(s.Said);
    });

    [Fact] public void PairsOnceWithTheRightCodeInTime() => Run(async s =>
    {
        Task<(int Code, string Body)> Pair(string code) => s.Ask("POST", "/v1/pair", $$"""{"code": "{{code}}", "name": "Pixel"}""");
        Assert.Equal(403, (await Pair("ABCDEFGHJK")).Code);   // no code shown yet
        Assert.Equal(400, (await s.Ask("POST", "/v1/pair", "{}")).Code);
        var code = s.Server.NewCode();
        Assert.Matches("^[A-Za-z2-9]{10}$", code);
        var (status, body) = await Pair(code);
        Assert.Equal(200, status);
        var token = (string)JsonNode.Parse(body)!["token"]!;
        Assert.Equal("Test PC", (string)JsonNode.Parse(body)!["mac"]!);
        Assert.Equal(403, (await Pair(code)).Code);   // once
        // Only a hash of the token is kept.
        Assert.DoesNotContain(token, File.ReadAllText(Path.Combine(folder, "settings.json")));
        Assert.Equal("Pixel", Assert.Single(s.Settings.Now.Phones.All).Name);
        Assert.Equal(s.Settings.Now, new SettingsStore(folder).Now);   // still paired after a restart

        code = s.Server.NewCode();
        s.Clock.Later = PhoneServer.CodeLasts + TimeSpan.FromSeconds(1);
        Assert.Equal(403, (await Pair(code)).Code);   // too late
    });

    [Fact] public void FiveWrongCodesEndTheCode() => Run(async s =>
    {
        var code = s.Server.NewCode();
        for (int i = 0; i < 5; i++) Assert.Equal(403, (await s.Ask("POST", "/v1/pair", """{"code": "wrongwrong"}""")).Code);
        Assert.Equal(429, (await s.Ask("POST", "/v1/pair", $$"""{"code": "{{code}}"}""")).Code);   // not even the right one now
        Assert.Empty(s.Settings.Now.Phones.All);
        code = s.Server.NewCode();
        Assert.Equal(200, (await s.Ask("POST", "/v1/pair", $$"""{"code": "{{code}}"}""")).Code);
    });

    [Fact] public void SaysTextOnceAndOnlyTheAskerSeesTheAnswer() => Run(async s =>
    {
        string mine = await s.Pair("Mine"), other = await s.Pair("Other");
        var said = new Dictionary<string, string> { ["X-Request-ID"] = "r1" };
        Assert.Equal(400, (await s.Ask("POST", "/v1/say", """{"text": "hi"}""", mine)).Code);   // no request ID
        Assert.Equal(415, (await s.Ask("POST", "/v1/say", "RIFF", mine, new() { ["X-Request-ID"] = "r0", ["Content-Type"] = "audio/wav" }, isPlain: false)).Code);
        Assert.Equal(400, (await s.Ask("POST", "/v1/say", """{"words": "hi"}""", mine, said)).Code);
        var (status, body) = await s.Ask("POST", "/v1/say", """{"text": " open notepad "}""", mine, said);
        Assert.Equal(200, status);
        Assert.Equal("accepted", (string)JsonNode.Parse(body)!["status"]!);
        // Sent again, as a phone does when the answer got lost: it isn't done twice.
        Assert.Equal(body, (await s.Ask("POST", "/v1/say", """{"text": " open notepad "}""", mine, said)).Body);
        Assert.Equal(["open notepad"], s.Said);

        var own = JsonNode.Parse((await s.Ask("GET", "/v1/state", token: mine)).Body)!;
        Assert.Equal("Done: open notepad", (string)own["reply"]!);
        Assert.Equal("open notepad", (string)own["heard"]!);
        var theirs = JsonNode.Parse((await s.Ask("GET", "/v1/state", token: other)).Body)!;
        Assert.Null(theirs["reply"]);
        Assert.Null(theirs["heard"]);

        // Asked at the PC: no phone sees it.
        s.Server.AskedAtPc();
        s.Session.Reply = "Private";
        Assert.Null(JsonNode.Parse((await s.Ask("GET", "/v1/state", token: mine)).Body)!["reply"]);
    });

    [Fact] public void ConfirmsOnlyWhatWaits() => Run(async s =>
    {
        var token = await s.Pair();
        await s.Ask("POST", "/v1/say", """{"text": "send it"}""", token, new() { ["X-Request-ID"] = "c1" });
        var asking = s.Session.Confirm("Send it to Sam", default);
        var confirm = JsonNode.Parse((await s.Ask("GET", "/v1/state", token: token)).Body)!["confirm"]!;
        Assert.Equal("Send it to Sam", (string)confirm["what"]!);
        var id = (string)confirm["id"]!;
        Assert.Equal(400, (await s.Ask("POST", "/v1/confirm", """{"id": "x", "approve": true}""", token)).Code);
        Assert.Equal(409, (await s.Ask("POST", "/v1/confirm", $$"""{"id": "{{Guid.NewGuid()}}", "approve": true}""", token)).Code);
        Assert.Equal(204, (await s.Ask("POST", "/v1/confirm", $$"""{"id": "{{id}}", "approve": false}""", token)).Code);
        Assert.Equal((Guid.Parse(id), false), s.Decided);
        s.Session.Settle();
        Assert.False(await asking);
    });

    [Fact] public void StopsAndForgets() => Run(async s =>
    {
        var token = await s.Pair();
        Assert.Equal(204, (await s.Ask("POST", "/v1/stop", "", token)).Code);
        Assert.Equal(1, s.Stops);
        Assert.Equal(204, (await s.Ask("POST", "/v1/unpair", "", token)).Code);
        Assert.Equal(401, (await s.Ask("GET", "/v1/state", token: token)).Code);
        Assert.Equal(401, (await s.Ask("POST", "/v1/stop", "", token)).Code);
        Assert.Equal(1, s.Stops);
    });

    [Fact] public void TellsOfEveryChange() => Run(async s =>
    {
        var token = await s.Pair();
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", s.Server.ListeningPort);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes($"GET /v1/events HTTP/1.1\r\nHost: {PhoneServer.Host}\r\nAuthorization: Bearer {token}\r\n\r\n"));
        var reader = new StreamReader(stream);
        async Task<JsonNode> Next()
        {
            while (await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) is { } line)
                if (line.StartsWith("data: ")) return JsonNode.Parse(line[6..])!;
            throw new EndOfStreamException();
        }
        Assert.StartsWith("HTTP/1.1 200", await reader.ReadLineAsync());
        var first = await Next();
        s.Session.Phase = Phase.Thinking;
        var second = await Next();
        Assert.True((long)second["seq"]! > (long)first["seq"]!);
        Assert.Equal("thinking", (string)second["phase"]!);
    });

    [Fact] public void EventsNeedAPairedPhone() => Run(async s =>
    {
        Assert.Equal(401, (await s.Ask("GET", "/v1/events")).Code);
        Assert.Equal(403, (await s.Ask("GET", "/v1/events", headers: new() { ["Origin"] = "https://evil.example" })).Code);
    });
}
