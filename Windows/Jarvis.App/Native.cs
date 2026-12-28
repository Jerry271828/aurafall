using System.Runtime.InteropServices;
using Jarvis.Core;

namespace Jarvis.App;

/// The parts of Windows .NET has no words for.
internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly ScreenRect ToScreen() => new(Left, Top, Right - Left, Bottom - Top);
    }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool UnregisterHotKey(nint window, int id);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindow(nint window);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowDisplayAffinity(nint window, uint affinity);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetCursorPos(out Point point);
    [LibraryImport("user32.dll")] public static partial nint MonitorFromPoint(Point point, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")] public static partial uint GetDpiForWindow(nint window);

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo { public int Size; public Rect Whole, Work; public uint Flags; }

    public const uint NoRepeat = 0x4000, ExcludeFromCapture = 0x11, NearestMonitor = 2;
    public const uint NoSize = 1, NoZOrder = 4, NoActivate = 0x10;
    public const int HotkeyMessage = 0x0312;

    public static uint ProcessOf(nint window) { _ = GetWindowThreadProcessId(window, out var process); return process; }

    public static ScreenPoint Pointer { get { _ = GetCursorPos(out var p); return new(p.X, p.Y); } }

    /// The whole screen at this point, and the part without the taskbar.
    public static (ScreenRect Whole, ScreenRect Work) ScreenAt(ScreenPoint p)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromPoint(new Point { X = p.X, Y = p.Y }, NearestMonitor), ref info) ? (info.Whole.ToScreen(), info.Work.ToScreen())
            : throw new ToolException("Windows doesn't say how large the screen is.");
    }
}
