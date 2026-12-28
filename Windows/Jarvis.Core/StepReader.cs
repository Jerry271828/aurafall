using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// Picks finished steps out of `{"steps": [{…}, {…` while it is still being written.
/// Anything unusual ends it, and the steps wait for the whole call as always.
public sealed class StepReader
{
    private const int LongestHead = 4096;
    private readonly List<byte> buffer = [];
    private int depth;
    private bool inString, isEscaped, isReading, hasStopped, wantsObject = true;

    private JsonNode? Parsed() { try { return JsonNode.Parse(buffer.ToArray()); } catch (JsonException) { return null; } }

    public List<JsonObject> Read(string piece)
    {
        var finished = new List<JsonObject>();
        if (hasStopped) return finished;
        foreach (byte b in Encoding.UTF8.GetBytes(piece))
        {
            if (!isReading)
            {
                // The beginning is checked once before anything is done: another list, or one that isn't JSON, waits for the whole call.
                if (buffer.Count >= LongestHead) { hasStopped = true; break; }
                buffer.Add(b);
                if (!inString && depth == 1 && b == '[')
                {
                    buffer.AddRange("]}"u8.ToArray());
                    if (Parsed() is not JsonObject head || head["steps"] is not JsonArray { Count: 0 }) { hasStopped = true; break; }
                    buffer.Clear();
                    isReading = true;
                }
            }
            else if (depth == 2)
            {
                if (b is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r') continue;
                if (!wantsObject && b == ',') { wantsObject = true; continue; }
                if (!wantsObject || b != '{') { hasStopped = true; break; }
                buffer.Add(b);
            }
            else buffer.Add(b);

            if (inString)
            {
                if (isEscaped) isEscaped = false;
                else if (b == '\\') isEscaped = true;
                else if (b == '"') inString = false;
            }
            else if (b == '"') inString = true;
            else if (b is (byte)'{' or (byte)'[') depth++;
            else if (b is (byte)'}' or (byte)']')
            {
                depth--;
                if (!isReading || depth != 2) continue;
                if (Parsed() is not JsonObject step) { hasStopped = true; break; }
                finished.Add(step);
                buffer.Clear();
                wantsObject = false;
            }
        }
        return finished;
    }
}
