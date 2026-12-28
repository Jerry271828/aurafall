using System.Runtime.InteropServices;
using System.Text;
using Jarvis.Core;

namespace Jarvis.App;

internal static partial class Native
{
    // MARK: Mouse and keyboard

    [StructLayout(LayoutKind.Sequential)] public struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyInput { public ushort Code, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Explicit)] public struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] public struct Input { public uint Type; public InputData Data; }

    [LibraryImport("user32.dll", SetLastError = true)] public static partial uint SendInput(uint count, [In] Input[] inputs, int size);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int code);
    public static bool IsDown(int code) => GetAsyncKeyState(code) < 0;
    [LibraryImport("user32.dll", EntryPoint = "VkKeyScanExW")] public static partial short VkKeyScanEx(ushort character, nint layout);
    [LibraryImport("user32.dll")] public static partial nint GetKeyboardLayout(uint thread);
    [LibraryImport("user32.dll")] public static partial short GetKeyState(int code);
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")] public static partial uint MapVirtualKeyEx(uint code, uint type, nint layout);
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")] public static partial uint MapVirtualKey(uint code, uint type);

    public const uint MouseMove = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, Wheel = 0x0800, SidewaysWheel = 0x1000, WholeDesk = 0x4000, Absolute = 0x8000;
    public const uint KeyExtended = 1, KeyUp = 2, KeyUnicode = 4;

    // MARK: Watching both

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate nint HookProcedure(int code, nint message, nint data);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)] public static partial nint SetWindowsHookEx(int type, HookProcedure procedure, nint module, uint thread);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] public static partial nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint GetModuleHandle(string? name);
    [StructLayout(LayoutKind.Sequential)] public struct KeyHook { public uint Code, Scan, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MouseHook { public Point At; public uint Data, Flags, Time; public nuint Extra; }

    // MARK: Windows

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] [return: MarshalAs(UnmanagedType.Bool)] public delegate bool WindowProcedure(nint window, nint extra);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool EnumWindows(WindowProcedure procedure, nint extra);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsZoomed(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)] private static partial int GetWindowText(nint window, [Out] char[] text, int size);
    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)] private static partial int GetClassName(nint window, [Out] char[] text, int size);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static partial nint GetWindowLong(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static partial nint SetWindowLong(nint window, int index, nint value);
    [LibraryImport("user32.dll")] public static partial nint GetAncestor(nint window, uint which);
    [LibraryImport("user32.dll")] public static partial nint WindowFromPoint(Point point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindow(nint window, int how);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool PostMessage(nint window, uint message, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool AttachThreadInput(uint from, uint to, [MarshalAs(UnmanagedType.Bool)] bool attach);
    [LibraryImport("kernel32.dll")] public static partial uint GetCurrentThreadId();
    [LibraryImport("dwmapi.dll")] public static partial int DwmGetWindowAttribute(nint window, uint attribute, out Rect value, int size);
    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] public static partial int DwmGetWindowNumber(nint window, uint attribute, out int value, int size);

    public static string TextOf(nint window) { var text = new char[512]; return new(text, 0, GetWindowText(window, text, text.Length)); }
    public static string ClassOf(nint window) { var text = new char[256]; return new(text, 0, GetClassName(window, text, text.Length)); }
    /// On another virtual desktop, or an app that Windows keeps in the background.
    public static bool IsCloaked(nint window) => DwmGetWindowNumber(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
    /// As it is seen, without the invisible edge for resizing it.
    public static ScreenRect FrameOf(nint window) =>
        DwmGetWindowAttribute(window, 9, out var frame, Marshal.SizeOf<Rect>()) == 0 || GetWindowRect(window, out frame) ? frame.ToScreen() : default;

    // MARK: Programs and rights

    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseHandle(nint handle);
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] name, ref uint size);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetTokenInformation(nint token, int what, nint value, int size, out int needed);
    [LibraryImport("advapi32.dll")] private static partial nint GetSidSubAuthorityCount(nint sid);
    [LibraryImport("advapi32.dll")] private static partial nint GetSidSubAuthority(nint sid, uint index);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseDesktop(nint desktop);

    private const uint LimitedQuery = 0x1000;

    /// "notepad" for C:\Windows\notepad.exe; also of programs that run as administrator.
    public static string ProgramOf(uint process)
    {
        nint handle = OpenProcess(LimitedQuery, false, process);
        if (handle == 0) return "";
        try
        {
            var name = new char[1024];
            uint size = (uint)name.Length;
            return QueryFullProcessImageName(handle, 0, name, ref size) ? Path.GetFileNameWithoutExtension(new string(name, 0, (int)size)) : "";
        }
        finally { CloseHandle(handle); }
    }

    /// How much Windows trusts a program: 0x2000 for normal ones, 0x3000 for those that run as administrator. Null if it doesn't tell.
    public static int? TrustOf(uint process)
    {
        nint handle = OpenProcess(LimitedQuery, false, process);
        if (handle == 0) return null;
        try
        {
            if (!OpenProcessToken(handle, 8, out nint token)) return null;
            try
            {
                GetTokenInformation(token, 25, 0, 0, out int size);
                if (size <= 0) return null;
                nint memory = Marshal.AllocHGlobal(size);
                try
                {
                    if (!GetTokenInformation(token, 25, memory, size, out _)) return null;
                    nint sid = Marshal.ReadIntPtr(memory);
                    return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)Marshal.ReadByte(GetSidSubAuthorityCount(sid)) - 1));
                }
                finally { Marshal.FreeHGlobal(memory); }
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(handle); }
    }
}
