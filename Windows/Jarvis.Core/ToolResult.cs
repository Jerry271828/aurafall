using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// Something a tool can't do, in words for Claude.
public class ToolException(string message) : Exception(message);

/// The user took over or said stop, so nothing else of this request may happen.
public sealed class StoppedException() : ToolException("Stopped by the user. Nothing else of this request may be done.");

/// What a tool gives back: text, and perhaps a picture of the screen.
public sealed record ToolResult(string Text, byte[]? Jpeg = null, bool IsError = false)
{
    /// It may not have worked, so Claude has to look.
    public bool IsDoubtful { get; init; }

    public static ToolResult Error(string text) => new(text, IsError: true);

    public JsonObject ToJson()
    {
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = Text });
        if (Jpeg is { } jpeg)
            content.Add((JsonNode)new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(jpeg), ["mimeType"] = "image/jpeg" });
        return new JsonObject { ["content"] = content, ["isError"] = IsError };
    }
}

/// Reads the arguments Claude wrote. It sometimes writes numbers as text.
public static class Arguments
{
    public static string? Text(this JsonObject a, string name) =>
        a[name] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    public static string NeededText(this JsonObject a, string name) =>
        a.Text(name) is { Length: > 0 } s ? s : throw new ToolException($"Missing '{name}'.");

    public static double? Number(this JsonObject a, string name)
    {
        if (a[name] is not JsonValue v) return null;
        double? number = v.TryGetValue(out double d) ? d
            : v.TryGetValue(out string? s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : null;
        return number is { } n && double.IsFinite(n) ? n : null;
    }

    public static double NeededNumber(this JsonObject a, string name) => a.Number(name) ?? throw new ToolException($"Missing number '{name}'.");

    public static int? Whole(this JsonObject a, string name) =>
        a.Number(name) is { } n ? (int)Math.Clamp(Math.Round(n), int.MinValue, int.MaxValue) : null;

    public static bool Flag(this JsonObject a, string name) =>
        a[name] is JsonValue v && (v.TryGetValue(out bool b) ? b : v.TryGetValue(out string? s) && s == "true");
}
