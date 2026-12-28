using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// The user's settings and what Teach learned, as a file to keep or take to another computer. Only what is listed here ever goes into it or comes out of it:
/// no passwords, keys, phones or voice, and nothing that lets other people or phones in. The Mac's files can be read too, as far as the settings are the same.
public static class SettingsFile
{
    public const string Kind = "aurafall-settings";
    public const int Version = 1, MaxBytes = 1_000_000, TextLimit = 10_000;

    /// What the user can choose to put in a file.
    public enum Part { General, Voice, Ai, Teach, Shortcuts, Awake, Notes }
    public static readonly IReadOnlyList<(Part Part, string Name, string Detail)> Parts =
    [
        (Part.General, "General", "Shortcut and place of the bar"),
        (Part.Voice, "Voice", "Voice, talking speed, key to hold, sounds"),
        (Part.Ai, "AI", "Which AI and model, without its key"),
        (Part.Teach, "Teach", "Your answers, what it learned from them, and learning from reactions"),
        (Part.Shortcuts, "Task shortcuts", "The numbered ones, not tasks that are waiting"),
        (Part.Awake, "Stay awake", "Time and battery limit"),
        (Part.Notes, "Private notes", "Your wishes, what it remembered and your comments on replies"),
    ];
    /// Notes can say private things, so only if asked for.
    public static readonly IReadOnlySet<Part> Usual = Parts.Select(p => p.Part).Where(p => p != Part.Notes).ToHashSet();

    /// One thing an import, or a wish of the user's, would change. `Copy` takes just this from other settings, so that it can be made and taken back.
    public sealed record Change(string Title, string Old, string New, Func<Settings, Settings, Settings> Copy)
    {
        /// It becomes part of Claude's instructions, so the user has to see all of it.
        public bool IsInstruction { get; init; }
        /// What the user should know before saying yes.
        public string? Note { get; init; }
        /// With this in it.
        public required Settings After { get; init; }
    }
    public sealed record Import(IReadOnlyList<Change> Changes, IReadOnlyList<string> Skipped)
    {
        public Settings Make(Settings now) => Changes.Aggregate(now, (s, c) => c.Copy(s, c.After));
        /// `before`: what Make was given. Whatever else has been changed since stays.
        public Settings Undo(Settings now, Settings before) => Changes.Aggregate(now, (s, c) => c.Copy(s, before));
    }

    // MARK: Single settings

    /// `ByName`: what Claude calls it, if it may change it when asked to.
    public sealed record Item(string Key, string? ByName, string Title, Part Part, Func<Settings, JsonNode> Get, Func<Settings, string> Show, Func<JsonNode, Settings, Settings?> With, Func<Settings, Settings, Settings> Copy)
    {
        public string? NoteWhenOn { get; init; }
        /// Null if this can't be a value of the setting.
        public Change? To(JsonNode raw, Settings now) =>
            With(raw, now) is { } after ? new(Title, Show(now), Show(after), Copy) { After = after, Note = Show(after) == "On" && Show(now) != "On" ? NoteWhenOn : null } : null;
    }

    private static string? Text(JsonNode raw) => raw is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    private static bool? Bool(JsonNode raw) => raw is JsonValue v && v.TryGetValue(out bool b) ? b : null;
    private static double? Number(JsonNode raw) => raw is JsonValue v && Bool(raw) is null && v.TryGetValue(out double d) && double.IsFinite(d) ? d : null;
    private static int? Whole(JsonNode raw) => Number(raw) is { } n && n == Math.Floor(n) && Math.Abs(n) < 1_000_000 ? (int)n : null;

    private static Item Flag(string key, string? name, string title, Part part, Func<Settings, bool> get, Func<Settings, bool, Settings> set, string? note = null) =>
        new(key, name, title, part, s => get(s), s => get(s) ? "On" : "Off", (raw, s) => Bool(raw) is { } b ? set(s, b) : null, (to, from) => set(to, get(from))) { NoteWhenOn = note };
    private static Item Choice(string key, string? name, string title, Part part, Func<Settings, string> get, Func<Settings, string, Settings?> set, Func<string, string>? show = null) =>
        new(key, name, title, part, s => get(s), s => (show ?? (v => v))(get(s)), (raw, s) => Text(raw) is { } t ? set(s, t) : null, (to, from) => set(to, get(from)) ?? to);

