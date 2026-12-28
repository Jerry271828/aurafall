using System.Text.Json.Nodes;
using Jarvis.Core;

namespace Jarvis.Tests;

/// With the real Claude Code and the account it is signed in to, so only if asked for: JARVIS_REAL_CLAUDE=1. It costs a few short requests.
public sealed class RealClaudeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact] public void AnswersAndUsesATool()
    {
        if (Environment.GetEnvironmentVariable("JARVIS_REAL_CLAUDE") != "1") return;
        var folder = Directory.CreateTempSubdirectory("jarvis-real-").FullName;
        OneThread.Run(async () =>
        {
            var session = new Session();
            using var server = new McpServer();
            var calls = new List<string>();
            server.List = () => [JsonNode.Parse("""{"name":"room_temperature","description":"The temperature in the user's room.","inputSchema":{"type":"object","properties":{}}}""")];
            server.Call = (name, _, _) => { calls.Add(name); return Task.FromResult(new ToolResult("21 degrees")); };
            server.Start();
            using var agent = new Agent(session, new(folder), server, new(), Path.Combine(folder, "work")) { Prompt = () => "You are Jarvis. Reply in one short sentence." };
            int over = 0;
            agent.Finished += () => over++;
            await agent.Send("How warm is it in my room?");
            await OneThread.Until(() => over == 1, 90, "an answer");
            Assert.Equal(PhaseKind.Idle, session.Phase.Kind);
            Assert.Equal(["room_temperature"], calls);
            Assert.Contains("21", session.Reply);
            output.WriteLine(session.Reply);
            await agent.Send("And what did I just ask you about? One word.");
            await OneThread.Until(() => over == 2, 90, "a second answer");
            Assert.True(session.Reply.Contains("emperature") || session.Reply.Contains("arm"), session.Reply);
        }, 200);
        Directory.Delete(folder, true);
    }
}
