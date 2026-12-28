using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Jarvis.Core;

namespace Jarvis.App;

/// Shows what Jarvis points out: windows over each screen that clicks go through. They follow what they point at, stay while the mouse rests on their words,
/// and go away once there was time to read them, when the user does what was shown, or with the next request.
internal sealed class Pointer : IDisposable
{
    private sealed class Shown(PointedOut what, long until)
    {
        public PointedOut What = what;
        public long Until = until;
        public Area Box;
        public Layer? Layer;
        public bool IsAsked;
    }

    private readonly List<Shown> all = [];
    private readonly Dictionary<ScreenRect, Layer> layers = [];
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    /// While Jarvis works or reads the answer aloud, nothing has been read yet.
    public Func<bool> IsBusy { get; init; } = () => false;
    /// How an element is now; null if it is gone.
    public Func<ListedElement, Task<ElementInfo?>> Now { get; init; } = e => Task.FromResult<ElementInfo?>(e.Info);
    public int Count => all.Count;

    public Pointer() => timer.Tick += (_, _) => Look();

    private static long Reading(PointedOut p) => Environment.TickCount64 + (long)Pointing.ReadingTime(p.Text).TotalMilliseconds;

    public void Show(PointedOut what)
    {
        all.Add(new(what, Reading(what)));
        Draw();
        timer.Start();
    }

    public void Clear()
    {
        all.Clear();
        Draw();
    }

    /// The user clicked: what was shown there is done. `isOnJarvis`: on one of the boxes, which closes it.
    public void Clicked(ScreenPoint at)
    {
        int before = all.Count;
        all.RemoveAll(s => Contains(s.What.Target, at) || s.Layer is { } l && s.Box.Has(l.X(at.X), l.Y(at.Y)));
        if (all.Count != before) Draw();
    }
    private static bool Contains(ScreenRect r, ScreenPoint p) => p.X >= r.X && p.X < r.Right && p.Y >= r.Y && p.Y < r.Bottom;

    /// The user scrolled: what has nothing to follow would now point at the wrong thing.
    public void Scrolled()
    {
        if (all.RemoveAll(s => s.What.Element is null) > 0) Draw();
    }

    private void Look()
    {
        if (all.Count == 0) { timer.Stop(); return; }
        var mouse = Native.Pointer;
        bool isBusy = IsBusy(), hasChanged = false;
        foreach (var s in all.ToList())
        {
            bool isOn = s.Layer is { } l && s.Box.Grown(8).Has(l.X(mouse.X), l.Y(mouse.Y));
            if (isBusy) s.Until = Reading(s.What);
            else if (isOn) s.Until = Math.Max(s.Until, Environment.TickCount64 + 1500);
            if (Environment.TickCount64 > s.Until) { all.Remove(s); hasChanged = true; continue; }
            if (s.What.Element is not null && !s.IsAsked) _ = Follow(s);
        }
        foreach (var layer in layers.Values) layer.TakesClicks(!isBusy && all.Any(s => s.Layer == layer && s.Box.Has(layer.X(mouse.X), layer.Y(mouse.Y))));
        if (hasChanged) Draw();
    }

    private async Task Follow(Shown s)
    {
        s.IsAsked = true;
        try
        {
            var now = await Now(s.What.Element!);
            if (!all.Contains(s)) return;
            if (now is null || now.Frame.IsEmpty) { all.Remove(s); Draw(); }
            else if (now.Frame != s.What.Target) { s.What = s.What with { Target = now.Frame }; Draw(); }
        }
        catch (Exception e) when (e is ToolException or OperationCanceledException or InvalidOperationException) { if (all.Remove(s)) Draw(); }
        finally { s.IsAsked = false; }
    }

    private void Draw()
    {
        var used = new HashSet<ScreenRect>();
        foreach (var group in all.GroupBy(s => Native.ScreenAt(s.What.Target.Center).Whole).ToList())
        {
            used.Add(group.Key);
            if (!layers.TryGetValue(group.Key, out var layer)) layers[group.Key] = layer = new(group.Key);
            layer.Draw([.. group.Select(s => s.What)], (what, box) => { var s = group.First(g => g.What.Id == what.Id); (s.Box, s.Layer) = (box, layer); });
        }
        foreach (var (screen, layer) in layers.ToList()) if (!used.Contains(screen)) { layers.Remove(screen); layer.Close(); }
    }

    public void Dispose() { timer.Stop(); Clear(); }

    /// A see-through window over a whole screen. Clicks go to what is under it, except on a box the mouse rests on, where they close it.
    internal sealed class Layer : Window
    {
        private const int ExtendedStyle = -20;
        private const nint Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
        private readonly Canvas canvas = new();
        private readonly ScreenRect screen;
        private readonly nint handle;
        private readonly double scale;
        private bool takesClicks;