    public const double Slowest = 0.5, Fastest = 2;
    public static string SpeedLabel(double speed) => speed == 1 ? "Normal" : speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";
    public static readonly int[] Batteries = [10, 20, 30, 40, 50];
    /// Set by the app: the voices there are, by id and name. The first is the one for "".
    public static Func<IReadOnlyList<(string Id, string Name)>> Voices { get; set; } = () => [("", "Windows' default")];
    private static string VoiceName(string id) => Voices().FirstOrDefault(v => v.Id == id).Name ?? id;

    public static readonly IReadOnlyList<Item> Items =
    [
        Choice("windowsShortcut", "shortcut", "Shortcut", Part.General, s => s.Shortcut, (s, v) => v.Length <= 40 && KeyCombo.ProblemAsShortcut(v) is null ? s with { Shortcut = v.ToLowerInvariant() } : null, v => KeyCombo.ProblemAsShortcut(v) is null ? KeyCombo.Parse(v).ToString() : v),
        Choice("barPosition", "barPosition", "Place of the bar", Part.General, s => s.BarPlace.ToString().ToLowerInvariant(), (s, v) => Enum.TryParse<BarPlace>(v, true, out var p) && !int.TryParse(v, out _) ? s with { BarPlace = p } : null, v => v == "center" ? "Middle" : char.ToUpperInvariant(v[0]) + v[1..]),
        Choice("windowsVoice", "voice", "Voice", Part.Voice, s => s.Voice, (s, v) => v.Length <= 200 && Voices().Any(x => x.Id == v) ? s with { Voice = v } : null, VoiceName),
        new("speechSpeed", "speechSpeed", "Speed of the voice", Part.Voice, s => s.SpeechSpeed, s => SpeedLabel(s.SpeechSpeed), (raw, s) => Number(raw) is >= Slowest and <= Fastest and var n ? s with { SpeechSpeed = n } : null, (to, from) => to with { SpeechSpeed = from.SpeechSpeed }),
        Flag("readRepliesAloud", "readRepliesAloud", "Read answers aloud", Part.Voice, s => s.SpeaksReplies, (s, v) => s with { SpeaksReplies = v }),
        Flag("listeningSounds", "listeningSounds", "Sounds when it listens", Part.Voice, s => s.ListeningSounds, (s, v) => s with { ListeningSounds = v }),
        Choice("windowsTalkKey", "talkKey", "Key to hold", Part.Voice, s => s.TalkKey, (s, v) => TalkKeys.Code(v.ToLowerInvariant()) is not null ? s with { TalkKey = v.ToLowerInvariant() } : null, v => TalkKeys.Choices.FirstOrDefault(c => c.Name == v).Text ?? v),
        Choice("model", "model", "Model", Part.Ai, s => s.Thinking == Thinking.Smartest ? "Smartest" : "Default", (s, v) => v.ToLowerInvariant() switch { "default" => s with { Thinking = Thinking.Quick }, "smartest" => s with { Thinking = Thinking.Smartest }, _ => null }),
        Flag("learnFromReactions", null, "Learn from my reactions", Part.Teach, s => s.LearnsFromReactions, (s, v) => s with { LearnsFromReactions = v }, "It then keeps what you say about replies, on this PC."),
        Flag("tryOtherLengths", null, "Try other reply lengths", Part.Teach, s => s.TriesLengths, (s, v) => s with { TriesLengths = v }),
        new("awakeMinutes", null, "Stay awake for", Part.Awake, s => s.AwakeMinutes, s => s.AwakeMinutes == 0 ? "No limit" : Spans.Say(s.AwakeMinutes), (raw, s) => Whole(raw) is >= 0 and <= TaskShortcut.LongestWait and var n ? s with { AwakeMinutes = n } : null, (to, from) => to with { AwakeMinutes = from.AwakeMinutes }),
        new("awakeBattery", null, "On battery, staying awake ends at", Part.Awake, s => s.AwakeBattery, s => $"{s.AwakeBattery} %", (raw, s) => Whole(raw) is { } n && Batteries.Contains(n) ? s with { AwakeBattery = n } : null, (to, from) => to with { AwakeBattery = from.AwakeBattery }),
    ];

