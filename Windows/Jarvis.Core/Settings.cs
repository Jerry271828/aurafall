using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jarvis.Core;

public enum Thinking { Quick, Smartest }
public enum BarPlace { Left, Center, Right }

/// Everything the user can choose. Kept as a small file in their own folder; what is said and shown is never in it.
public sealed record Settings
{
    public string Shortcut { get; init; } = DefaultShortcut;
    public Thinking Thinking { get; init; } = Thinking.Quick;
    public BarPlace BarPlace { get; init; } = BarPlace.Center;
    public string Instructions { get; init; } = "";
    public string Memory { get; init; } = "";
    /// Empty: looked for in the usual places.
    public string ClaudePath { get; init; } = "";
    public bool StartsWithWindows { get; init; }
    public bool HasSeenWelcome { get; init; }
    /// Off until the user switches it on, which also fetches the speech model after their yes.
    public bool HoldToTalk { get; init; }
    /// The key to hold: "rctrl" or a function key.
    public string TalkKey { get; init; } = DefaultTalkKey;
    public const string DefaultTalkKey = "rctrl";
    /// A soft sound when it starts and stops listening.
    public bool ListeningSounds { get; init; } = true;
    /// Answers read aloud by a voice of Windows. Off until the user switches it on.
    public bool SpeaksReplies { get; init; }
    /// Its name; empty: Windows' default voice.
    public string Voice { get; init; } = "";
    /// Phones may connect, on 127.0.0.1 only. Off until the user switches it on.
    public bool PhoneLink { get; init; }
    public PhoneList Phones { get; init; } = PhoneList.None;

    // Who answers. The key is never in here: see IKeyStore.
    public Provider Provider { get; init; } = Provider.Claude;
    public string ServiceAddress { get; init; } = "";
    public string ServiceModel { get; init; } = "";

    /// How fast answers are read, 0.5 to 2; 1 is normal.
    public double SpeechSpeed { get; init; } = 1;

    /// What Teach has learned about how the user wants to be told things.
    public Taught Taught { get; init; } = Taught.Nothing;
    /// Keeps what the user says about results, on this PC and encrypted. Off until they switch it on.
    public bool LearnsFromReactions { get; init; }
    /// Now and then a shorter or longer reply, to find out what they like. Only together with the one above.
    public bool TriesLengths { get; init; }

    public int AwakeMinutes { get; init; } = 120;
    /// On battery, staying awake ends at this many percent.
    public int AwakeBattery { get; init; } = 20;
    /// Tasks saved under a number from 10 to 99.
    public Items<TaskShortcut> TaskShortcuts { get; init; } = Items<TaskShortcut>.None;

    public const string DefaultShortcut = "ctrl+space";
    public const int MemoryLimit = 4000, InstructionsLimit = 4000;

    [JsonIgnore] public string Model => Thinking == Thinking.Smartest ? "opus" : "sonnet";
    [JsonIgnore] public string Effort => Thinking == Thinking.Smartest ? "medium" : "low";

    /// Adds a note, and lets the oldest go when there is no room left.
    public Settings Remembering(string note)
    {
        var line = "- " + string.Join(' ', note.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var lines = (Memory.Length == 0 ? [] : Memory.Split('\n').Where(l => l.Length > 0 && l != line)).Append(line[..Math.Min(line.Length, 500)]).ToList();
        while (lines.Count > 1 && lines.Sum(l => l.Length + 1) > MemoryLimit) lines.RemoveAt(0);
        return this with { Memory = string.Join('\n', lines) };
    }
}

/// A list that is compared by what is in it, so that settings read back from the file equal those written.
public sealed record Items<T>(IReadOnlyList<T> All)
{
    public static readonly Items<T> None = new([]);
    public bool Equals(Items<T>? other) => other is not null && All.SequenceEqual(other.All);
    public override int GetHashCode() => All.Count;
}

/// The paired phones, compared by what is in the list, so that settings read back from the file equal those written.
public sealed record PhoneList(IReadOnlyList<PairedPhone> All)
{
    public static readonly PhoneList None = new([]);
    public bool Equals(PhoneList? other) => other is not null && All.SequenceEqual(other.All);
    public override int GetHashCode() => All.Count;
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions format = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly string file;

    public Settings Now { get; private set; }
    public event Action<Settings, Settings>? Changed;

    public string Folder { get; }
    /// Where they are kept, if not in `folder`: %APPDATA%\Jarvis.
    public SettingsStore(string? folder = null)
    {
        Folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jarvis");
        file = Path.Combine(Folder, "settings.json");
        Now = Load();
    }

    private Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), format) ?? new(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Kept, so that nothing the user wrote is lost when the next change is saved.
            try { File.Copy(file, file + ".damaged", overwrite: true); } catch (Exception) { }
            return new();
        }
    }

    /// Returns what went wrong when saving, or null. The change counts either way until Jarvis is closed.
    public string? Change(Func<Settings, Settings> how)
    {
        var (before, after) = (Now, how(Now));
        if (after == before) return null;
        Now = after;
        string? problem = null;
        try
        {
            Directory.CreateDirectory(Folder);
            // Written beside it first, so a crash never leaves half a file.
            File.WriteAllText(file + ".new", JsonSerializer.Serialize(after, format));
            File.Move(file + ".new", file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = "Your settings couldn't be saved: " + e.Message; }
        Changed?.Invoke(before, after);
        return problem;
    }
}
