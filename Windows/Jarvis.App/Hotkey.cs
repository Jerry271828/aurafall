using System.Windows.Interop;
using Jarvis.Core;

namespace Jarvis.App;

/// The shortcut that opens the bar from any app.
internal sealed class Hotkey : IDisposable
{
    private const int Id = 1;
    // A window that is never shown, only there to be told.
    private readonly HwndSource window = new(new HwndSourceParameters("Jarvis shortcut") { ParentWindow = -3 });
    public event Action? Pressed;

    public Hotkey() => window.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
    {
        if (message == Native.HotkeyMessage) { handled = true; Pressed?.Invoke(); }
        return 0;
    });

    /// Returns why it can't be used, or null.
    public string? Set(string text)
    {
        Native.UnregisterHotKey(window.Handle, Id);
        if (KeyCombo.ProblemAsShortcut(text) is { } problem) return problem;
        var combo = KeyCombo.Parse(text);
        return Native.RegisterHotKey(window.Handle, Id, (uint)combo.Modifiers | Native.NoRepeat, combo.Code!.Value) ? null
            : $"Another app already uses {combo}. Choose another shortcut in Jarvis's settings.";
    }

    public void Dispose()
    {
        Native.UnregisterHotKey(window.Handle, Id);
        window.Dispose();
    }
}