    /// Without characters that can't be seen, which could tell Claude something the user isn't shown. Joiners stay: emoji and some languages need them.
    public static string Cleaned(string text) => string.Concat(text.EnumerateRunes().Where(r => System.Text.Rune.GetUnicodeCategory(r) switch
    {
        UnicodeCategory.Control => r.Value is '\n' or '\t',
        UnicodeCategory.Format => r.Value is 0x200D or 0x200C,
        _ => true,
    }).Select(r => r.ToString()));

    // MARK: Export

    private static readonly JsonSerializerOptions format = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Name(DateTime now) => $"Jarvis settings {now:yyyy-MM-dd}.json";

    public static string Export(Settings s, IReadOnlySet<Part> parts, DateTimeOffset now)
    {
        var values = new JsonObject();
        foreach (var item in Items.Where(i => parts.Contains(i.Part))) values[item.Key] = item.Get(s).DeepClone();
        var file = new JsonObject { ["kind"] = Kind, ["version"] = Version, ["saved"] = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), ["settings"] = values };
        if (parts.Contains(Part.Ai) && (s.Provider == Provider.Claude || Service.Of(s) is not null))
        {
            var ai = new JsonObject { ["provider"] = s.Provider.ToString() };
            if (s.Provider == Provider.Other) (ai["address"], ai["model"]) = (s.ServiceAddress, s.ServiceModel);
            file["ai"] = ai;
        }
        var taught = s.Taught;
        if (parts.Contains(Part.Teach) && (taught.Lessons.All.Count > 0 || taught.Guide.Length > 0))
        {
            var teach = new JsonObject { ["briefReplies"] = taught.Brief.ToString().ToLowerInvariant() };
            if (taught.Lessons.All.Count > 0) teach["answers"] = new JsonArray([.. taught.Lessons.All.Select(l => (JsonNode)new JsonObject { ["situation"] = l.Id, ["wanted"] = l.Wanted })]);
            if (taught.Guide.Length > 0) teach["guide"] = taught.Guide;
            file["teach"] = teach;
        }
        if (parts.Contains(Part.Shortcuts) && s.TaskShortcuts.All.Count > 0) file["windowsTaskShortcuts"] = JsonSerializer.SerializeToNode(s.TaskShortcuts.All, plain);
        if (parts.Contains(Part.Notes))
        {
            var notes = new JsonObject();
            if (s.Instructions.Length > 0) notes["customInstructions"] = s.Instructions;
            if (s.Memory.Length > 0) notes["memory"] = s.Memory;
            if (taught.Corrections.All.Count > 0) notes["corrections"] = new JsonArray([.. taught.Corrections.All.Select(c => (JsonNode)new JsonObject { ["request"] = c.Request, ["reply"] = c.Reply, ["comment"] = c.Comment })]);
            if (notes.Count > 0) file["notes"] = notes;
        }
        return file.ToJsonString(format);
    }

    // MARK: Import

    public static Import Read(string path, Settings now)
    {
        using var file = File.OpenRead(path);
        if (file.Length > MaxBytes) throw new ToolException("This file is too big to be settings.");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return Read(bytes, now);
    }

    /// A name that is there twice only shows up when it is looked for, so all of it is looked at once.
    private static void Walk(JsonNode? node)
    {
        if (node is JsonObject o) foreach (var (_, value) in o) Walk(value);
        else if (node is JsonArray a) foreach (var value in a) Walk(value);
    }

    /// Checks everything and changes nothing.
    public static Import Read(byte[] data, Settings now)
    {
        if (data.Length > MaxBytes) throw new ToolException("This file is too big to be settings.");
        JsonObject? file = null;
        try
        {
            file = JsonNode.Parse(data.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? data[3..] : data) as JsonObject;
            Walk(file);
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { file = null; }
        if (file?.Text("kind") != Kind || file["version"] is not { } v || Whole(v) is not { } made || made < 1) throw new ToolException("This isn't a settings file, or it is damaged.");
        if (made > Version) throw new ToolException("This file is from a newer version. Update Jarvis first.");
        var changes = new List<Change>();
        var skipped = new List<string>();
        void Add(Change change) { if (change.Old != change.New) changes.Add(change); }
        JsonObject Section(string name)
        {
            if (file[name] is null) return [];
            if (file[name] is JsonObject section) return section;
            skipped.Add($"“{name}”: not readable");
            return [];
        }
        void AddText(JsonNode? raw, string title, int limit, Func<Settings, string> get, Func<Settings, string, Settings> set)
        {
            if (raw is null) return;
            if (Text(raw) is not { } given || given.Length > limit) { skipped.Add($"{title}: not text, or too long"); return; }
            var words = Cleaned(given.Replace("\r\n", "\n"));
            if (words.Trim().Length > 0) Add(new(title, get(now), words, (to, from) => set(to, get(from))) { After = set(now, words), IsInstruction = true });
        }

        var values = Section("settings");
        foreach (var item in Items)
        {
            if (values[item.Key] is not { } raw) continue;
            if (item.To(raw, now) is { } change) Add(change);
            else skipped.Add(item.Key == "windowsVoice" && Text(raw) is not null ? $"{item.Title}: not on this PC" : $"{item.Title}: not a possible value");
        }
        int unknown = values.Count(x => Items.All(i => i.Key != x.Key));
        if (unknown > 0) skipped.Add(unknown == 1 ? "1 setting that Windows doesn't have" : $"{unknown} settings that Windows doesn't have");

        if (file["ai"] is not null)
        {
            static string Shown(Settings s) => s.Provider == Provider.Other ? $"{s.ServiceAddress} ({s.ServiceModel})" : s.Provider.ToString();
            static Settings CopyAi(Settings to, Settings from) => to with { Provider = from.Provider, ServiceAddress = from.ServiceAddress, ServiceModel = from.ServiceModel };
            var ai = Section("ai");
            string address = ai.Text("address") ?? "", model = ai.Text("model") ?? "";
            bool isKnown = Enum.TryParse<Provider>(ai.Text("provider"), out var provider) && Enum.IsDefined(provider) && !int.TryParse(ai.Text("provider"), out _);
            var after = now with { Provider = provider };
            if (provider == Provider.Other) after = after with { ServiceAddress = address, ServiceModel = model };
            bool isFine = isKnown && (provider != Provider.Other || address.Length <= 500 && model.Length <= 200 && address == Cleaned(address) && model == Cleaned(model)) && (provider == Provider.Claude || Service.Of(after) is not null);
            if (!isFine) skipped.Add("AI: not a possible one");
            else
            {
                var service = Service.Of(after);
                Add(new("AI", Shown(now), Shown(after), CopyAi)
                {
                    After = after,
                    // Pictures of the screen go there, so the user has to know.
                    Note = service is null ? null : service.IsLocal ? "A model on this PC. It has to be running here." : $"Your requests and pictures of your screen then go to {service.Address.Host}. Its key isn't in the file: add it under AI.",
                });
            }
        }

        var teach = Section("teach");
        if (teach["answers"] is { } answers)
        {
            var lessons = new SortedDictionary<int, Lesson>();
            var given = answers as JsonArray ?? [];
            // The questions are Jarvis's own; the file only says which one and what the user wanted to hear.
            foreach (var one in given.OfType<JsonObject>())
                if (one["situation"] is { } n && Whole(n) is { } id && Situation.With(id) is { } about && !lessons.ContainsKey(id) && one.Text("wanted") is { Length: <= Teaching.WantedLimit } wanted)
                    lessons[id] = new(id, about.Request, about.Facts, Cleaned(wanted).Trim());
            if (lessons.Count < Math.Max(given.Count, 1)) skipped.Add("Teach answers: some or all not readable");
            static string Shown(Taught t) => string.Join('\n', t.Lessons.All.Select(l => $"{l.Request}: {(l.Wanted.Length == 0 ? "(nothing)" : l.Wanted)}"));
            var after = now.Taught with { Lessons = new([.. lessons.Values]) };
            if (lessons.Count > 0) Add(new("Teach answers", Shown(now.Taught), Shown(after), (to, from) => to with { Taught = to.Taught with { Lessons = from.Taught.Lessons } }) { After = now with { Taught = after }, IsInstruction = true });
        }
        // How well the guide did in the test says nothing about another one.
        AddText(teach["guide"], "What Teach learned", TextLimit, s => s.Taught.Guide, (s, t) => s with { Taught = s.Taught with { Guide = t, Fit = null } });
        if (teach["briefReplies"] is { } brief)
        {
            static string Shown(Settings s) => s.Taught.Brief switch { Brief.Done => "“Done.”", Brief.Silent => "Nothing", _ => "A full reply" };
            if (Text(brief) is "full" or "done" or "silent")
            {
                var after = now with { Taught = now.Taught with { Brief = Enum.Parse<Brief>(Text(brief)!, true) } };
                Add(new("After quick things it says", Shown(now), Shown(after), (to, from) => to with { Taught = to.Taught with { Brief = from.Taught.Brief } }) { After = after });
            }
            else skipped.Add("After quick things it says: not a possible value");
        }

        // Added to those there are; only a number in both is replaced. Nothing starts.
        if (file["windowsTaskShortcuts"] is { } raws)
        {
            var given = raws as JsonArray ?? [];
            var read = new Dictionary<int, TaskShortcut>();
            foreach (var one in given)
            {
                TaskShortcut? made1 = null;
                try { made1 = one.Deserialize<TaskShortcut>(plain)?.Tidied; } catch (JsonException) { }
                if (made1 is null || made1.Problem() is not null || Cleaned(made1.Action) != made1.Action || Cleaned(made1.Condition) != made1.Condition || made1.Message is { } m && Cleaned(m.Text + m.App + m.Chat) != m.Text + m.App + m.Chat) continue;
                read.TryAdd(made1.Number, made1 with { Id = now.TaskShortcuts.All.Any(s => s.Id == made1.Id && s.Number != made1.Number) ? Guid.NewGuid() : made1.Id });
            }
            if (read.Count < Math.Max(given.Count, 1)) skipped.Add("Shortcuts: some or all not readable");
            static string Shown(Settings s) => string.Join('\n', s.TaskShortcuts.All.Select(t => t.ReadBack()));
            var after = now with { TaskShortcuts = new([.. now.TaskShortcuts.All.Where(s => !read.ContainsKey(s.Number)).Concat(read.Values).OrderBy(s => s.Number)]) };
            if (read.Count > 0) Add(new("Task shortcuts", Shown(now), Shown(after), (to, from) => to with { TaskShortcuts = from.TaskShortcuts }) { After = after, IsInstruction = true });
        }
        else if (file["shortcuts"] is JsonArray { Count: > 0 }) skipped.Add("Task shortcuts of a Mac: they name its apps, so make them again here");

        var notes = Section("notes");
        AddText(notes["customInstructions"], "Your wishes", Settings.InstructionsLimit, s => s.Instructions, (s, t) => s with { Instructions = t });
        AddText(notes["memory"], "What it remembered", Settings.MemoryLimit, s => s.Memory, (s, t) => s with { Memory = t });
        if (notes["corrections"] is { } comments)
        {
            var given = comments as JsonArray ?? [];
            var read = given.OfType<JsonObject>().Take(Teaching.KeptCorrections)
                .Where(c => c.Text("request") is { Length: <= 200 } && c.Text("reply") is { Length: <= 300 } && c.Text("comment") is { Length: > 0 and <= 200 })
                .Select(c => new Correction(Cleaned(c.Text("request")!), Cleaned(c.Text("reply")!), Cleaned(c.Text("comment")!))).ToList();
            if (read.Count < Math.Max(given.Count, 1)) skipped.Add("Your comments on replies: some or all not readable");
            static string Shown(Taught t) => string.Join('\n', t.Corrections.All.Select(c => $"{c.Request} → {c.Reply}: {c.Comment}"));
            var after = now.Taught with { Corrections = new(read) };
            if (read.Count > 0) Add(new("Your comments on replies", Shown(now.Taught), Shown(after), (to, from) => to with { Taught = to.Taught with { Corrections = from.Taught.Corrections } }) { After = now with { Taught = after }, IsInstruction = true });
        }
        return new(changes, skipped);
    }
}

