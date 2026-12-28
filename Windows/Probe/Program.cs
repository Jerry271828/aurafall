using System.Drawing;
using Application = System.Windows.Forms.Application; using TextBox = System.Windows.Forms.TextBox; using Button = System.Windows.Forms.Button; using Cursor = System.Windows.Forms.Cursor; using Condition = System.Windows.Automation.Condition;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Automation;

static class Program {
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(nint h, uint a);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint v);
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public U u; }
    [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public nint extra; }
    static void Pump(int ms) { var end = Environment.TickCount64 + ms; while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); } }
    static void Shot(string name) {
        using var b = new Bitmap(GetSystemMetrics(0), GetSystemMetrics(1));
        using (var g = Graphics.FromImage(b)) g.CopyFromScreen(0, 0, 0, 0, b.Size);
        b.Save(name, ImageFormat.Png); Console.WriteLine($"{name} {b.Width}x{b.Height}");
    }
    [STAThread] static void Main() {
        SetProcessDpiAwarenessContext(-4);
        Console.WriteLine($"interactive {Environment.UserInteractive} session {System.Diagnostics.Process.GetCurrentProcess().SessionId} os {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture} admin {new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)}");
        var f = new Form { Text = "Probe", Left = 100, Top = 100, Width = 500, Height = 300, StartPosition = FormStartPosition.Manual };
        var t = new TextBox { Left = 20, Top = 20, Width = 300 }; int clicks = 0;
        var btn = new Button { Left = 20, Top = 80, Width = 120, Text = "Press" }; btn.Click += (_, _) => clicks++;
        f.Controls.AddRange([t, btn]); f.Show(); Pump(800);
        Console.WriteLine($"foreground set {SetForegroundWindow(f.Handle)} is {GetForegroundWindow() == f.Handle}");
        t.Focus(); Pump(200);
        foreach (var c in "hello é 你好") { SendInput(1, [new INPUT { type = 1, u = new U { ki = new KEYBDINPUT { scan = c, flags = 4 } } }], Marshal.SizeOf<INPUT>()); SendInput(1, [new INPUT { type = 1, u = new U { ki = new KEYBDINPUT { scan = c, flags = 6 } } }], Marshal.SizeOf<INPUT>()); }
        Pump(500); Console.WriteLine($"typed '{t.Text}'");
        var p = btn.PointToScreen(new Point(60, 10)); Cursor.Position = p; Pump(100);
        SendInput(2, [new INPUT { u = new U { mi = new MOUSEINPUT { flags = 2 } } }, new INPUT { u = new U { mi = new MOUSEINPUT { flags = 4 } } }], Marshal.SizeOf<INPUT>());
        Pump(300); Console.WriteLine($"clicks {clicks} cursor {Cursor.Position} wanted {p}");
        Shot("probe-1.png");
        var over = new Form { Text = "Hidden", Left = 300, Top = 150, Width = 300, Height = 200, StartPosition = FormStartPosition.Manual, BackColor = Color.Red, TopMost = true };
        over.Show(); Pump(500); Shot("probe-2.png");
        Console.WriteLine($"affinity {SetWindowDisplayAffinity(over.Handle, 0x11)}"); Pump(500); Shot("probe-3.png");
        try { var task = Task.Run(() => { var e = AutomationElement.FromHandle(f.Handle); return string.Join(", ", e.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Select(x => x.Current.ControlType.ProgrammaticName + ":" + x.Current.Name)); }); while (!task.IsCompleted) Pump(20); Console.WriteLine("uia " + task.Result); } catch (Exception e) { Console.WriteLine("uia failed " + e.Message); }
    }
}
