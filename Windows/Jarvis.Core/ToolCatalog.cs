using System.Text.Json.Nodes;

namespace Jarvis.Core;

/// The tools and their descriptions, as Claude reads them.
public static class ToolCatalog
{
    private sealed record Property(string Name, string Type, string Description = "", bool IsNeeded = false);
    private sealed record Tool(string Name, string Description, params Property[] Properties);

    private static Property Needed(string name, string type, string description = "") => new(name, type, description, true);
    private static readonly Property x = Needed("x", "number"), y = Needed("y", "number");
    private static readonly Property window = new("app", "string"), title = new("title", "string");

    /// What do_steps can do. Each is one line in its description rather than a tool of its own: far fewer tokens with every request.
    private static readonly Tool[] actions =
    [
        new("click", "Click there.", x, y, new("button", "string", "left (default) or right"), new("clicks", "integer", "2 for a double-click, 3 for a triple-click")),
        new("move_mouse", "Move the mouse without clicking.", x, y),
        new("drag", "Press at one point, drag to another, let go.", Needed("from_x", "number"), Needed("from_y", "number"), Needed("to_x", "number"), Needed("to_y", "number")),
        new("scroll", "Scroll at a point, in lines; positive dy goes down, positive dx right.", x, y, new("dy", "integer"), new("dx", "integer")),
        new("type_text", "Type into the box that has the keyboard. In browsers and chat apps a line break stays inside the box; press_keys enter sends.", Needed("text", "string")),
        new("press_keys", "Press a key or shortcut, e.g. 'enter', 'ctrl+t', 'alt+f4', 'win', 'down'.", Needed("keys", "string")),
        new("open_app", "Start an app or bring it to the front, by its name in the Start menu; or open a file or folder by its full path.", Needed("name", "string")),
        new("open_url", "Open a page in the default browser.", Needed("url", "string", "http(s) address")),
        new("window_action", "Manage a window.", Needed("action", "string", "focus, minimize, maximize, restore, close, tile_left, tile_right, or move_resize with x, y, width, height"), window, title, new("x", "number"), new("y", "number"), new("width", "number"), new("height", "number")),
        new("quit_app", "Close all windows of an app; it may ask to save.", Needed("app", "string"), new("force", "boolean", "end it without saving: only if the user asks")),
        new("ui_press", "Press element #index of the latest list: buttons, checkboxes, links, tabs, menu items.", Needed("index", "integer")),
        new("ui_set_value", "Replace the text of field #index and check that it took.", Needed("index", "integer"), Needed("text", "string")),
        new("ui_tree", "List the elements of a window, more of them than come with a screenshot.", window, title, new("max", "integer", "default 150, at most 400")),
        new("list_windows", "List the open windows from front to back."),
        new("wait", "Wait up to `seconds`. With `until` it ends when that text shows up in the front window, and fails if it doesn't; 'prompt' means the command just typed in a terminal has finished, and returns its output.", Needed("seconds", "number", "at most 120 with until, else 10"), new("until", "string", "text to look for, with | between alternatives")),
        new("browser_navigate", "Open an address in the browser window in front.", Needed("url", "string"), new("new_tab", "boolean")),
        new("browser_tabs", "List the tabs of the browser window."),
        new("browser_switch_tab", "Go to a tab by its number from browser_tabs.", Needed("tab", "integer")),
        new("browser_back", "Go back."), new("browser_forward", "Go forward."), new("browser_reload", "Load the page again."),
        new("browser_read", "Read the text of the open page."),
        new("point_out", "Point at something on the user's screen: draws around it and puts your text in a small box beside it, with an arrow. Follows it when it moves and goes away by itself once read. Give index, or x and y of its middle with width and height.", new("index", "integer"), new("x", "number"), new("y", "number"), new("width", "number"), new("height", "number"), Needed("text", "string", "a few words; \"1. Click here\" shows the number as a badge"), new("shape", "string", "rect (default), circle, underline or dot")),
        new("show_text", "Show text in the bar while you go on.", Needed("text", "string")),
        new("set_status", "Say in 2 to 4 words what you are doing, for a long task.", Needed("label", "string")),
        new("remember", "Save a short note about the user's lasting preferences for later sessions.", Needed("note", "string")),
    ];