        public Layer(ScreenRect screen)
        {
            this.screen = screen;
            (WindowStyle, AllowsTransparency, Background, Topmost, ShowInTaskbar, ShowActivated, Focusable, ResizeMode, Title) = (WindowStyle.None, true, null, true, false, false, false, ResizeMode.NoResize, "Jarvis points");
            (WindowStartupLocation, Left, Top, Width, Height) = (WindowStartupLocation.Manual, 0, 0, 10, 10);
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
            Content = canvas;
            handle = new WindowInteropHelper(this).EnsureHandle();
            Native.SetWindowLong(handle, ExtendedStyle, Native.GetWindowLong(handle, ExtendedStyle) | Transparent | ToolWindow | NoActivate);
            App.Look.HideFromCapture(this);
            Show();
            Native.SetWindowPos(handle, -1, screen.X, screen.Y, screen.Width, screen.Height, Native.NoActivate);
            // Moved to another screen first, as only then Windows says how large things are there.
            scale = Math.Max(1, Native.GetDpiForWindow(handle) / 96.0);
        }

        public double X(int x) => (x - screen.X) / scale;
        public double Y(int y) => (y - screen.Y) / scale;

        public void TakesClicks(bool isOn)
        {
            if (takesClicks == isOn) return;
            takesClicks = isOn;
            nint now = Native.GetWindowLong(handle, ExtendedStyle);
            Native.SetWindowLong(handle, ExtendedStyle, isOn ? now & ~Transparent : now | Transparent);
        }

        public void Draw(IReadOnlyList<PointedOut> list, Action<PointedOut, Area> placed)
        {
            canvas.Children.Clear();
            var free = Native.ScreenAt(screen.Center).Work;
            var room = new Area(X(free.X), Y(free.Y), free.Width / scale, free.Height / scale);
            var outlines = list.Select(p => Pointing.Outline(p.Shape, new(X(p.Target.X), Y(p.Target.Y), p.Target.Width / scale, p.Target.Height / scale))).ToList();
            var boxes = new List<Area>();
            for (int i = 0; i < list.Count; i++)
            {
                var (what, outline) = (list[i], outlines[i]);
                var words = Words(what);
                words.Measure(new(Pointing.WidthFor(what.Text), 2000));
                var box = Pointing.Place(Math.Ceiling(words.DesiredSize.Width), Math.Ceiling(words.DesiredSize.Height), outline, room, [.. boxes, .. outlines.Where((_, n) => n != i)]);
                boxes.Add(box);
                Ink(Around(what.Shape, outline));
                if (Pointing.Arrow(what.Shape, outline, box) is { } arrow) Ink(Line(arrow));
                Canvas.SetLeft(words, box.X);
                Canvas.SetTop(words, box.Y);
                canvas.Children.Add(words);
                placed(what, box);
            }
        }

        private static Geometry Around(PointedOut.Shapes shape, Area r)
        {
            var rect = new Rect(r.X, r.Y, r.Width, r.Height);
            double corner = Math.Min(12, r.Height / 3);
            return shape switch
            {
                PointedOut.Shapes.Circle or PointedOut.Shapes.Dot => new EllipseGeometry(rect),
                PointedOut.Shapes.Underline => new LineGeometry(new(r.X, r.Center.Y), new(r.Right, r.Center.Y)),
                _ => new RectangleGeometry(rect, corner, corner),
            };
        }

        private static Geometry Line(((double X, double Y) Tail, (double X, double Y) Bend, (double X, double Y) Tip) a)
        {
            var shape = new StreamGeometry();
            using (var pen = shape.Open())
            {
                var tip = new System.Windows.Point(a.Tip.X, a.Tip.Y);
                pen.BeginFigure(new(a.Tail.X, a.Tail.Y), false, false);
                pen.QuadraticBezierTo(new(a.Bend.X, a.Bend.Y), tip, true, true);
                double angle = Math.Atan2(a.Tip.Y - a.Bend.Y, a.Tip.X - a.Bend.X);
                foreach (int side in new[] { -1, 1 })
                {
                    pen.BeginFigure(new(a.Tip.X - 12 * Math.Cos(angle + side * Math.PI / 5.5), a.Tip.Y - 12 * Math.Sin(angle + side * Math.PI / 5.5)), false, false);
                    pen.LineTo(tip, true, true);
                }
            }
            shape.Freeze();
            return shape;
        }

        /// A coloured line with a light edge, so that it shows on any background.
        private void Ink(Geometry shape)
        {
            foreach (var (brush, thick) in new[] { ((Brush)Brushes.White, 6.0), (App.Look.Coral, 3.0) })
                canvas.Children.Add(new System.Windows.Shapes.Path { Data = shape, Stroke = brush, StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false });
        }

        private static Border Words(PointedOut what)
        {
            var (number, words) = what.Step;
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = App.Look.Ink };
            if (number is not null) text.Inlines.Add(new Bold(new Run(number + "  ") { Foreground = App.Look.Coral }));
            text.Inlines.Add(new Run(words));
            return new Border { Child = text, Background = App.Look.Panel, BorderBrush = App.Look.Edge, BorderThickness = new(1), CornerRadius = new(12), Padding = new(12, 8, 12, 9), ToolTip = "Click to close", MaxWidth = Pointing.WidthFor(what.Text) };
        }
    }
}
