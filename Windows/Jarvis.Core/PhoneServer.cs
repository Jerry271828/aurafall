using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// A phone the user paired. Only a SHA-256 of its token is kept, so the settings file can't be used to pose as it.
public sealed record PairedPhone(string Name, string Platform, string TokenHash, DateTimeOffset Paired);

/// What phones are shown. Made on the thread of the bar whenever something changes; read from any thread.
public sealed record PhoneState(long Seq, string Phase, string Label, string? Heard, string? Reply, string? Question, Confirmation? Confirm, string? AskedBy, string? Speech = null)
{
    /// An answer the user at the PC handed to one phone.
    public (string Phone, string Text, string? Speech)? Given { get; init; }
    public Items<PhoneAlert> Alerts { get; init; } = Items<PhoneAlert>.None;
    /// Nothing is going on, so a phone may read out what has ended.
    public bool IsFree { get; init; }
}

/// Something a phone started has ended. Kept until the phone says that it has told its user.
public sealed record PhoneAlert(Guid Id, string Phone, string Text);

/// The phone protocol of docs/ecosystem.md, version 1: pair, say with text or a recording, state, events, spoken replies, confirm, stop, alerts, unpair.
/// Only on 127.0.0.1, and only while the user has switched it on. No screen, no wake word.
public sealed class PhoneServer : IDisposable
{
    public const int Port = 47615;
    public const string Host = "127.0.0.1:47615";
    private const int MaxHead = 16 * 1024, MaxBody = 64 * 1024, MaxRecording = 60 * Wave.Rate * 2 + 4096, MostAlerts = 24, KeptSpeeches = 4, MostWrongCodes = 5, KeptAnswers = 200;
    public static readonly TimeSpan CodeLasts = TimeSpan.FromMinutes(5), AnswersLast = TimeSpan.FromMinutes(10), Heartbeat = TimeSpan.FromSeconds(15);
    private const string CodeLetters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    private readonly SettingsStore settings;
    private readonly SynchronizationContext thread;
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource closing = new();
    private readonly Lock guard = new();
    private readonly Dictionary<string, (DateTimeOffset At, string Status, JsonObject Body)> answers = [];
    private TcpListener? listener;
    private (string Code, DateTimeOffset Ends, int Wrong)? pairing;
    private bool isCodeBurnt;
    private volatile PhoneState state = new(0, "idle", "Ready", null, null, null, null, null) { IsFree = true };
    /// Whose request is under way: a phone's token hash, or null for the PC's own user. And what that phone said. Only on the thread of the bar.
    private string? askedBy, phoneSaid;
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// What a phone says, on the thread of the bar. Returns the status: accepted, stopped or nothing.
    public Func<string, string> Say { get; set; } = _ => "nothing";
    public Action Stop { get; set; } = () => { };
    /// Turns a recording into words on this PC. Null while there is nothing to do that with.
    public Func<float[], CancellationToken, Task<string>>? Hear { get; set; }
    /// Unpacks AAC, or null if this PC can't.
    public Func<byte[], float[]?> Unpack { get; set; } = _ => null;
    /// Makes sound of a sentence, for phones. Null: phones read replies with their own voice.
    public Func<string, CancellationToken, (float[] Sound, int Rate)>? Voice { get; set; }
    private readonly List<PhoneSpeech> speeches = [];   // under `guard`
    private (string Phone, string Text, string? Speech)? given;

    /// The yes or no of a phone, on the thread of the bar. False: that question isn't waiting any more.
    public Func<Guid, bool, bool> Decide { get; set; } = (_, _) => false;
    /// The name the phone is told for this PC.
    public string PcName { get; init; } = Environment.MachineName;
    public int ListeningPort { get; private set; }

    /// `thread`: the bar's, where everything a phone asks for is done.
    public PhoneServer(SettingsStore settings, SynchronizationContext thread, TimeProvider? clock = null) =>
        (this.settings, this.thread, this.clock) = (settings, thread, clock ?? TimeProvider.System);

