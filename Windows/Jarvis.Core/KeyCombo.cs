namespace Jarvis.Core;

/// With the numbers RegisterHotKey uses.
[Flags] public enum Modifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// "ctrl+shift+t", "enter", "f5". `Code` is Windows' virtual key; null for a character whose key depends on the keyboard layout, which is then in `Character`.
public sealed record KeyCombo(Modifiers Modifiers, ushort? Code, char? Character, string Name)
{
    private static readonly Dictionary<string, ushort> keys = new()
    {
        ["enter"] = 0x0D, ["return"] = 0x0D, ["tab"] = 0x09, ["space"] = 0x20, ["backspace"] = 0x08, ["escape"] = 0x1B, ["esc"] = 0x1B,
        ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D, ["home"] = 0x24, ["end"] = 0x23,
        ["pageup"] = 0x21, ["pgup"] = 0x21, ["pagedown"] = 0x22, ["pgdn"] = 0x22,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
        ["printscreen"] = 0x2C, ["apps"] = 0x5D, ["contextmenu"] = 0x5D, ["win"] = 0x5B,
    };
    /// These keys share a number with the number pad and need a mark that they are the others.
    private static readonly HashSet<ushort> extended = [0x2E, 0x2D, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x5B, 0x5D];
    public static bool IsExtended(ushort code) => extended.Contains(code);

    public static KeyCombo Parse(string text)
    {
        // "ctrl++" is ctrl and plus.
        var parts = text.Trim().ToLowerInvariant().Replace("++", "+plus").Split('+', StringSplitOptions.TrimEntries);
        var modifiers = Modifiers.None;
        foreach (var part in parts.SkipLast(1))
            modifiers |= part switch
            {
                "ctrl" or "control" => Modifiers.Ctrl,
                "alt" => Modifiers.Alt,
                "shift" => Modifiers.Shift,
                "win" or "windows" or "super" => Modifiers.Win,
                "cmd" or "command" or "option" or "opt" => throw new ToolException($"'{part}' is a key of the Mac. On Windows use ctrl, alt, shift or win."),
                _ => throw new ToolException($"Unknown modifier '{part}' in '{text}'."),
            };
        var key = parts[^1];
        if (keys.TryGetValue(key, out var code)) return new(modifiers, code, null, key);
        if (key.Length is 2 or 3 && key[0] == 'f' && int.TryParse(key[1..], out int number) && number is >= 1 and <= 24) return new(modifiers, (ushort)(0x6F + number), null, key);
        if (key == "plus") return new(modifiers, null, '+', "+");
        if (key.Length != 1) throw new ToolException($"Unknown key '{key}' in '{text}'.");
        if (char.IsAsciiLetterOrDigit(key[0])) return new(modifiers, char.ToUpperInvariant(key[0]), null, key);
        return new(modifiers, null, key[0], key);
    }

    /// Whether it can be used to call Jarvis. A letter alone, or with Shift, is needed for typing.
    public static string? ProblemAsShortcut(string text)
    {
        KeyCombo combo;
        try { combo = Parse(text); } catch (ToolException e) { return e.Message; }
        if (combo.Code is not { } code) return "Use a letter, a number, Space or a function key.";
        if ((combo.Modifiers & ~Modifiers.Shift) == 0 && code is < 0x70 or > 0x87) return "Add Ctrl, Alt or the Windows key.";
        if (combo is { Modifiers: Modifiers.Alt, Name: "tab" or "f4" or "space" or "esc" or "escape" } or { Modifiers: Modifiers.Ctrl, Name: "a" or "c" or "v" or "x" or "z" or "s" }) return "Windows or your apps need that one.";
        return null;
    }

    public override string ToString() =>
        string.Join("+", new[] { (Modifiers.Win, "Win"), (Modifiers.Ctrl, "Ctrl"), (Modifiers.Alt, "Alt"), (Modifiers.Shift, "Shift") }.Where(m => Modifiers.HasFlag(m.Item1)).Select(m => m.Item2)
            .Append(Name.Length == 1 ? Name.ToUpperInvariant() : char.ToUpperInvariant(Name[0]) + Name[1..]));
}
