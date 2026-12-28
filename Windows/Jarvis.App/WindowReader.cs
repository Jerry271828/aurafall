using System.Windows.Automation;
using Jarvis.Core;

namespace Jarvis.App;

/// Reads windows through UI Automation, the way screen readers do. Slow apps can take long to answer, so it always runs away from the bar's thread.
internal static class WindowReader
{
    private const int MostVisited = 3000;

    private static readonly Dictionary<ControlType, string> roles = new()
    {
        [ControlType.Button] = "button", [ControlType.CheckBox] = "checkbox", [ControlType.RadioButton] = "radio", [ControlType.ComboBox] = "combobox", [ControlType.Edit] = "edit", [ControlType.Document] = "document",
        [ControlType.Hyperlink] = "link", [ControlType.ListItem] = "listitem", [ControlType.MenuItem] = "menuitem", [ControlType.TabItem] = "tab", [ControlType.TreeItem] = "treeitem", [ControlType.Slider] = "slider",
        [ControlType.Spinner] = "spinner", [ControlType.SplitButton] = "splitbutton", [ControlType.DataItem] = "row", [ControlType.HeaderItem] = "headeritem", [ControlType.Text] = "text", [ControlType.Image] = "image",
        [ControlType.ProgressBar] = "progressbar", [ControlType.StatusBar] = "statusbar", [ControlType.Menu] = "menu", [ControlType.Window] = "window",
    };

    private static readonly CacheRequest wanted = Wanted();
    private static CacheRequest Wanted()
    {
        var request = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
        foreach (var property in (AutomationProperty[])[AutomationElement.ControlTypeProperty, AutomationElement.NameProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsEnabledProperty,
            AutomationElement.IsOffscreenProperty, AutomationElement.IsPasswordProperty, AutomationElement.ProcessIdProperty, ValuePattern.ValueProperty, TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty]) request.Add(property);
        return request;
    }

    private static T? Cached<T>(AutomationElement e, AutomationProperty property) => e.GetCachedPropertyValue(property, true) is T value ? value : default;