    /// Throws a ToolException in words for the user if the port is taken.
    public void Start(int port = Port)
    {
        if (listener is not null) return;
        var now = new TcpListener(IPAddress.Loopback, port);   // never another address: nothing from the network reaches it
        try { now.Start(); }
        catch (SocketException) { throw new ToolException($"Port {port} is in use by another program, so phones can't connect."); }
        listener = now;
        ListeningPort = ((IPEndPoint)now.LocalEndpoint).Port;
        _ = Accept(now);
    }

    public void Dispose()
    {
        closing.Cancel();
        listener?.Stop();
        listener = null;
        lock (guard) foreach (var speech in speeches) speech.Cancel();
        changed.TrySetResult();
    }

    // MARK: Pairing

    /// A new code, which replaces the one before. 10 letters and digits, for 5 minutes, once.
    public string NewCode()
    {
        var code = new string([.. Enumerable.Range(0, 10).Select(_ => CodeLetters[RandomNumberGenerator.GetInt32(CodeLetters.Length)])]);
        lock (guard) { pairing = (code, clock.GetUtcNow() + CodeLasts, 0); isCodeBurnt = false; }
        return code;
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private PairedPhone? PhoneOf(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("authorization", out var given) || !given.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        var hash = Encoding.ASCII.GetBytes(Hash(given["Bearer ".Length..].Trim()));
        return settings.Now.Phones.All.FirstOrDefault(p => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(p.TokenHash), hash));
    }

    // MARK: State

    /// The request under way is a phone's, so its answer is for the phone, not to be read aloud at the PC. On the thread of the bar.
    public bool IsPhonesTurn => askedBy is not null;
    /// That phone.
    public string? AskingPhone => askedBy;

    /// The user at the PC asked something: what comes of it isn't shown to phones. On the thread of the bar.
    public void AskedAtPc() => (askedBy, phoneSaid) = (null, null);

    /// Called on the thread of the bar whenever the session changes.
    public void Publish(Session session)
    {
        var phase = session.IsListening ? "thinking" : session.Phase.Kind switch
        {
            PhaseKind.Idle => "idle", PhaseKind.Thinking => "thinking", PhaseKind.Acting => "acting",
            PhaseKind.Asking => "asking", PhaseKind.Confirming => "confirming", _ => "error",
        };
        // What is still being written isn't a reply yet, and a reply comes together with its sound.
        var reply = session.IsWorking || session.Reply.Length == 0 ? null : session.Reply;
        Show(state with
        {
            Phase = phase, Label = session.Label, Heard = phoneSaid, Reply = reply, Question = session.Phase.Kind == PhaseKind.Asking ? session.Phase.Text : null, Confirm = session.Confirmation, AskedBy = askedBy,
            Speech = askedBy is { } asker && reply is not null ? SpeechFor(reply, asker) : null, Given = given, IsFree = !session.IsWorking && !session.IsListening,
        });
    }

    private void Show(PhoneState next)
    {
        var now = state;
        if (next with { Seq = now.Seq } == now) return;
        state = next with { Seq = now.Seq + 1 };
        var was = Interlocked.Exchange(ref changed, new(TaskCreationOptions.RunContinuationsAsynchronously));
        was.TrySetResult();
    }

    private string? SpeechFor(string text, string phone, string? id = null)
    {
        if (Voice is not { } voice) return null;
        lock (guard)
        {
            if (speeches.LastOrDefault(s => s.Text == text && s.Phone == phone && (id is null || s.Id == id)) is { } known) return known.Id;
            var made = new PhoneSpeech(text, phone, voice, id);
            speeches.Add(made);
            while (speeches.Count > KeptSpeeches) { speeches[0].Cancel(); speeches.RemoveAt(0); }
            return made.Id;
        }
    }

    /// Hands an answer of the PC to one phone, because the user chose to. Until that phone asks for something itself.
    public void Give(string text, string phone)
    {
        given = (phone, text, SpeechFor(text, phone));
        Show(state with { Given = given });
    }

