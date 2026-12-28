namespace TestApp;

/// A small window for tests to use. What happens in it goes into the file it is given.
internal static class Program
{
    [STAThread] private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        void Note(string what)
        {
            // The test reads the file at the same time.
            using var file = new FileStream(args[0], FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            file.Write(new System.Text.UTF8Encoding(false).GetBytes(what + "\n"));
        }
        var form = new Form { Text = args.Length > 1 ? args[1] : "Test window", StartPosition = FormStartPosition.Manual, Location = new(60, 160), ClientSize = new(640, 420), BackColor = Color.WhiteSmoke };
        T Add<T>(T control, int x, int y, int width, int height, string name) where T : Control
        {
            (control.Bounds, control.AccessibleName, control.Name) = (new(x, y, width, height), name, name);
            form.Controls.Add(control);
            return control;
        }
        var line = Add(new TextBox(), 20, 20, 280, 28, "Line");
        var page = Add(new TextBox { Multiline = true, AcceptsReturn = true, AcceptsTab = true, ScrollBars = ScrollBars.Vertical }, 20, 60, 280, 160, "Page");
        Add(new TextBox { UseSystemPasswordChar = true }, 20, 235, 280, 28, "Secret").TextChanged += (_, _) => Note("secret changed");
        foreach (var (name, y) in new[] { ("Next", 20), ("Send", 60), ("Delete file", 100) }) Add(new Button { Text = name }, 330, y, 130, 32, name).Click += (_, _) => Note("pressed " + name);
        var check = Add(new CheckBox { Text = "Loud" }, 330, 145, 130, 28, "Loud");
        check.CheckedChanged += (_, _) => Note("loud " + check.Checked);
        Add(new Button { Text = "Asleep", Enabled = false }, 330, 180, 130, 32, "Asleep");
        var list = Add(new ListBox { IntegralHeight = false }, 480, 20, 140, 200, "Rows");
        for (int i = 1; i <= 200; i++) list.Items.Add("Row " + i);
        var pad = Add(new Panel { BackColor = Color.LightSteelBlue }, 20, 280, 600, 120, "Pad");
        pad.MouseDown += (_, e) => Note($"down {e.Button} {e.X},{e.Y} x{e.Clicks}");
        pad.MouseUp += (_, e) => Note($"up {e.X},{e.Y}");
        line.TextChanged += (_, _) => Note("line " + line.Text);
        form.KeyPreview = true;
        form.KeyDown += (_, e) => { if (e.Control || e.Alt) Note("keys " + e.KeyData); };
        form.FormClosing += (_, _) => Note("closing");
        form.Shown += (_, _) => Note("shown");
        Application.Run(form);
        GC.KeepAlive(page);
    }
}
