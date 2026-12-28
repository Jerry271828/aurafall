using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Jarvis.Core;

namespace Jarvis.Tests;

/// Against a pretend OpenAI on this computer: nothing leaves it, and nothing costs anything.
public sealed class LiveGuideTests
{
    private sealed class PretendAi : IDisposable
    {
        private readonly HttpListener site = new();
        public readonly Uri Address;
        public readonly List<JsonObject> Got = [];
        public string? Key;
        public string[] Answers = ["""{"type":"response.created"}""", """{"type":"response.output_text.delta","delta":"Top "}""", """{"type":"response.output_text.delta","delta":"right."}""", """{"type":"response.done","response":{"status":"completed"}}"""];
        public PretendAi()
        {
            for (int port = Random.Shared.Next(20000, 40000); ; port++)
                try { site.Prefixes.Clear(); site.Prefixes.Add($"http://localhost:{port}/"); site.Start(); Address = new($"ws://localhost:{port}/"); break; } catch (HttpListenerException) { }
            _ = Task.Run(async () =>
            {
                var visit = await site.GetContextAsync();
                Key = visit.Request.Headers["Authorization"];
                var socket = (await visit.AcceptWebSocketAsync(null)).WebSocket;
                var buffer = new byte[1 << 20];
                while (true)
                {
                    int n = 0;
                    ValueWebSocketReceiveResult got;
                    do { got = await socket.ReceiveAsync(buffer.AsMemory(n), default); n += got.Count; } while (!got.EndOfMessage);
                    var message = (JsonObject)JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, n))!;
                    lock (Got) Got.Add(message);
                    if ((string?)message["type"] == "response.create") foreach (var a in Answers) await socket.SendAsync(Encoding.UTF8.GetBytes(a), WebSocketMessageType.Text, true, default);
                }
            });
        }
        public int Pictures { get { lock (Got) return Got.Count(g => (string?)g["type"] == "conversation.item.create"); } }
        public void Dispose() => site.Close();
    }

    private static readonly ScreenMapping screen = ScreenMapping.For(new(0, 0, 800, 600));
    private static (LiveGuide, Session) Make(PretendAi ai, Func<int, Picture> shot, double seconds = 10)
    {
        int n = 0;
        var session = new Session();
        return (new(session, _ => Task.FromResult(shot(n++))) { Address = ai.Address, Key = " sk-test ", Between = TimeSpan.FromMilliseconds(20), Longest = TimeSpan.FromSeconds(seconds) }, session);
    }

    [Fact] public async Task SendsAtMostFourPicturesAndShowsTheAdvice()
    {
        using var ai = new PretendAi();
        var (live, session) = Make(ai, n => new([(byte)(n / 2)], screen, false));   // each is there twice
        await live.Run("Where is it?", default);
        Assert.Equal("Top right.", session.Reply);
        Assert.Equal(4, ai.Pictures);   // the same picture isn't sent again
        Assert.Equal("Bearer sk-test", ai.Key);
        Assert.Contains("You cannot act", ai.Got[1].ToJsonString());
        Assert.DoesNotContain("tools", ai.Got[1].ToJsonString());
        Assert.Equal(PhaseKind.Idle, session.Phase.Kind);
    }

    [Fact] public async Task NeverWithAPasswordAppOnTheScreen()
    {
        using var ai = new PretendAi();
        var (live, session) = Make(ai, _ => new([1], screen, true));
        await live.Run("Where is it?", default);
        Assert.Contains("password app", session.Reply);
        Assert.Empty(ai.Got);
        Assert.Null(ai.Key);   // not even a connection
    }

    [Fact] public async Task StopsAtOnceAndByItself()
    {
        using var ai = new PretendAi { Answers = [] };   // never answers
        var (live, session) = Make(ai, _ => new([1], screen, false), 0.6);
        await live.Run("Where is it?", default);
        Assert.Equal("Live view timed out.", session.Reply);
        using var other = new PretendAi { Answers = [] };
        (live, session) = Make(other, _ => new([1], screen, false));
        using var stop = new CancellationTokenSource(300);
        var clock = Environment.TickCount64;
        await live.Run("Where is it?", stop.Token);
        Assert.True(Environment.TickCount64 - clock < 2000);
        Assert.Equal(("", PhaseKind.Idle), (session.Reply, session.Phase.Kind));
    }

    [Fact] public async Task WithoutAKeyNothingIsSent()
    {
        using var ai = new PretendAi();
        var (live, session) = Make(ai, _ => throw new InvalidOperationException("The screen was looked at."));
        live.Key = "";
        await live.Run("Where is it?", default);
        Assert.Equal(LiveGuide.NeedsKey, session.Reply);
        live.Key = "x";
        await live.Run("", default);
        Assert.Equal(LiveGuide.NeedsKey, session.Reply);
        Assert.Empty(ai.Got);
    }

    [Fact] public async Task ARefusalNeverShowsTheKey()
    {
        using var ai = new PretendAi { Answers = ["""{"type":"error","error":{"message":"Incorrect API key provided: sk-test"}}"""] };
        var (live, session) = Make(ai, _ => new([1], screen, false));
        await live.Run("Where is it?", default);
        Assert.Contains("Check your OpenAI key", session.Reply);
        Assert.DoesNotContain("sk-test", session.Reply);
    }

    [Theory] [InlineData("/live Where is it?", "Where is it?")] [InlineData("/live", "")] [InlineData("/lively", null)] [InlineData("tell me about /live", null)]
    public void OnlyWhenAskedFor(string text, string? question) => Assert.Equal(question, LiveGuide.Question(text));
}