    /// Tells a phone that something it started has ended. False: it isn't paired any more.
    public bool Alert(string text, string phone)
    {
        if (settings.Now.Phones.All.All(p => p.TokenHash != phone)) return false;
        var alerts = state.Alerts.All.Append(new(Guid.NewGuid(), phone, text)).ToList();
        while (alerts.Count(a => a.Phone == phone) > MostAlerts) alerts.Remove(alerts.First(a => a.Phone == phone));
        Show(state with { Alerts = new(alerts) });
        return true;
    }

    /// As one phone sees it: what belongs to a request is only shown to the phone that asked.
    internal static JsonObject View(PhoneState s, PairedPhone phone)
    {
        bool isOwn = s.AskedBy == phone.TokenHash;
        var gift = !isOwn && s.Given is { } g && g.Phone == phone.TokenHash ? s.Given : null;
        var view = new JsonObject
        {
            ["seq"] = s.Seq, ["phase"] = s.Phase, ["label"] = s.Label, ["lang"] = "en",
            ["heard"] = isOwn ? s.Heard : null, ["reply"] = isOwn ? s.Reply : gift?.Text, ["question"] = isOwn ? s.Question : null,
            ["confirm"] = isOwn && s.Confirm is { } c ? new JsonObject { ["id"] = c.Id.ToString(), ["what"] = c.What } : null,
            ["speech"] = isOwn ? s.Speech : gift?.Speech, ["away"] = false,
        };
        if (s.Alerts.All.Where(a => a.Phone == phone.TokenHash).ToList() is { Count: > 0 } alerts)
        {
            view["agentAlerts"] = new JsonArray([.. alerts.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id.ToString(), ["text"] = a.Text, ["lang"] = "en" })]);
            view["agentAlertsReady"] = s.IsFree;
        }
        return view;
    }

    // MARK: Serving

    private async Task Accept(TcpListener on)
    {
        while (!closing.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await on.AcceptTcpClientAsync(closing.Token); }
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
        HttpRequest? request;
        using (var patience = CancellationTokenSource.CreateLinkedTokenSource(closing.Token))
        {
            patience.CancelAfter(TimeSpan.FromSeconds(30));
            // Only a paired phone may send something as long as a recording.
            try { request = await HttpRequest.Read(stream, MaxHead, r => r.Path == "/v1/say" && r.Headers.GetValueOrDefault("content-type", "").StartsWith("audio/", StringComparison.OrdinalIgnoreCase) && PhoneOf(r) is not null ? MaxRecording : MaxBody, patience.Token); }
            catch (TooLongException)
            {
                await Send(stream, "413 Payload Too Large", Error("That is too long."));
                await Drain(stream);
                return;
            }
        }
        if (request is null) { await Send(stream, "400 Bad Request", Error("That request wasn't understood.")); return; }
        if (request is { Method: "GET", Path: "/v1/events" } && Refusal(request) is null && PhoneOf(request) is { } phone)
        {
            await Events(stream, phone);
            return;
        }
        if (request.Method == "GET" && request.Path.StartsWith("/v1/speech/", StringComparison.Ordinal) && Refusal(request) is null && PhoneOf(request) is { } listener && Speech(request.Path, listener) is { } speech)
        {
            if (request.Path.EndsWith("/parts", StringComparison.Ordinal))
            {
                await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"u8.ToArray(), closing.Token);
                long from = request.Headers.TryGetValue("x-from", out var has) && long.TryParse(has, out long n) ? n : 0;
                await foreach (var piece in speech.Pieces(from, closing.Token)) { await stream.WriteAsync(piece, closing.Token); await stream.FlushAsync(closing.Token); }
            }
            else if (await speech.Whole(closing.Token) is { } file)
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: audio/wav\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: {file.Length}\r\n\r\n"), closing.Token);
                await stream.WriteAsync(file, closing.Token);
            }
            else await Send(stream, "503 Service Unavailable", Error("That can't be read aloud here."));
            return;
        }
        var (status, body) = await Answer(request);
        await Send(stream, status, body);
    }

    private PhoneSpeech? Speech(string path, PairedPhone phone)
    {
        var id = path["/v1/speech/".Length..];
        if (id.EndsWith("/parts", StringComparison.Ordinal)) id = id[..^"/parts".Length];
        lock (guard) if (speeches.FirstOrDefault(s => s.Id == id && s.Phone == phone.TokenHash) is { } known) return known;
        // An alert is only turned into sound once the phone wants it.
        return Voice is { } voice && state.Alerts.All.FirstOrDefault(a => a.Id.ToString() == id && a.Phone == phone.TokenHash) is { } alert ? new(alert.Text, phone.TokenHash, voice, id) : null;
    }

    private async Task Send(Stream stream, string status, JsonObject? body)
    {
        var bytes = body is null ? [] : Encoding.UTF8.GetBytes(body.ToJsonString());
        var head = $"HTTP/1.1 {status}\r\nConnection: close\r\nCache-Control: no-store\r\nContent-Length: {bytes.Length}\r\n{(body is null ? "" : "Content-Type: application/json\r\n")}\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), closing.Token);
        await stream.WriteAsync(bytes, closing.Token);
        await stream.FlushAsync(closing.Token);
    }

    /// Reads what is left of a request that is refused for its length. Closed with it unread, Windows resets the connection, and the phone never sees the answer.
    private async Task Drain(NetworkStream stream)
    {
        stream.Socket.Shutdown(SocketShutdown.Send);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        patience.CancelAfter(TimeSpan.FromSeconds(2));
        var buffer = new byte[16 * 1024];
        for (long left = 8 * 1024 * 1024; left > 0;)
        {
            int read = await stream.ReadAsync(buffer, patience.Token);
            if (read == 0) return;
            left -= read;
        }
    }

    private static JsonObject Error(string sentence) => new() { ["error"] = sentence };

    /// What every request has to pass, before it is even looked at.
    private (string, JsonObject)? Refusal(HttpRequest request)
    {
        // Only addressed to this PC as itself: a web page that renames a site to 127.0.0.1 still sends its own name.
        if (!request.Headers.TryGetValue("host", out var host) || host != Host) return ("403 Forbidden", Error("Not allowed."));
        if (request.Headers.ContainsKey("origin")) return ("403 Forbidden", Error("Not allowed from a web page."));
        if (request.Headers.ContainsKey("tailscale-funnel-request")) return ("403 Forbidden", Error("Not allowed from the internet."));
        if (request.Method == "POST" && (!request.Headers.TryGetValue("x-aurafall", out var mark) || mark != "1")) return ("403 Forbidden", Error("Not allowed."));
        if (request.Method == "POST" && !request.Headers.ContainsKey("content-length")) return ("411 Length Required", Error("Content-Length is missing."));
        return null;
    }

    internal async Task<(string Status, JsonObject? Body)> Answer(HttpRequest request)
    {
        if (Refusal(request) is { } refused) return refused;
        if (!request.Path.StartsWith("/v1/", StringComparison.Ordinal)) return ("404 Not Found", Error("There is no web app on Windows. Use the Jarvis app on your phone."));
        if (request is { Method: "POST", Path: "/v1/pair" }) return Pair(request);
        if (PhoneOf(request) is not { } phone) return ("401 Unauthorized", Error("This phone isn't paired (any more). Pair it again in Jarvis's settings on the PC."));
        return (request.Method, request.Path) switch
        {
            ("GET", "/v1/state") => ("200 OK", View(state, phone)),
            ("POST", "/v1/say") => await Said(request, phone),
            ("POST", "/v1/confirm") => await Confirmed(request),
            ("POST", "/v1/stop") => await OnBar(() => { Stop(); return ("204 No Content", (JsonObject?)null); }),
            ("POST", "/v1/unpair") => Unpair(phone),
            ("POST", "/v1/agent-alert/ack") => await Told(request, phone),
            ("GET" or "POST", "/v1/wake" or "/v1/screen" or "/v1/screen/video") => ("404 Not Found", Error("This PC can't do that yet.")),
            _ when request.Path.StartsWith("/v1/speech/", StringComparison.Ordinal) => ("404 Not Found", Error("That reply is gone.")),
            ("GET" or "POST", _) => ("404 Not Found", Error("Unknown.")),
            _ => ("405 Method Not Allowed", Error("Not allowed.")),
        };
    }

    private static JsonObject? Json(HttpRequest request)
    {
        try { return JsonNode.Parse(request.Body) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private (string, JsonObject?) Pair(HttpRequest request)
    {
        if (Json(request) is not { } body || body.Text("code") is not { } code) return ("400 Bad Request", Error("The code is missing."));
        lock (guard)
        {
            if (isCodeBurnt) return ("429 Too Many Requests", Error("Too many wrong codes. Show a new one on the PC."));
            if (pairing is not { } now || clock.GetUtcNow() > now.Ends) return ("403 Forbidden", Error("This code isn't valid (any more). Show a new one on the PC."));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(now.Code)))
            {
                if (now.Wrong + 1 >= MostWrongCodes) { pairing = null; isCodeBurnt = true; }
                else pairing = now with { Wrong = now.Wrong + 1 };
                return ("403 Forbidden", Error("That code is wrong."));
            }
            pairing = null;   // once
        }
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string Short(string? text, string otherwise) => text is { Length: > 0 } t ? t[..Math.Min(t.Length, 60)] : otherwise;
        var phone = new PairedPhone(Short(body.Text("name"), "A phone"), Short(body.Text("platform"), "unknown"), Hash(token), clock.GetUtcNow());
        settings.Change(s => s with { Phones = new([.. s.Phones.All, phone]) });
        return ("200 OK", new JsonObject { ["token"] = token, ["mac"] = PcName });
    }

    private (string, JsonObject?) Unpair(PairedPhone phone)
    {
        settings.Change(s => s with { Phones = new([.. s.Phones.All.Where(p => p.TokenHash != phone.TokenHash)]) });
        return ("204 No Content", null);
    }

    private async Task<(string, JsonObject?)> Said(HttpRequest request, PairedPhone phone)
    {
        if (!request.Headers.TryGetValue("x-request-id", out var id) || id.Length is 0 or > 100) return ("400 Bad Request", Error("X-Request-ID is missing."));
        var type = request.Headers.GetValueOrDefault("content-type", "").Split(';')[0].Trim().ToLowerInvariant();
        float[]? recording = null;
        string? text = null;
        if (type.StartsWith("audio/", StringComparison.Ordinal))
        {
            if (request.Headers.GetValueOrDefault("x-language", "en") is "zh" or "yue") return ("503 Service Unavailable", Error("Your PC understands only English speech so far. Type instead."));
            try { recording = type switch { "audio/wav" or "audio/x-wav" or "audio/wave" => Wave.Read(request.Body), "audio/aac" => Unpack(request.Body), _ => null }; }
            catch (InvalidDataException) { }
            if (recording is null) return ("415 Unsupported Media Type", Error("That recording can't be used."));
            if (Hear is null) return ("503 Service Unavailable", Error("Your PC can't understand speech yet. In Jarvis's settings there, switch on “Hold a key to talk” once, which fetches what it needs. Or type instead."));
            if (recording.Length > 61 * Wave.Rate) return ("413 Payload Too Large", Error("That is too long. Say it in less than a minute."));
        }
        else if (Json(request)?.Text("text") is { } typed) text = typed;
        else return ("400 Bad Request", Error("The text is missing."));
        var key = phone.TokenHash + " " + id;
        // The same request never runs twice: a phone that didn't get the answer asks again with the same ID.
        lock (guard)
        {
            var now = clock.GetUtcNow();
            foreach (var old in answers.Where(a => now - a.Value.At > AnswersLast).Select(a => a.Key).ToList()) answers.Remove(old);
            if (answers.TryGetValue(key, out var before)) return (before.Status, (JsonObject)before.Body.DeepClone());
            answers[key] = (now, "202 Accepted", new JsonObject { ["status"] = "accepted", ["heard"] = text ?? "" });   // while it runs, a repeat is told so and doesn't run it again
            while (answers.Count > KeptAnswers) answers.Remove(answers.MinBy(a => a.Value.At).Key);
        }
        if (recording is not null)
        {
            (string, JsonObject?) Settled(string status, string heard)
            {
                var body = new JsonObject { ["status"] = status, ["heard"] = heard };
                lock (guard) answers[key] = (clock.GetUtcNow(), "200 OK", (JsonObject)body.DeepClone());
                return ("200 OK", body);
            }
            if (Wave.Peak(recording) < 0.002f) return Settled("nothing", "");
            try { text = HeardNames.Correct((await Hear!(recording, closing.Token)).Trim()); }
            catch (Exception e) when (e is not OperationCanceledException) { lock (guard) answers.Remove(key); return ("503 Service Unavailable", Error("Your words couldn't be understood. Try again, or type.")); }
            if (!text.Any(char.IsLetterOrDigit)) return Settled("nothing", "");
            // A phone that is locked may lie anywhere: a voice near it gives no yes.
            if (request.Headers.GetValueOrDefault("x-locked") == "1" && state.Confirm is not null && Words.IsYes(text)) return Settled("locked", text);
        }
        var said = await OnBar(() =>
        {
            given = null;
            (askedBy, phoneSaid) = (phone.TokenHash, text!.Trim());
            return Say(text.Trim());
        });
        var answer = new JsonObject { ["status"] = said, ["heard"] = text!.Trim() };
        lock (guard) answers[key] = (clock.GetUtcNow(), "200 OK", (JsonObject)answer.DeepClone());
        return ("200 OK", answer);
    }

    /// The phone has told its user about an alert. Saying so twice does no harm.
    private async Task<(string, JsonObject?)> Told(HttpRequest request, PairedPhone phone)
    {
        if (!Guid.TryParse(Json(request)?.Text("id"), out var id)) return ("400 Bad Request", Error("id is needed."));
        return await OnBar(() =>
        {
            Show(state with { Alerts = new([.. state.Alerts.All.Where(a => a.Id != id || a.Phone != phone.TokenHash)]) });
            return ("204 No Content", (JsonObject?)null);
        });
    }

    private async Task<(string, JsonObject?)> Confirmed(HttpRequest request)
    {
        if (Json(request) is not { } body || !Guid.TryParse(body.Text("id"), out var id) || body["approve"] is not JsonValue v || !v.TryGetValue(out bool approve))
            return ("400 Bad Request", Error("id and approve are needed."));
        return await OnBar(() => Decide(id, approve) ? ("204 No Content", (JsonObject?)null) : ("409 Conflict", Error("That question isn't waiting any more.")));
    }

    private Task<T> OnBar<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        thread.Post(_ => { try { done.SetResult(work()); } catch (Exception e) { done.SetException(e); } }, null);
        return done.Task.WaitAsync(TimeSpan.FromSeconds(10), closing.Token);
    }

    private async Task Events(Stream stream, PairedPhone phone)
    {
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"u8.ToArray(), closing.Token);
        long sent = -1;
        while (!closing.IsCancellationRequested)
        {
            var waiting = changed.Task;
            var now = state;
            // An unpaired phone hears nothing more.
            if (!settings.Now.Phones.All.Any(p => p.TokenHash == phone.TokenHash)) return;
            if (now.Seq != sent)
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes($"event: state\ndata: {View(now, phone).ToJsonString()}\n\n"), closing.Token);
                sent = now.Seq;
            }
            if (await Task.WhenAny(waiting, Task.Delay(Heartbeat, clock, closing.Token)) != waiting) await stream.WriteAsync(": still here\n\n"u8.ToArray(), closing.Token);
            await stream.FlushAsync(closing.Token);
        }
    }
}
