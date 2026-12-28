using System.Windows;
using Forms = System.Windows.Forms;

namespace Jarvis.App;

/// The icon by the clock.
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon icon;

    public Tray(Action open, Action settings, Action stop, Action quit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Ask Jarvis", null, (_, _) => open());
        menu.Items.Add("Stop everything", null, (_, _) => stop());
        menu.Items.Add("Settings…", null, (_, _) => settings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit Jarvis", null, (_, _) => quit());
        using var file = Application.GetResourceStream(new Uri("pack://application:,,,/Jarvis;component/Jarvis.ico")).Stream;
        icon = new() { Icon = new System.Drawing.Icon(file, Forms.SystemInformation.SmallIconSize), Text = "Jarvis", ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    public void Tell(string title, string text) => icon.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        icon.Visible = false;   // or it stays there until the mouse passes over it
        icon.Dispose();
    }
}
