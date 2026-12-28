using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Jarvis.Core;
using Microsoft.Win32;
using TextBox = System.Windows.Controls.TextBox;

namespace Jarvis.App;

/// The parts about which AI answers, and about keeping the settings in a file.
internal sealed partial class SettingsWindow
{
    private StackPanel Ai(IKeyStore keys, Action keyChanged)
    {
        var part = new StackPanel();
        part.Children.Add(Head("AI"));
        part.Children.Add(Note("Jarvis always runs on Claude Code, but Claude Code can send its requests to another company or to a model on this PC. It has to see pictures. Jarvis is made for Claude, so expect rougher results with others."));
        StackPanel details = new(), own = new();
        var status = Note("");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var key = new PasswordBox { Width = 340, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 2000 };
        AutomationProperties.SetName(key, "Key of the AI service");
        var save = new Button { Content = "Save the key", Margin = new(0, 8, 8, 0) };
        var remove = new Button { Content = "Remove it", Margin = new(0, 8, 8, 0) };
        var page = new Button { Content = "Where to get a key", Margin = new(0, 8, 8, 0) };
        TextBox Field(string name, string now, Func<Settings, string, Settings> set)
        {
            var field = new TextBox { Text = now, Width = 340, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 500 };
            AutomationProperties.SetName(field, name);
            field.LostKeyboardFocus += (_, _) => { Change(s => set(s, field.Text.Trim())); Show(); };
            return field;
        }
        var address = Field("Address of the AI service", store.Now.ServiceAddress, (s, v) => s with { ServiceAddress = v });
        var model = Field("Model of the AI service", store.Now.ServiceModel, (s, v) => s with { ServiceModel = v });
        foreach (var piece in new UIElement[] { Note("Address, https or on this PC, such as http://localhost:11434", 8), address, Note("Model, one that can see pictures", 8), model }) own.Children.Add(piece);
        void Show()
        {
            var now = store.Now;
            details.Visibility = now.Provider == Provider.Claude ? Visibility.Collapsed : Visibility.Visible;
            own.Visibility = now.Provider == Provider.Other ? Visibility.Visible : Visibility.Collapsed;
            page.Visibility = Service.Preset(now.Provider) is null ? Visibility.Collapsed : Visibility.Visible;
            var service = Service.Of(now);
            save.IsEnabled = service is not null;
            bool has = service is not null && !string.IsNullOrEmpty(keys.Read(service.Account));
            remove.IsEnabled = has;
            status.Text = now.Provider == Provider.Claude ? "" : service is null ? "Fill in an address and a model. Addresses have to be https, or http on this PC."
                : (service.IsLocal ? "This runs on this PC, so nothing leaves it." : $"Your requests and pictures of your screen go to {service.Address.Host}, under its privacy policy and the laws of its country.")
                + (has ? " Its key is saved." : service.IsLocal ? " It usually needs no key." : " It still needs its key.");
        }
        part.Children.Add(Choice("Who answers", [("Claude, with your own sign-in", Provider.Claude), ("DeepSeek", Provider.DeepSeek), ("Kimi", Provider.Kimi), ("Another address", Provider.Other)], store.Now.Provider, v => { Change(s => s with { Provider = v }); key.Clear(); Show(); }));
        var buttons = new WrapPanel();
        foreach (var b in new[] { save, remove, page }) buttons.Children.Add(b);
        foreach (var piece in new UIElement[] { own, Note("Key, kept in Windows' Credential Manager", 8), key, buttons, status }) details.Children.Add(piece);
        part.Children.Add(details);
        save.Click += (_, _) =>
        {
            if (Service.Of(store.Now) is not { } service || key.Password.Trim().Length == 0) return;
            try { keys.Save(service.Account, key.Password.Trim()); } catch (ToolException e) { status.Text = e.Message; return; }
            key.Clear();
            keyChanged();
            Show();
        };
        remove.Click += (_, _) => { if (Service.Of(store.Now) is { } service) keys.Save(service.Account, null); keyChanged(); Show(); };
        page.Click += (_, _) => { if (Service.Preset(store.Now.Provider) is { } preset) using (Process.Start(new ProcessStartInfo(preset.KeyPage) { UseShellExecute = true })) { } };
        Show();
        return part;
    }

    /// What the last import can be taken back to.
    private (SettingsFile.Import Import, Settings Before)? undo;

