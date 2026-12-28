using System.Runtime.InteropServices;
using Jarvis.Core;

namespace Jarvis.App;

/// Moves the mouse and presses keys. Everything it sends carries a mark, so the watch can tell it from the user's own.
internal static class Hands
{
    public const nuint Mark = 0x4A525653;   // "JRVS"

    private static void Send(CancellationToken pass, params Native.Input[] inputs)
    {
        Gate.Check(pass);
        SendAlways(inputs);
    }
    private static void SendAlways(params Native.Input[] inputs)
    {
        if (Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.Input>()) != inputs.Length)
            throw new ToolException("Windows didn't let Jarvis use the mouse and keyboard. Perhaps the PC is locked or Windows is asking for permission; the user has to do this part.");
    }

    private static Native.Input Mouse(uint flags, int x = 0, int y = 0, uint data = 0) => new() { Data = new() { Mouse = new() { X = x, Y = y, Flags = flags, Data = data, Extra = Mark } } };
    private static Native.Input Key(ushort code, ushort scan, uint flags) => new() { Type = 1, Data = new() { Key = new() { Code = code, Scan = scan, Flags = flags, Extra = Mark } } };

    /// One pixel aside and back, and a key that no keyboard has: only the watch notices it. Windows doesn't report a move that goes nowhere.
    public static void Knock()
    {
        var at = Native.Pointer;
        SendAlways(MoveTo(new(at.X > Native.GetSystemMetrics(76) ? at.X - 1 : at.X + 1, at.Y)), MoveTo(at), Key(0xE8, 0, 0), Key(0xE8, 0, Native.KeyUp));
    }

    /// With a key in between that no keyboard has, so that no app takes it for a call of its menu.
    public static void TapAlt() => SendAlways(Key(0x12, true), Key(0xE8, 0, 0), Key(0xE8, 0, Native.KeyUp), Key(0x12, false));

    // MARK: Mouse

    private static Native.Input MoveTo(ScreenPoint p)
    {
        // Windows wants 0 to 65535 across all screens together.
        int left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), width = Native.GetSystemMetrics(78), height = Native.GetSystemMetrics(79);
        static int Along(int at, int size) => (int)Math.Ceiling(at * 65536.0 / size);
        return Mouse(Native.MouseMove | Native.Absolute | Native.WholeDesk, Along(p.X - left, width), Along(p.Y - top, height));
    }

    /// Glides there quickly, so the user can see where it goes.
    public static async Task Move(ScreenPoint to, CancellationToken pass)
    {
        var from = Native.Pointer;
        double far = Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
        int steps = Math.Clamp((int)(far / 90), 1, 14);
        for (int i = 1; i <= steps; i++)
        {
            double t = (double)i / steps, eased = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            Send(pass, MoveTo(i == steps ? to : new((int)(from.X + (to.X - from.X) * eased), (int)(from.Y + (to.Y - from.Y) * eased))));
            if (i < steps) await Task.Delay(8, pass);
        }
        await Task.Delay(15, pass);   // for what lights up under the mouse
    }

    public static async Task Click(ScreenPoint at, bool isRight, int count, CancellationToken pass)
    {
        await Move(at, pass);
        var (down, up) = isRight ? (Native.RightDown, Native.RightUp) : (Native.LeftDown, Native.LeftUp);
        for (int i = 0; i < count; i++)
        {
            // Both in one go: a button must never stay down.
            Send(pass, Mouse(down), Mouse(up));
            if (i < count - 1) await Task.Delay(40, pass);
        }
    }

    public static async Task Drag(ScreenPoint from, ScreenPoint to, CancellationToken pass)
    {
        await Move(from, pass);
        Send(pass, Mouse(Native.LeftDown));
        try
        {
            await Task.Delay(60, pass);
            for (int i = 1; i <= 20; i++)
            {
                Send(pass, MoveTo(new(from.X + (to.X - from.X) * i / 20, from.Y + (to.Y - from.Y) * i / 20)));
                await Task.Delay(12, pass);
            }
            await Task.Delay(60, pass);
        }
        finally { SendAlways(Mouse(Native.LeftUp)); }   // also when stopped
    }

    public static async Task Scroll(ScreenPoint at, int right, int down, CancellationToken pass)
    {
        await Move(at, pass);
        for (int left = Math.Abs(down); left > 0; left -= 3)
        {
            Send(pass, Mouse(Native.Wheel, data: unchecked((uint)(-Math.Sign(down) * 40 * Math.Min(3, left)))));   // a third of a notch is a line
            await Task.Delay(12, pass);
        }
        for (int left = Math.Abs(right); left > 0; left -= 3)
        {
            Send(pass, Mouse(Native.SidewaysWheel, data: unchecked((uint)(Math.Sign(right) * 40 * Math.Min(3, left)))));
            await Task.Delay(12, pass);
        }
    }

    // MARK: Keyboard

    private static readonly (Modifiers One, ushort Code)[] modifiers = [(Modifiers.Ctrl, 0x11), (Modifiers.Alt, 0x12), (Modifiers.Shift, 0x10), (Modifiers.Win, 0x5B)];

    private static Native.Input Key(ushort code, bool isDown) =>
        Key(code, (ushort)Native.MapVirtualKey(code, 0), (KeyCombo.IsExtended(code) ? Native.KeyExtended : 0) | (isDown ? 0 : Native.KeyUp));

    public static void Press(KeyCombo keys, CancellationToken pass)
    {
        var (with, code) = (keys.Modifiers, keys.Code);
        if (code is null)
        {
            // Where "/" or "+" is depends on the keyboard the app in front uses.
            nint layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _));
            short found = Native.VkKeyScanEx(keys.Character!.Value, layout);
            if (found == -1) throw new ToolException($"This keyboard has no key for '{keys.Name}'. Use type_text for text.");
            code = (ushort)(found & 0xFF);
            if ((found >> 8 & 1) != 0) with |= Modifiers.Shift;
            if ((found >> 8 & 2) != 0) with |= Modifiers.Ctrl;
            if ((found >> 8 & 4) != 0) with |= Modifiers.Alt;
        }
        var held = modifiers.Where(m => with.HasFlag(m.One)).Select(m => m.Code).ToList();
        // All in one go, so that no Ctrl or Windows key can stay down.
        Send(pass, [.. held.Select(k => Key(k, true)), Key(code.Value, true), Key(code.Value, false), .. held.AsEnumerable().Reverse().Select(k => Key(k, false))]);
    }

    private static readonly KeyCombo enter = KeyCombo.Parse("enter"), softEnter = KeyCombo.Parse("shift+enter"), tab = KeyCombo.Parse("tab");

    /// How long an app gets for a character that isn't on the keyboard. Some, such as the Notepad of Windows 11, only look which one it was when they get to it:
    /// sent too quickly, all of them turn into the last one.
    internal static int CharacterPause = 25;

    /// As the keys of a keyboard where it has them, as every app understands those; everything else as characters.
    public static async Task Type(string text, bool softBreaks, CancellationToken pass)
    {
        await FreeKeys(pass);
        nint window = Native.GetForegroundWindow();
        void StillThere() { if (Native.GetForegroundWindow() != window) throw new ToolException($"Another window came to the front while typing ({OpenWindows.Front()?.App ?? "none"}), so the rest wasn't typed. Look at the screenshot."); }
        nint layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(window, out _));
        // An input method for Chinese, Japanese or Korean would take letters as the beginning of a word.
        bool hasKeys = (layout & 0x3FF) is not (0x04 or 0x11 or 0x12) && (Native.GetKeyState(0x14) & 1) == 0;
        var batch = new List<Native.Input>();
        async Task Flush()
        {
            if (batch.Count == 0) return;
            StillThere();
            Send(pass, [.. batch]);
            batch.Clear();
            await Task.Delay(10, pass);
        }
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is '\n' or '\t')
            {
                await Flush();
                await Task.Delay(20, pass);
                StillThere();
                Press(rune.Value == '\t' ? tab : softBreaks ? softEnter : enter, pass);
                await Task.Delay(30, pass);   // a new line is more work for an app than a letter
            }
            else if (hasKeys && rune.IsBmp && KeyFor((char)rune.Value, layout) is { } key)
            {
                if (key.IsShifted)
                {
                    // Shift gets a moment of its own on both sides, as with fingers: some apps look at it a little later than at the key.
                    await Flush();
                    StillThere();
                    Send(pass, Key(0x10, true));
                    try
                    {
                        await Task.Delay(12, pass);
                        Send(pass, Key(key.Code, true), Key(key.Code, false));
                        await Task.Delay(12, pass);
                    }
                    finally { SendAlways(Key(0x10, false)); }   // also when stopped
                    await Task.Delay(8, pass);
                    continue;
                }
                batch.Add(Key(key.Code, true));
                batch.Add(Key(key.Code, false));
                if (batch.Count >= 8) await Flush();   // about 400 letters a second; much faster than that, some apps lose a few
            }
            else
            {
                await Flush();
                StillThere();
                var units = rune.ToString();
                Send(pass, [.. units.Select(u => Key(0, u, Native.KeyUnicode)), .. units.Select(u => Key(0, u, Native.KeyUnicode | Native.KeyUp))]);
                await Task.Delay(CharacterPause, pass);
            }
        }
        await Flush();
    }

    /// The key that types this character alone or with Shift. Not one that waits for the next letter, as ^ does on some keyboards.
    private static (ushort Code, bool IsShifted)? KeyFor(char character, nint layout)
    {
        short found = Native.VkKeyScanEx(character, layout);
        if (found == -1 || (found >> 8 & ~1) != 0) return null;
        var code = (ushort)(found & 0xFF);
        return (Native.MapVirtualKeyEx(code, 2, layout) & 0x80000000) != 0 ? null : (code, (found >> 8 & 1) != 0);
    }

    /// With Ctrl or the Windows key held, letters would be shortcuts.
    internal static async Task FreeKeys(CancellationToken pass)
    {
        for (int i = 0; i < 40; i++)
        {
            if (modifiers.All(m => Native.GetAsyncKeyState(m.Code) >= 0) && Native.GetAsyncKeyState(0x5C) >= 0) return;
            await Task.Delay(50, pass);
        }
        throw new ToolException("The user is holding down Ctrl, Alt, Shift or the Windows key, so nothing was done.");
    }
}
