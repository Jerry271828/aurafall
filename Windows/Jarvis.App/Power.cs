using System.Runtime.InteropServices;

namespace Jarvis.App;

/// Whether the PC may sleep, how full its battery is, and whether it is locked.
internal static partial class Power
{
    [LibraryImport("kernel32.dll", SetLastError = true)] private static partial uint SetThreadExecutionState(uint state);
    [StructLayout(LayoutKind.Sequential)] private struct Status { public byte Line, Flag, Percent, Saver; public uint Left, Full; }
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetSystemPowerStatus(out Status status);
    private const uint Lasting = 0x80000000, System = 1, Display = 2;

    private static readonly HashSet<string> holders = [];

    /// Several may ask for it, each under a name of its own. Windows counts it for the calling thread, so always from the bar's; it ends with Jarvis, whatever happens.
    public static void Hold(string who, bool isOn)
    {
        bool was = holders.Count > 0;
        if (isOn) holders.Add(who); else holders.Remove(who);
        if (was != holders.Count > 0) SetThreadExecutionState(holders.Count > 0 ? Lasting | System | Display : Lasting);
    }
    public static bool IsHeld => holders.Count > 0;

    /// Percent of the battery, null without one, and whether it is plugged in.
    public static (int? Percent, bool IsPluggedIn) Now() => !GetSystemPowerStatus(out var s) || (s.Flag & 128) != 0 || s.Percent > 100 ? (null, true) : (s.Percent, s.Line != 0);

    /// Also while Windows asks for permission: then nobody but the user can use the screen.
    public static bool IsLocked
    {
        get
        {
            nint desktop = Native.OpenInputDesktop(0, false, 0x0100);
            if (desktop == 0) return true;
            Native.CloseDesktop(desktop);
            return false;
        }
    }
}