    private StackPanel Backup()
    {
        var part = new StackPanel();
        part.Children.Add(Head("Backup"));
        part.Children.Add(Note("Take your settings to another computer, or keep them as a backup. Never in the file: passwords, keys, paired phones, waiting tasks and starting with Windows. A file from Jarvis on a Mac works too, as far as the settings are the same."));
        var chosen = SettingsFile.Usual.ToHashSet();
        var warning = Note("The file isn't encrypted, so anyone who gets it can read your notes.");
        warning.Visibility = Visibility.Collapsed;
        foreach (var (which, name, detail) in SettingsFile.Parts)
        {
            var box = new CheckBox { Content = $"{name}: {detail}", IsChecked = chosen.Contains(which), Margin = new(0, 2, 0, 0) };
            box.Click += (_, _) => { if (box.IsChecked == true) chosen.Add(which); else chosen.Remove(which); warning.Visibility = chosen.Contains(SettingsFile.Part.Notes) ? Visibility.Visible : Visibility.Collapsed; };
            part.Children.Add(box);
        }
        var export = new Button { Content = "Export…", Margin = new(0, 8, 8, 0) };
        var import = new Button { Content = "Import…", Margin = new(0, 8, 8, 0) };
        var back = new Button { Content = "Undo the import", Margin = new(0, 8, 8, 0), Visibility = Visibility.Collapsed };
        var news = Note("");
        AutomationProperties.SetLiveSetting(news, AutomationLiveSetting.Polite);
        export.Click += (_, _) =>
        {
            var dialog = new SaveFileDialog { FileName = SettingsFile.Name(DateTime.Now), Filter = "Settings|*.json", AddExtension = true };
            if (dialog.ShowDialog(this) != true) return;
            try { File.WriteAllText(dialog.FileName, SettingsFile.Export(store.Now, chosen, DateTimeOffset.Now)); news.Text = "Saved as " + Path.GetFileName(dialog.FileName) + "."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { news.Text = "It couldn't be saved: " + e.Message; }
        };
        import.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = "Settings|*.json" };
            if (dialog.ShowDialog(this) != true) return;
            SettingsFile.Import found;
            try { found = SettingsFile.Read(dialog.FileName, store.Now); }
            catch (Exception e) when (e is ToolException or IOException or UnauthorizedAccessException) { news.Text = e.Message; return; }
            if (new ImportWindow(Path.GetFileName(dialog.FileName), found) { Owner = this }.ShowDialog() != true) return;
            undo = (found, store.Now);
            Change(found.Make);
            news.Text = "Imported. You can undo it until you close these settings. Open them again to see everything that is new.";
            back.Visibility = Visibility.Visible;
        };
        back.Click += (_, _) =>
        {
            if (undo is not { } last) return;
            Change(s => last.Import.Undo(s, last.Before));
            undo = null;
            back.Visibility = Visibility.Collapsed;
            news.Text = "Your earlier settings are back.";
        };
        var buttons = new WrapPanel();
        foreach (var b in new[] { export, import, back }) buttons.Children.Add(b);
        foreach (var piece in new UIElement[] { warning, buttons, news }) part.Children.Add(piece);
        return part;
    }
}

/// Everything an import would change, before it does.
internal sealed class ImportWindow : Window
{
    public ImportWindow(string name, SettingsFile.Import found)
    {
        (Title, Width, Height, WindowStartupLocation, ThemeMode, Icon, ShowInTaskbar) = ("Import settings", 520, 560, WindowStartupLocation.CenterOwner, ThemeMode.System, Look.Icon, false);
        var all = new StackPanel { Margin = new(24, 16, 24, 16) };
        void Say(string text, double size = 13, double above = 0, bool isStrong = false) => all.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, FontWeight = isStrong ? FontWeights.SemiBold : FontWeights.Normal, Margin = new(0, above, 0, 4) });
        if (found.Changes.Count == 0) Say($"Nothing to change: everything usable in {name} is already set on this PC.", 15);
        var values = found.Changes.Where(c => !c.IsInstruction).ToList();
        var texts = found.Changes.Where(c => c.IsInstruction).ToList();
        if (values.Count > 0) Say("This will change", 16, 0, true);
        foreach (var change in values)
        {
            Say($"{change.Title}: {change.Old} → {change.New}");
            if (change.Note is { } note) Say(note, 12);
        }
        if (texts.Count > 0)
        {
            Say("Text Claude will follow", 16, 14, true);
            Say("This replaces what is there now and becomes part of Claude's instructions. Only import it if you know who wrote it.", 12);
        }
        foreach (var change in texts)
        {
            Say(change.Title + (change.Old.Length > 0 ? " (replaces yours)" : ""), 13, 10, true);
            var text = new TextBox { Text = change.New, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 12 };
            AutomationProperties.SetName(text, change.Title);
            all.Children.Add(text);
        }
        if (found.Skipped.Count > 0) Say("Left out", 16, 14, true);
        foreach (var skipped in found.Skipped) Say(skipped, 12);

        var cancel = new Button { Content = found.Changes.Count == 0 ? "Close" : "Cancel", IsCancel = true, IsDefault = true, Margin = new(8, 0, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(24, 12, 24, 16) };
        if (found.Changes.Count > 0)
        {
            var import = new Button { Content = "Import" };
            import.Click += (_, _) => DialogResult = true;
            row.Children.Add(import);
        }
        row.Children.Add(cancel);
        var whole = new DockPanel();
        DockPanel.SetDock(row, Dock.Bottom);
        whole.Children.Add(row);
        whole.Children.Add(new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = whole;
        SourceInitialized += (_, _) => Look.HideFromCapture(this);
    }
}
