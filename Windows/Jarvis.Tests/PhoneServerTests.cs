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

        /// With a body and an answer that needn't be text.
        public async Task<(int Code, byte[] Body)> Bytes(string method, string path, string token, byte[]? body = null, params (string Name, string Value)[] headers)
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", Server.ListeningPort);
            var stream = client.GetStream();
            var head = $"{method} {path} HTTP/1.1\r\nHost: {PhoneServer.Host}\r\nX-Aurafall: 1\r\nAuthorization: Bearer {token}\r\nContent-Length: {body?.Length ?? 0}\r\n{string.Concat(headers.Select(h => $"{h.Name}: {h.Value}\r\n"))}\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
            if (body is not null) await stream.WriteAsync(body);
            var all = new MemoryStream();
            await stream.CopyToAsync(all);
            var bytes = all.ToArray();
            int end = bytes.AsSpan().IndexOf("\r\n\r\n"u8);
            return (int.Parse(Encoding.ASCII.GetString(bytes, 9, 3)), bytes[(end + 4)..]);
        }
        public async Task<(int Code, string Body)> Say(string token, byte[] recording, string id, string type = "audio/wav", params (string, string)[] more)
        {
            var (code, body) = await Bytes("POST", "/v1/say", token, recording, [("Content-Type", type), ("X-Request-ID", id), .. more]);
            return (code, Encoding.UTF8.GetString(body));
        }
        public async Task<JsonObject> State(string token) => (JsonObject)JsonNode.Parse((await Ask("GET", "/v1/state", token: token)).Body)!;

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

    // MARK: Speech

    private static byte[] Recording(double seconds, float loud = 0.3f) => Wave.Write([.. Enumerable.Repeat(loud, (int)(seconds * Wave.Rate))], Wave.Rate);

    [Fact] public void ARecordingIsUnderstoodAndDoneOnce() => Run(async s =>
    {
        var token = await s.Pair();
        Assert.Equal(503, (await s.Say(token, Recording(1), "0")).Code);   // nothing here to understand it with
        int heard = 0;
        s.Server.Hear = (sound, _) => { heard++; Assert.Equal(2 * Wave.Rate, sound.Length); return Task.FromResult(" open note pad "); };
        var (code, body) = await s.Say(token, Recording(2), "1");
        Assert.Equal((200, """{"status":"accepted","heard":"open Notepad"}"""), (code, body));
        Assert.Equal(body, (await s.Say(token, Recording(2), "1")).Body);   // the phone didn't get the answer and asks again
        Assert.Equal((1, "open Notepad"), (heard, s.Said.Single()));
        Assert.Equal("open Notepad", (string?)(await s.State(token))["heard"]);
    });

    [Fact] public void WhatCantBeUsedIsRefused() => Run(async s =>
    {
        var token = await s.Pair();
        s.Server.Hear = (_, _) => Task.FromResult("open it");
        Assert.Equal(415, (await s.Say(token, [1, 2, 3], "1")).Code);
        Assert.Equal(415, (await s.Say(token, Recording(1), "2", "audio/mp3")).Code);
        Assert.Equal(415, (await s.Say(token, [1, 2, 3], "3", "audio/aac")).Code);
        Assert.Equal(503, (await s.Say(token, Recording(1), "4", "audio/wav", ("X-Language", "zh"))).Code);
        Assert.Contains("nothing", (await s.Say(token, Recording(1, 0), "5")).Body);   // silence
        s.Server.Hear = (_, _) => Task.FromResult(" . ");
        Assert.Contains("nothing", (await s.Say(token, Recording(1), "6")).Body);
        s.Server.Hear = (_, _) => throw new InvalidOperationException("private words");
        var broken = await s.Say(token, Recording(1), "7");
        Assert.Equal(503, broken.Code);
        Assert.DoesNotContain("private words", broken.Body);
        Assert.Equal(413, (await s.Say(token, Recording(70), "8")).Code);
        Assert.Empty(s.Said);
        // Without a pairing nobody may send that much.
        Assert.Equal(413, (await s.Say("wrong", Recording(30), "9")).Code);
        Assert.Equal(401, (await s.Say("wrong", Recording(1), "10")).Code);
    });

    [Fact] public void ALockedPhoneGivesNoSpokenYes() => Run(async s =>
    {
        var token = await s.Pair();
        var asked = s.Session.Confirm("Send it", default);
        s.Server.Publish(s.Session);
        s.Server.Hear = (_, _) => Task.FromResult("Yes.");
        Assert.Contains("locked", (await s.Say(token, Recording(1), "1", "audio/wav", ("X-Locked", "1"))).Body);
        Assert.Empty(s.Said);
        Assert.False(asked.IsCompleted);
        s.Server.Hear = (_, _) => Task.FromResult("No.");
        Assert.Contains("accepted", (await s.Say(token, Recording(1), "2", "audio/wav", ("X-Locked", "1"))).Body);
        Assert.Equal("yes", (await s.Ask("POST", "/v1/say", """{"text": "yes"}""", token, new() { ["X-Request-ID"] = "3" })) is { Code: 200 } ? s.Said[^1] : "");
        s.Session.Settle();
    });

    [Fact] public void RepliesAreSpokenToThePhoneThatAsked() => Run(async s =>
    {
        var spoken = new List<string>();
        var second = new ManualResetEventSlim();
        s.Server.Voice = (text, _) => { lock (spoken) spoken.Add(text); if (spoken.Count > 1) second.Wait(5000); return (new float[2400], 24000); };
        string token = await s.Pair(), other = await s.Pair("Tablet");
        s.Session.Phase = Phase.Thinking;
        s.Server.Say = _ => { s.Session.Reply = "The first sentence is here. "; return "accepted"; };
        await s.Ask("POST", "/v1/say", """{"text": "tell me"}""", token, new() { ["X-Request-ID"] = "1" });
        Assert.Null((await s.State(token))["reply"]);   // still being written
        s.Session.Reply = "The first sentence is here. The second one takes longer.";
        s.Session.Phase = Phase.Idle;
        var state = await s.State(token);
        var id = (string)state["speech"]!;   // both at once
        Assert.Equal("The first sentence is here. The second one takes longer.", (string?)state["reply"]);
        Assert.Null((await s.State(other))["speech"]);
        Assert.Equal(404, (await s.Bytes("GET", "/v1/speech/" + id, other)).Code);   // nor by guessing
        Assert.Equal(401, (await s.Bytes("GET", "/v1/speech/" + id, "wrong")).Code);
        // The parts begin before the rest is made.
        var parts = s.Bytes("GET", $"/v1/speech/{id}/parts", token);
        await Task.Delay(200);
        Assert.False(parts.IsCompleted);
        second.Set();
        var (code, bytes) = await parts;
        Assert.Equal(200, code);
        var pieces = new List<(byte Kind, int Length)>();
        for (int at = 0; at < bytes.Length;) { int n = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at + 1)); pieces.Add((bytes[at], n)); at += 5 + n; }
        Assert.Equal(2 * 4800, pieces.Where(p => p.Kind == 1).Sum(p => p.Length));
        Assert.Equal((0, 0), pieces[^1]);
        Assert.All(pieces, p => Assert.True(p.Length <= 12000));
        // After a break only what is missing.
        var rest = (await s.Bytes("GET", $"/v1/speech/{id}/parts", token, null, ("X-From", "4800"))).Body;
        Assert.Equal(4800 + 5 + 5, rest.Length);
        var (whole, file) = await s.Bytes("GET", "/v1/speech/" + id, token);
        Assert.Equal((200, 44 + 9600), (whole, file.Length));
        Assert.Equal(["The first sentence is here.", "The second one takes longer."], spoken);   // made once
    });

    [Fact] public void AVoiceThatFailsLeavesItToThePhone() => Run(async s =>
    {
        int n = 0;
        s.Server.Voice = (_, _) => ++n == 1 ? (new float[2400], 24000) : throw new InvalidOperationException();
        var token = await s.Pair();
        s.Server.Say = _ => { s.Session.Reply = "The first sentence is here. The second one can't be made."; return "accepted"; };
        await s.Ask("POST", "/v1/say", """{"text": "tell me"}""", token, new() { ["X-Request-ID"] = "1" });
        var id = (string)(await s.State(token))["speech"]!;
        var parts = (await s.Bytes("GET", $"/v1/speech/{id}/parts", token)).Body;
        Assert.EndsWith("The second one can't be made.", Encoding.UTF8.GetString(parts));
        Assert.Equal(503, (await s.Bytes("GET", "/v1/speech/" + id, token)).Code);
    });

    [Fact] public void AlertsStayUntilThePhoneToldThem() => Run(async s =>
    {
        s.Server.Voice = (_, _) => (new float[2400], 24000);
        string token = await s.Pair(), other = await s.Pair("Tablet");
        var phone = s.Settings.Now.Phones.All[0].TokenHash;
        Assert.True(s.Server.Alert("Claude has finished “Fix it”.", phone));
        Assert.False(s.Server.Alert("x", "unknown"));
        var alert = (JsonObject)(await s.State(token))["agentAlerts"]![0]!;
        Assert.Equal("Claude has finished “Fix it”.", (string?)alert["text"]);
        Assert.True((bool)(await s.State(token))["agentAlertsReady"]!);
        s.Session.Phase = Phase.Thinking;
        Assert.False((bool)(await s.State(token))["agentAlertsReady"]!);
        Assert.Null((await s.State(other))["agentAlerts"]);
        Assert.Equal(200, (await s.Bytes("GET", "/v1/speech/" + alert["id"], token)).Code);
        var ack = $$"""{"id": "{{alert["id"]}}"}""";
        await s.Ask("POST", "/v1/agent-alert/ack", ack, other);
        Assert.NotNull((await s.State(token))["agentAlerts"]);   // not another phone's to take away
        for (int i = 0; i < 2; i++) Assert.Equal(204, (await s.Ask("POST", "/v1/agent-alert/ack", ack, token)).Code);
        Assert.Null((await s.State(token))["agentAlerts"]);
        Assert.Equal(400, (await s.Ask("POST", "/v1/agent-alert/ack", "{}", token)).Code);
    });

    [Fact] public void TheLastAnswerGoesOnlyToThePhoneThatWasChosen() => Run(async s =>
    {
        string token = await s.Pair(), other = await s.Pair("Tablet");
        s.Session.Reply = "Something for the PC.";
        Assert.Null((await s.State(token))["reply"]);
        s.Server.Give("Something for the PC.", s.Settings.Now.Phones.All[0].TokenHash);
        Assert.Equal("Something for the PC.", (string?)(await s.State(token))["reply"]);
        Assert.Null((await s.State(other))["reply"]);
        await s.Ask("POST", "/v1/say", """{"text": "hello"}""", token, new() { ["X-Request-ID"] = "1" });
        Assert.Equal("Done: hello", (string?)(await s.State(token))["reply"]);
    });
}