    /// Null for a part that isn't listed, such as a pane.
    private static ElementInfo Describe(AutomationElement e, string? layer)
    {
        var type = Cached<ControlType>(e, AutomationElement.ControlTypeProperty);
        var role = type is not null && roles.TryGetValue(type, out var known) ? known : "";
        bool isPassword = Cached<bool>(e, AutomationElement.IsPasswordProperty);
        var value = isPassword ? "" : role is "checkbox" or "button" && Cached<object>(e, TogglePattern.ToggleStateProperty) is ToggleState state ? state == ToggleState.On ? "on" : role == "checkbox" ? "off" : ""
            : role is "tab" or "listitem" or "radio" or "treeitem" ? Cached<bool>(e, SelectionItemPattern.IsSelectedProperty) ? "selected" : ""
            : Cached<string>(e, ValuePattern.ValueProperty) ?? "";
        var r = Cached<System.Windows.Rect>(e, AutomationElement.BoundingRectangleProperty);
        bool isThere = !r.IsEmpty && double.IsFinite(r.X) && double.IsFinite(r.Width);
        return new(role, isPassword && role == "edit" ? "Password" : ElementInfo.Tidy(Cached<string>(e, AutomationElement.NameProperty)), ElementInfo.Tidy(value),
            isThere ? new((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height) : default, Cached<bool>(e, AutomationElement.IsEnabledProperty)) { Layer = layer, IsPassword = isPassword };
    }

    private static bool IsGone(Exception e) => e is ElementNotAvailableException or System.Runtime.InteropServices.COMException or InvalidOperationException or TimeoutException or ArgumentException;

    /// Runs away from the bar's thread. Null if the app doesn't answer in time.
    private static async Task<T?> Away<T>(Func<T?> work, TimeSpan limit, CancellationToken pass)
    {
        var task = Task.Run(() => { try { return work(); } catch (Exception e) when (IsGone(e)) { return default; } }, CancellationToken.None);
        try { return await task.WaitAsync(limit, pass); } catch (TimeoutException) { return default; }
    }

    public static Task<ElementList?> Read(AppWindow window, int most, TimeSpan limit, CancellationToken pass) => Away(() =>
    {
        long end = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        var items = new List<ListedElement>();
        bool isCut = false;
        // Depth first, so that what belongs together is read together.
        var left = new Stack<(AutomationElement Element, int Depth, string? Layer)>();
        using (wanted.Activate())
        {
            void Begin(nint handle, string? layer) { try { left.Push((AutomationElement.FromHandle(handle), 0, layer)); } catch (Exception e) when (IsGone(e)) { } }
            Begin(window.Handle, null);
            foreach (var dropped in OpenWindows.Dropped(window)) Begin(dropped, "menu");
            for (int visited = 0; left.Count > 0; visited++)
            {
                if (visited >= MostVisited || Environment.TickCount64 > end || pass.IsCancellationRequested) { isCut = true; break; }
                var (element, depth, layer) = left.Pop();
                try
                {
                    var type = Cached<ControlType>(element, AutomationElement.ControlTypeProperty);
                    if (type == ControlType.ScrollBar || type == ControlType.Thumb || depth > 0 && Cached<bool>(element, AutomationElement.IsOffscreenProperty) && type != ControlType.Pane && type != ControlType.Group) continue;
                    if (depth > 0 && layer is null && type == ControlType.Menu) layer = "menu";
                    if (depth > 0 && layer is null && type == ControlType.Window) layer = "dialog";
                    var info = Describe(element, layer);
                    if (info.IsWorthListing) items.Add(new(info, element, window));
                    if (depth >= 60 || info.Role is "text" or "image" or "link" or "button" && info.Name.Length > 0) continue;
                    var children = element.FindAll(TreeScope.Children, Condition.TrueCondition);
                    for (int i = children.Count - 1; i >= 0; i--) left.Push((children[i], depth + 1, layer));
                }
                catch (Exception e) when (IsGone(e)) { }
            }
        }
        var (sorted, isMore) = ElementOrder.Sort(items, most);
        return new ElementList(window, sorted, isCut || isMore);
    }, limit * 2, pass);

    public static async Task<string> ReadText(AppWindow window, TimeSpan limit, CancellationToken pass)
    {
        var text = await Away(() =>
        {
            var whole = AutomationElement.FromHandle(window.Handle);
            var hasText = new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true);
            // In a browser the address bar has text too, so there only the page counts.
            var place = KnownApps.IsBrowser(window.App) ? whole.FindFirst(TreeScope.Descendants, new AndCondition(hasText, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document), new PropertyCondition(AutomationElement.IsOffscreenProperty, false)))
                : whole.FindFirst(TreeScope.Descendants, new AndCondition(hasText, new PropertyCondition(AutomationElement.IsPasswordProperty, false)));
            if (place is null || place.Current.IsPassword) return null;
            return ((TextPattern)place.GetCurrentPattern(TextPattern.Pattern)).DocumentRange.GetText(200_000);
        }, limit, pass);
        if (!string.IsNullOrWhiteSpace(text)) return text.Replace("\r\n", "\n").Replace('\r', '\n');
        var list = await Read(window, 400, limit, pass);
        return list is null ? "" : string.Join('\n', list.Items.OrderBy(i => i.Info.Frame.Y).Select(i => $"{i.Info.Name} {i.Info.Value}".Trim()));
    }

    /// The control at this place, rather than the word or picture in it.
    public static Task<string?> NameAt(ScreenPoint at, CancellationToken pass) => Away(() =>
    {
        var e = AutomationElement.FromPoint(new(at.X, at.Y));
        for (int i = 0; e is not null && i < 5; i++, e = TreeWalker.ControlViewWalker.GetParent(e))
        {
            var now = e.Current;
            if (roles.TryGetValue(now.ControlType, out var role) && role is "button" or "link" or "menuitem" or "splitbutton" or "listitem" or "tab") return now.Name;
        }
        return null;
    }, TimeSpan.FromMilliseconds(700), pass);

    private static readonly string[] drawnPages = ["Google Docs", "Google Sheets", "Google Slides", "Figma", "Canva", ".docx", ".xlsx", ".pptx"];

    public static async Task<FocusedBox> Focused(CancellationToken pass)
    {
        var front = OpenWindows.Front();
        var app = front?.App ?? "";
        bool isBrowser = KnownApps.IsBrowser(app);
        var box = await Away(() =>
        {
            var e = AutomationElement.FocusedElement;
            if (e is null) return null;
            var now = e.Current;
            if (now.ProcessId == Environment.ProcessId) return null;
            if (now.IsPassword) return new FocusedBox(FocusedBox.Kinds.Password, null, app);
            if (KnownApps.IsTerminal(app) || KnownApps.IsEditor(app) || isBrowser && drawnPages.Any(p => front!.Title.Contains(p, StringComparison.OrdinalIgnoreCase))) return new(FocusedBox.Kinds.Silent, null, app);
            var value = e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) ? (ValuePattern)v : null;
            var words = e.TryGetCurrentPattern(TextPattern.Pattern, out var t) ? (TextPattern)t : null;
            bool isBox = now.ControlType == ControlType.Edit || now.ControlType == ControlType.ComboBox || now.ControlType == ControlType.Document && !isBrowser || value is { Current.IsReadOnly: false };
            if (isBox && value is { Current.IsReadOnly: true }) isBox = false;
            if (!isBox) return new(isBrowser ? FocusedBox.Kinds.Page : FocusedBox.Kinds.Other, null, app) { Button = roles.TryGetValue(now.ControlType, out var role) && role is "button" or "link" or "menuitem" or "splitbutton" or "listitem" ? now.Name : null };
            // The text itself is surer than the value, which some boxes leave empty. A long document would take too long to read again and again.
            var text = value?.Current.Value is { Length: > 0 } written ? written : words?.DocumentRange.GetText(20_001) ?? value?.Current.Value;
            return text is null || text.Length > 20_000 ? new(FocusedBox.Kinds.Silent, null, app) : new(FocusedBox.Kinds.Text, text, app);
        }, TimeSpan.FromSeconds(1.5), pass);
        return box ?? new(FocusedBox.Kinds.Other, null, app);
    }

    public static Task<ElementInfo?> Now(ListedElement element, CancellationToken pass) =>
        Away(() => Describe(((AutomationElement)element.Handle).GetUpdatedCache(wanted), element.Info.Layer), TimeSpan.FromSeconds(2), pass);

    public static async Task<bool> Press(ListedElement element, CancellationToken pass)
    {
        var target = (AutomationElement)element.Handle;
        var role = element.Info.Role;
        Gate.Check(pass);
        // Fields, lines of a list and pictures are clicked, as a user would.
        var press = await Away<Action>(() =>
        {
            if (role is "edit" or "document" or "listitem" or "row" or "text" or "image") return null;
            if (target.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) return ((InvokePattern)invoke).Invoke;
            if (target.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) return ((TogglePattern)toggle).Toggle;
            if (role is "tab" or "radio" && target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) return ((SelectionItemPattern)select).Select;
            if (target.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand))
                return ((ExpandCollapsePattern)expand).Current.ExpandCollapseState == ExpandCollapseState.Expanded ? ((ExpandCollapsePattern)expand).Collapse : ((ExpandCollapsePattern)expand).Expand;
            return null;
        }, TimeSpan.FromSeconds(2), pass);
        if (press is null) return false;
        Gate.Check(pass);
        // A button that opens a dialog only answers once that is closed, so no answer isn't a failure.
        var pressing = Task.Run(press, CancellationToken.None);
        try { await pressing.WaitAsync(TimeSpan.FromSeconds(1.5), pass); }
        catch (TimeoutException) { }
        catch (Exception e) when (IsGone(e)) { throw new ToolException("It couldn't be pressed: " + (e is ElementNotEnabledException ? "it is disabled." : "it is gone or doesn't answer.")); }
        return true;
    }

    public static async Task SetValue(ListedElement element, string text, CancellationToken pass)
    {
        var target = (AutomationElement)element.Handle;
        Gate.Check(pass);
        var now = await Away(() =>
        {
            if (target.Current.IsPassword || !target.TryGetCurrentPattern(ValuePattern.Pattern, out var found) || found is not ValuePattern { Current.IsReadOnly: false } value) return null;
            Gate.Check(pass);
            try { target.SetFocus(); } catch (InvalidOperationException) { }
            value.SetValue(text);
            return value.Current.Value;
        }, TimeSpan.FromSeconds(4), pass) ?? throw new ToolException("This field doesn't take a value this way. Click it and use type_text.");
        if (TypedText.Core(now) != TypedText.Core(text)) throw new ToolException($"It now reads \"{ElementInfo.Tidy(now)}\" instead. Click it, select all and use type_text.");
    }
}
