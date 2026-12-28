using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// Steps that need the user's yes, whatever Claude thinks of them. Claude is told to ask by itself; this is for when it forgets,
/// or when something it read on a page talks it out of it. A yes given with confirm_action covers just the steps that came with it.
public static partial class Risk
{
    /// Buttons that send, buy, delete or throw work away. As whole words, so that "Sender" and "Display" don't count.
    [GeneratedRegex(@"\b(?:send|sends|post|publish|tweet|reply all|submit|buy|purchase|pay|pay now|place (?:your )?order|order now|checkout|check out|subscribe|donate|transfer|delete|erase|remove|uninstall|discard|don['’]?t save|do not save|empty (?:the )?(?:recycle )?bin|empty trash|unsubscribe|confirm (?:order|payment|purchase)|sign and send)\b|发送|发表|发布|提交|购买|支付|付款|下单|结算|转账|删除|清空|卸载|不保存|丢弃", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    /// Only short names: a mail that begins with "Please send me…" is a line in a list, not a button.
    public static bool IsRisky(string? name, string role = "button")
    {
        if (string.IsNullOrWhiteSpace(name) || role is "edit" or "document" or "text") return false;
        var plain = name.Trim();
        return plain.Length <= 40 && plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 5 && Words().IsMatch(plain);
    }

    /// Why these keys need a yes in this window, or null.
    public static string? OfKeys(KeyCombo keys, AppWindow? front)
    {
        if (front is null) return null;
        bool isEnter = keys.Name is "enter" or "return", isDelete = keys.Name is "delete" or "del";
        if (isEnter && (keys.Modifiers & ~Modifiers.Ctrl) == 0 && KnownApps.SendsToPeople(front)) return "Return may send a message here";
        if (isEnter && keys.Modifiers == Modifiers.Ctrl && KnownApps.IsBrowser(front.App)) return "Ctrl+Enter may send something here";
        if (keys is { Name: "s", Modifiers: Modifiers.Alt } && front.App.Equals("OUTLOOK", StringComparison.OrdinalIgnoreCase)) return "this sends the mail";
        if (front.App.Equals("explorer", StringComparison.OrdinalIgnoreCase) && (isDelete || keys is { Name: "d", Modifiers: Modifiers.Ctrl })) return "this deletes files";
        if (RunsCommands(front) && IsPaste(keys)) return "pasting here runs whatever is on the clipboard";
        return null;
    }

    private static bool IsPaste(KeyCombo keys) =>
        keys is { Name: "v", Modifiers: Modifiers.Ctrl or (Modifiers.Ctrl | Modifiers.Shift) } or { Name: "insert" or "ins", Modifiers: Modifiers.Shift };

    /// A letter alone, or with Alt, can press the button whose letter it is, such as N for "Don't save".
    public static bool MayPressAButton(KeyCombo keys) =>
        keys.Name.Length == 1 && char.IsLetterOrDigit(keys.Name[0]) && keys.Modifiers is Modifiers.None or Modifiers.Alt or Modifiers.Shift or (Modifiers.Alt | Modifiers.Shift);

    /// Dropping something here deletes it.
    [GeneratedRegex(@"^(?:recycle bin|trash|bin|回收站)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bins();
    public static bool IsDropToDelete(string? name) => name is not null && (Bins().IsMatch(name.Trim()) || IsRisky(name));

    /// Commands that delete or overwrite, or run something straight from the internet.
    [GeneratedRegex(@"(?:^|[\s;&|(""'])(?:rm|rmdir|rd|del|erase|ri|remove-item|unlink|shred|format(?=\s+[a-z]:)|diskpart|clear-disk|format-volume|clear-recyclebin|clear-content|cipher\s+/w|reg\s+delete|remove-itemproperty|vssadmin|bcdedit|shutdown|restart-computer|stop-computer|git\s+(?:reset\s+--hard|clean\b|checkout\s+--|push\s.*(?:--force|-f\b|--delete))|drop\s+(?:table|database)|iex|invoke-expression|mkfs\S*|dd(?=\s+if=))(?=$|[\s;&|)""'(])|\|\s*(?:sh|bash|cmd|powershell|pwsh)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Commands();

    /// Why this can't be typed without a yes, or null. Only where text is run as a command: a terminal, or Windows' own Run and search boxes.
    public static string? OfCommand(string text, AppWindow? front) =>
        RunsCommands(front) && Commands().IsMatch(text) ? "this command deletes something, restarts the PC or runs something from the internet" : null;

    /// What is typed here is run as a command once Return is pressed.
    public static bool RunsCommands(AppWindow? front) =>
        front is not null && (KnownApps.IsTerminal(front.App) || front.App is "SearchHost" or "StartMenuExperienceHost" || front is { App: "explorer", Kind: "#32770" });

    private static readonly HashSet<string> programs = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".msi", ".msix", ".appx", ".appinstaller", ".bat", ".cmd", ".com", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".scr", ".pif", ".reg", ".lnk", ".url", ".cpl", ".msc", ".jar", ".py", ".pyw" };
    /// Opening one of these files runs it. A name with %…% in it can turn into any path once Windows fills it in, such as %COMSPEC%.
    public static bool IsProgramFile(string path) => path.Contains('%') || (path.Contains('\\') || path.Contains('/') || path.Contains(':')) && programs.Contains(Path.GetExtension(path.Trim().Trim('"')));

    public static string Refusal(string why) =>
        $"Not done: {why}, and the user hasn't agreed to that. Call confirm_action, with this as one of its steps. If you only want to look around, find another way.";
}