    private static readonly JsonObject steps = new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" }, ["description"] = """Ordered steps, each {<action>: <its argument>}, such as {"press_keys": "enter"}, or with several {<action>: {<name>: <value>, …}}, such as {"click": {"x": 10, "y": 20}}""" };

    public static readonly IReadOnlySet<string> Names = actions.Select(a => a.Name).ToHashSet();
    private static readonly Dictionary<string, string> main = actions.Where(a => a.Properties.Length > 0).ToDictionary(a => a.Name, a => (a.Properties.FirstOrDefault(p => p.IsNeeded) ?? a.Properties[0]).Name);

    /// `more`: those that are only there while something is switched on.
    public static JsonArray List(JsonArray more) => [.. List().Concat(more).Select(t => t!.DeepClone())];
    public static JsonArray List() => [.. Own().Concat(TaskWords.Tools()).Select(t => t!.DeepClone())];
    private static JsonArray Own()
    {
        var all = string.Join('\n', actions.Select(a =>
            $"{a.Name}({string.Join(", ", a.Properties.Select(p => p.IsNeeded ? p.Name : p.Name + "?"))}) {a.Description}"
            + string.Concat(a.Properties.Where(p => p.Description.Length > 0).Select(p => $" {p.Name}: {p.Description}."))));
        return
        [
            Describe("do_steps", "Act on the PC: runs one or more actions in order and returns ONE screenshot at the end. The first one that fails stops the rest. Put everything you already know you will do into one call. Actions (? = optional; x and y are pixels of the latest screenshot; app is a program's name from list_windows, default the window in front):\n" + all,
                new() { ["steps"] = steps.DeepClone(), ["look"] = Property_("boolean", "false = no screenshot at the end, if you don't need to see the result"),
                    ["say"] = Property_("string", "your final reply, if these steps finish the request; the user gets it the moment they have worked"),
                    ["again"] = Property_("boolean", "with say: true if the same request tomorrow needs exactly these steps, whatever is on the screen by then") }, "steps"),
            Describe("screenshot", "Take a picture of the user's screen.", []),
            Describe("ask_user", "Ask the user something only they know, and wait for the answer.", new() { ["question"] = Property_("string", "") }, "question"),
            Describe("confirm_action", "REQUIRED before anything that sends (messages, mail, posts, forms), buys, pays, deletes, or closes unsaved work. Shows the user what you are about to do and waits for their yes; without one the answer is no. The steps run at once after a yes, and never otherwise.",
                new() { ["description"] = Property_("string", "exactly what will happen, with names, amounts and what is sent, e.g. 'Send \"See you at 3\" to Alex in Slack'"), ["steps"] = steps.DeepClone() }, "description", "steps"),
            SettingsByName.Definition,
            Describe("start_agents", "Start Claude Code jobs in the background, all at the same time, and return immediately. With a folder the agent codes there: it can read, edit and run tests (the user is asked first, so don't ask yourself). Without one it just answers a question.",
                new()
                {
                    ["agents"] = new JsonObject
                    {
                        ["type"] = "array", ["description"] = "1 to 4 jobs",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object", ["required"] = new JsonArray("task"),
                            ["properties"] = new JsonObject
                            {
                                ["task"] = Property_("string", "complete, self-contained instructions"),
                                ["title"] = Property_("string", "a short label in the user's language, up to six words, without paths and private details"),
                                ["folder"] = Property_("string", "full path of the project folder for coding work; leave it out for a question"),
                            },
                        },
                    },
                    ["say"] = Property_("string", "your final reply, when starting these finishes the request"),
                }, "agents"),
            Describe("agent_results", "Get what the background agents have produced.", new()
            {
                ["wait_seconds"] = Property_("number", "wait up to this long for those that run, 0 to 300 (default 0)"),
                ["ids"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" }, ["description"] = "only these jobs" },
                ["first"] = Property_("boolean", "return as soon as any of them ends"),
            }),
        ];
    }

    private static JsonObject Property_(string type, string description) => new() { ["type"] = type, ["description"] = description };
    private static JsonObject Describe(string name, string description, JsonObject properties, params string[] needed) => new()
    {
        ["name"] = name, ["description"] = description,
        ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray([.. needed.Select(n => (JsonNode)n)]) },
    };

    /// A step as Claude writes it, {"press_keys": "enter"} or {"wait": {"until": "prompt"}}.
    public static (string Name, JsonObject Arguments) Step(JsonNode? written)
    {
        if (written is not JsonObject step || step.Count == 0) throw new ToolException("Each step has to be an object such as {\"press_keys\": \"enter\"}.");
        if (step.Text("tool") is { } named) return (named, (step["args"] as JsonObject)?.DeepClone() as JsonObject ?? []);
        if (step.Count > 1) throw new ToolException("Each step has to hold one action: " + string.Join(", ", step.Select(s => s.Key)));
        var (name, value) = step.First();
        if (value is JsonObject arguments) return (name, (JsonObject)arguments.DeepClone());
        return (name, value is not null && value is not JsonArray && main.TryGetValue(name, out var only) ? new() { [only] = value.DeepClone() } : []);
    }

    /// In the user's words, for the question whether to go ahead. It doesn't rest on what Claude says it is about to do.
    public static string Describe(string name, JsonObject a, ElementBook book)
    {
        string Element() { try { return a.Whole("index") is { } i ? $"“{book[i].Info.Name}”" : "?"; } catch (ToolException) { return "something that is gone"; } }
        static string Short(string? s) => s is null ? "" : s.Length > 160 ? s[..160] + "…" : s;
        return name switch
        {
            "type_text" => $"type “{Short(a.Text("text"))}”",
            "ui_set_value" => $"write “{Short(a.Text("text"))}” into {Element()}",
            "press_keys" => $"press {a.Text("keys")}",
            "ui_press" => $"press {Element()}",
            "click" => "click on the screen",
            "drag" => "drag something",
            "open_app" => $"open {a.Text("name")}",
            "open_url" or "browser_navigate" => $"open {Short(a.Text("url"))}",
            "quit_app" => a.Flag("force") ? $"end {a.Text("app")} without saving" : $"close {a.Text("app")}",
            "window_action" => $"{a.Text("action")} {a.Text("app") ?? "the window"}",
            _ => "",
        };
    }
}
