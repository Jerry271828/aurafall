namespace Jarvis.Core;

/// A window of another app. `App` is the name of its program, such as "notepad".
public sealed record AppWindow(nint Handle, uint Process, string App, string Title, ScreenRect Frame, bool IsMinimized = false)
{
    public string Kind { get; init; } = "";   // its window class
}

public sealed record Picture(byte[] Jpeg, ScreenMapping Mapping, bool HidPasswords);

/// The computer, as the tools need it. The app has the real one, tests a pretend one.
/// Nothing here may be done once `pass` is cancelled, also half-way through.
public interface IMachine
{
    // Looking
    Task<Picture> Capture(CancellationToken pass);
    /// Those on the screen from front to back, then the minimized ones. Never Jarvis's own.
    IReadOnlyList<AppWindow> Windows();
    AppWindow? Front();
    /// What is in a window. Settles for what it has after `limit`.
    Task<ElementList?> Read(AppWindow window, int most, TimeSpan limit, CancellationToken pass);
    Task<string> ReadText(AppWindow window, TimeSpan limit, CancellationToken pass);
    /// The name of the button or link at this place, as far as the app tells.
    Task<string?> NameAt(ScreenPoint at, CancellationToken pass);
    Task<FocusedBox> Focused(CancellationToken pass);

    // Acting
    /// Why the mouse and keyboard can't be used there, or null. `at` null: in the window in front.
    string? Obstacle(ScreenPoint? at);
    Task Move(ScreenPoint to, CancellationToken pass);
    Task Click(ScreenPoint at, bool isRight, int count, CancellationToken pass);
    Task Drag(ScreenPoint from, ScreenPoint to, CancellationToken pass);
    Task Scroll(ScreenPoint at, int right, int down, CancellationToken pass);
    Task Type(string text, bool softBreaks, CancellationToken pass);
    /// Puts it in all at once, without typing. False if that can't be done now.
    Task<bool> Paste(string text, CancellationToken pass);
    Task Press(KeyCombo keys, CancellationToken pass);
    /// False: it has to be clicked instead.
    Task<bool> Press(ListedElement element, CancellationToken pass);
    Task SetValue(ListedElement element, string text, CancellationToken pass);
    /// How the element is now; null if it is gone.
    Task<ElementInfo?> Now(ListedElement element, CancellationToken pass);

    // Apps
    /// What happened, in words for Claude, and the app that is in front now because of it.
    Task<(string Text, string App)> Open(string name, CancellationToken pass);
    Task OpenPage(Uri page, CancellationToken pass);
    Task Bring(AppWindow window, CancellationToken pass);
    Task Arrange(AppWindow window, string action, ScreenRect? frame, CancellationToken pass);
    Task Close(AppWindow window, CancellationToken pass);
    Task Kill(AppWindow window, CancellationToken pass);
}

/// Apps whose windows are never pictured, read or used.
public static class PasswordApps
{
    private static readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase)
    {
        "1Password", "1Password7", "Bitwarden", "KeePass", "KeePassXC", "Dashlane", "LastPass", "ProtonPass", "Proton Pass", "Enpass", "NordPass",
        "keeperpasswordmanager", "RoboForm", "StickyPassword", "CredentialUIBroker", "CredentialEnrollmentManager", "LogonUI", "consent",
    };
    public static bool Has(string app) => names.Contains(app);
    public const string Refusal = "Jarvis never looks inside password apps or uses them. Ask the user to do this part.";
}

public static class KnownApps
{
    private static readonly HashSet<string> browsers = new(StringComparer.OrdinalIgnoreCase) { "msedge", "chrome", "firefox", "brave", "vivaldi", "opera", "arc", "chromium", "zen", "librewolf" };
    private static readonly HashSet<string> terminals = new(StringComparer.OrdinalIgnoreCase) { "WindowsTerminal", "conhost", "OpenConsole", "cmd", "powershell", "pwsh", "alacritty", "wezterm-gui", "mintty", "Tabby", "Warp" };
    /// Their text is drawn, and what has the keyboard is an empty stand-in.
    private static readonly HashSet<string> editors = new(StringComparer.OrdinalIgnoreCase) { "Code", "Code - Insiders", "Cursor", "Windsurf", "Zed", "devenv", "idea64", "pycharm64", "WINWORD", "EXCEL", "POWERPNT" };
    /// Return sends there.
    private static readonly HashSet<string> chats = new(StringComparer.OrdinalIgnoreCase) { "slack", "Discord", "ms-teams", "Teams", "WhatsApp", "WhatsApp.Root", "Telegram", "Signal", "WeChat", "Weixin", "QQ", "Messenger", "LINE", "KakaoTalk", "Skype", "Zoom", "olk", "OUTLOOK", "HxOutlook", "thunderbird" };
    private static readonly HashSet<string> assistants = new(StringComparer.OrdinalIgnoreCase) { "claude", "ChatGPT", "Copilot" };
    private static readonly string[] chatPages = ["whatsapp", "messenger", "instagram", "slack", "discord", "telegram", "microsoft teams", "outlook", "gmail", "linkedin", "wechat", "facebook", "reddit", "/ x", "proton mail"];

    public static bool IsBrowser(string app) => browsers.Contains(app);
    public static bool IsTerminal(string app) => terminals.Contains(app);
    public static bool IsEditor(string app) => editors.Contains(app);
    public static bool IsAssistant(string app) => assistants.Contains(app);
    /// Return may send something to other people here.
    public static bool SendsToPeople(AppWindow w) => chats.Contains(w.App) || IsBrowser(w.App) && chatPages.Any(p => w.Title.Contains(p, StringComparison.OrdinalIgnoreCase));
}
