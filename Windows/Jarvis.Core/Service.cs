namespace Jarvis.Core;

/// Who answers. It is always Claude Code that runs; the others take the same requests as Anthropic, at their own address.
public enum Provider { Claude, DeepSeek, Kimi, Other }

/// Where secrets are kept: Windows' own Credential Manager in the app. Never in the settings, a log or a message.
public interface IKeyStore
{
    string? Read(string account);
    /// Null or empty removes it.
    void Save(string account, string? key);
}

/// An AI service used instead of Claude.
public sealed record Service(Uri Address, string Model)
{
    /// Only models that take pictures inside tool results, which is how they get to see the screen.
    public static (string Address, string Model, string KeyPage)? Preset(Provider p) => p switch
    {
        Provider.DeepSeek => ("https://api.deepseek.com/anthropic", "deepseek-flash", "https://platform.deepseek.com/api_keys"),
        Provider.Kimi => ("https://api.moonshot.ai/anthropic", "kimi-k3.1-pro", "https://platform.kimi.ai"),
        _ => null,
    };

    public const string Incomplete = "The AI service you chose isn't set up yet. Add its key in Jarvis's settings, under AI.";
    public const string Unreachable = "I can't reach the AI service you chose. Check your internet connection, or whether it runs, then ask again.";

    /// The key and pictures of the screen go there, so it has to be encrypted or on this PC. Null if it isn't allowed.
    public static Service? From(string address, string model)
    {
        model = model.Trim();
        if (model.Length == 0 || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var url) || url.Host.Length == 0) return null;
        if (url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0) return null;
        return url.Scheme == "https" || url.Scheme == "http" && IsThisPc(url) ? new(url, model) : null;
    }
    private static bool IsThisPc(Uri url) => url.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1";
    public bool IsLocal => IsThisPc(Address);

    /// Null for Claude, and while the address or model of another service is missing or not allowed.
    public static Service? Of(Settings s) => s.Provider == Provider.Claude ? null : Preset(s.Provider) is { } p ? From(p.Address, p.Model) : From(s.ServiceAddress, s.ServiceModel);

    /// One for each address, so that a key never goes to a service it isn't for.
    public string Account => "ai-service " + Address.AbsoluteUri;

    /// Sets what every Claude Code that Jarvis starts has to know. Nothing of the user's Claude sign-in goes to another service, and another service never quietly becomes Claude.
    public static void Prepare(IDictionary<string, string?> environment, Settings settings, IKeyStore keys)
    {
        if (settings.Provider == Provider.Claude) return;
        if (Of(settings) is not { } service) throw new ToolException(Incomplete);
        var key = keys.Read(service.Account);
        if (string.IsNullOrEmpty(key) && !service.IsLocal) throw new ToolException(Incomplete);
        foreach (var name in environment.Keys.Where(k => k.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("CLAUDE_CODE_USE_", StringComparison.OrdinalIgnoreCase) || k.Equals("CLAUDE_CODE_OAUTH_TOKEN", StringComparison.OrdinalIgnoreCase)).ToList())
            environment.Remove(name);
        environment["ANTHROPIC_BASE_URL"] = service.Address.AbsoluteUri.TrimEnd('/');
        // Always set, also for a service that needs none: Claude Code would otherwise send its own.
        environment["ANTHROPIC_AUTH_TOKEN"] = string.IsNullOrEmpty(key) ? "none" : key;
        foreach (var kind in new[] { "SONNET", "OPUS", "HAIKU" }) environment[$"ANTHROPIC_DEFAULT_{kind}_MODEL"] = service.Model;
    }
}

/// For tests, and where nothing is kept.
public sealed class KeysInMemory : IKeyStore
{
    private readonly Dictionary<string, string> all = [];
    public string? Read(string account) => all.GetValueOrDefault(account);
    public void Save(string account, string? key) { if (string.IsNullOrEmpty(key)) all.Remove(account); else all[account] = key; }
}