/// Jarvis's own settings, changed by asking: "talk faster", "move the bar to the left". It can't see or click its own windows, which also keeps it away from
/// its safety settings and its own questions. Only after the user's yes.
public static class SettingsByName
{
    public const string Tool = "change_settings";
    private static IEnumerable<SettingsFile.Item> Items => SettingsFile.Items.Where(i => i.ByName is not null);

    public static JsonObject Definition => new()
    {
        ["name"] = Tool,
        ["description"] = "Change Jarvis's own settings, for \"talk faster\", \"move your bar to the left\" or \"stop reading replies aloud\". The user is asked once and has to say yes, so don't ask yourself. Without settings it returns what they are now, and the voices there are. All other settings, such as safety, phones, keys and what it learns, only the user can change, in Jarvis's settings.",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["settings"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "all that the request changes, as {<setting>: <new value>}. speechSpeed: how fast it reads, 0.5 to 2 (1 is normal); \"+0.25\" or \"-0.25\" means that much more or less than now. barPosition: left, center or right. "
                        + "true or false: readRepliesAloud, listeningSounds. model: Default or Smartest. voice: a voice's name. talkKey: " + string.Join(", ", TalkKeys.Choices.Select(c => c.Name)) + ". shortcut: keys such as ctrl+alt+j",
                },
            },
        },
    };

    /// Checks everything and changes nothing. One that can't be is an error for all of them, so that the user isn't asked about half of what they said.
    public static IReadOnlyList<SettingsFile.Change> Changes(JsonObject wishes, Settings now)
    {
        var unknown = wishes.Select(w => w.Key).Where(k => Items.All(i => i.ByName != k)).Order().ToList();
        if (unknown.Count > 0) throw new ToolException($"Nothing changed. {string.Join(", ", unknown)} can't be changed here. These can: {string.Join(", ", Items.Select(i => i.ByName))}. Anything else the user has to change themselves in Jarvis's settings; tell them so.");
        var changes = new List<SettingsFile.Change>();
        foreach (var item in Items)
        {
            if (wishes[item.ByName!] is not { } wish) continue;
            var change = item.To(Value(wish, item, now), now) ?? throw new ToolException($"Nothing changed. {item.ByName} can't be {wish.ToJsonString()}." + (item.ByName == "voice" ? $" There are: {string.Join(", ", SettingsFile.Voices().Select(v => v.Name))}." : ""));
            if (change.Old != change.New) changes.Add(change);
        }
        return changes;
    }

    /// What Claude wrote, the way the setting keeps it: "+0.25" is counted from what it is now, and a voice goes by its name.
    private static JsonNode Value(JsonNode wish, SettingsFile.Item item, Settings now)
    {
        if (wish is not JsonValue v || !v.TryGetValue(out string? text)) return wish;
        text = text.Trim();
        var current = item.Get(now);
        if (current is JsonValue c && c.TryGetValue(out bool _)) return text.ToLowerInvariant() switch { "true" or "on" => true, "false" or "off" => false, _ => wish };
        if (current is JsonValue d && d.TryGetValue(out double was) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            return text[0] is '+' or '-' ? Math.Clamp(Math.Round(was + number, 2), SettingsFile.Slowest, SettingsFile.Fastest) : number;
        if (item.ByName == "voice")
        {
            var voices = SettingsFile.Voices();
            string? Match(Func<string, bool> fits) => voices.Where(x => fits(x.Name)).Select(x => x.Id).FirstOrDefault();
            return Match(n => n.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? Match(n => n.Contains(text, StringComparison.OrdinalIgnoreCase)) ?? text;
        }
        return text;
    }

    public static string List(Settings now) => string.Join('\n', Items.Select(i => $"{i.ByName} ({i.Title}): {i.Show(now)}" + (i.ByName == "voice" ? $". There are: {string.Join(", ", SettingsFile.Voices().Select(v => v.Name))}" : "")));

    public static string Question(IReadOnlyList<SettingsFile.Change> changes)
    {
        var parts = changes.Select(c => $"“{c.Title}” from {c.Old} to {c.New}").ToList();
        return $"Change {(parts.Count > 1 ? string.Join(", ", parts.SkipLast(1)) + " and " + parts[^1] : parts[0])}?";
    }
}
