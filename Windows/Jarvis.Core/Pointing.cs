using System.Text.RegularExpressions;

namespace Jarvis.Core;

/// Something pointed out on the screen: a shape around it, and what to know about it in a small box beside it. In pixels of the screen.
public sealed partial record PointedOut(ScreenRect Target, string Text)
{
    public enum Shapes { Rect, Circle, Underline, Dot }
    public Guid Id { get; } = Guid.NewGuid();
    public Shapes Shape { get; init; } = Shapes.Rect;
    /// Followed while it moves, and gone once it is.
    public ListedElement? Element { get; init; }

    [GeneratedRegex(@"^(\d{1,2})[.):]?\s+(.+)$", RegexOptions.Singleline)] private static partial Regex Steps();
    /// "2. Name it" shows its number as a badge.
    public (string? Number, string Words) Step => Steps().Match(Text) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value) : (null, Text);
}

/// A rectangle and a place as they are drawn: units of the screen they are on, from its top left corner.
public readonly record struct Area(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public (double X, double Y) Center => (X + Width / 2, Y + Height / 2);
    public Area Grown(double by) => new(X - by, Y - by, Math.Max(0, Width + 2 * by), Math.Max(0, Height + 2 * by));
    public bool Has(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
    public double Overlap(Area o) => Math.Max(0, Math.Min(Right, o.Right) - Math.Max(X, o.X)) * Math.Max(0, Math.Min(Bottom, o.Bottom) - Math.Max(Y, o.Y));
}

/// Where the boxes with the words and the arrows go. Pure geometry, the same as on the Mac.
public static class Pointing
{
    private const double Gap = 54, Margin = 10;
    /// The widest a box gets; an explanation gets more than a few words do.
    public static double WidthFor(string text) => text.Length > 110 ? 330 : 250;

    /// The edge of the drawn shape.
    public static Area Outline(PointedOut.Shapes shape, Area t) => shape switch
    {
        PointedOut.Shapes.Circle => new(t.X - t.Width * 0.2071 - 4, t.Y - t.Height * 0.2071 - 4, t.Width * 1.4142 + 8, t.Height * 1.4142 + 8),   // around the corners too
        PointedOut.Shapes.Underline => new(t.X, t.Bottom + 2, t.Width, 3),
        PointedOut.Shapes.Dot => new(t.Center.X - 8, t.Center.Y - 8, 16, 16),
        _ => t.Grown(5),
    };

    /// A place beside the target: on the side facing the middle of the screen, never off it, and off everything in `taken` if it can be.
    /// Inside, at the top, if the target fills the screen.
    public static Area Place(double width, double height, Area target, Area screen, IReadOnlyList<Area> taken)
    {
        var area = screen.Grown(-Margin);
        Area At(double x, double y) => new(Math.Max(area.X, Math.Min(x, area.Right - width)), Math.Max(area.Y, Math.Min(y, area.Bottom - height)), width, height);
        double right = target.Right + Gap, left = target.X - Gap - width, below = target.Bottom + Gap, above = target.Y - Gap - height;
        double midX = target.Center.X - width / 2, midY = target.Center.Y - height / 2;
        var sides = new (Area Place, double Room)[]
        {
            (At(right, midY), (area.Right - right - width) / area.Width), (At(left, midY), (left - area.X) / area.Width),
            (At(midX, below), (area.Bottom - below - height) / area.Height), (At(midX, above), (above - area.Y) / area.Height),
        }.OrderByDescending(s => s.Room).ToList();
        if (sides[0].Room < 0) return At(midX, target.Y + 14);
        Area[] corners = [At(right, below), At(left, below), At(right, above), At(left, above)];
        // Right beside whatever is in the way, nearest first.
        var detours = taken.SelectMany(t => new[] { At(t.Right + Margin, midY), At(t.X - Margin - width, midY), At(midX, t.Bottom + Margin), At(midX, t.Y - Margin - height) })
            .OrderBy(d => Math.Pow(d.Center.X - target.Center.X, 2) + Math.Pow(d.Center.Y - target.Center.Y, 2));
        double Hidden(Area box) => box.Overlap(target) * 4 + taken.Sum(t => box.Grown(4).Overlap(t));
        return sides.Select(s => s.Place).Concat(corners).Concat(detours).MinBy(Hidden);   // the first of several that are as good
    }

    /// A slightly bent line from the box to the edge of what it is about; null if they are too close for one.
    public static ((double X, double Y) Tail, (double X, double Y) Bend, (double X, double Y) Tip)? Arrow(PointedOut.Shapes shape, Area outline, Area box)
    {
        if (box.Overlap(outline) > 0) return null;
        var start = Nearest(box, outline.Center);
        var tip = Nearest(outline, box.Center);
        if (shape == PointedOut.Shapes.Circle)   // on the oval itself
        {
            double dx = start.X - outline.Center.X, dy = start.Y - outline.Center.Y, reach = Math.Sqrt(Math.Pow(dx / (outline.Width / 2), 2) + Math.Pow(dy / (outline.Height / 2), 2));
            if (reach > 0) tip = (outline.Center.X + dx / reach, outline.Center.Y + dy / reach);
        }
        var tail = Nearest(box, tip);
        double wx = tip.X - tail.X, wy = tip.Y - tail.Y, length = Math.Sqrt(wx * wx + wy * wy);
        if (length <= 24) return null;
        const double clear = 5;
        double ux = wx / length, uy = wy / length, bow = Math.Min(26, length * 0.16) * (wx < 0 ? -1 : 1);   // always bows upwards
        (double X, double Y) from = (tail.X + ux * clear, tail.Y + uy * clear), to = (tip.X - ux * clear, tip.Y - uy * clear);
        return (from, ((from.X + to.X) / 2 + uy * bow, (from.Y + to.Y) / 2 - ux * bow), to);
    }

    /// The point of the rectangle nearest to `p`, but not right at a corner.
    private static (double X, double Y) Nearest(Area r, (double X, double Y) p)
    {
        double x = Math.Min(12, r.Width / 3), y = Math.Min(10, r.Height / 3);
        double inX = Math.Max(r.X + x, Math.Min(p.X, r.Right - x)), inY = Math.Max(r.Y + y, Math.Min(p.Y, r.Bottom - y));
        if (p.Y < r.Y || p.Y > r.Bottom) return (inX, p.Y < r.Y ? r.Y : r.Bottom);
        return (p.X < r.Center.X ? r.X : r.Right, inY);
    }

    /// Long enough to notice and read it, five seconds or more. Chinese, Japanese and Korean say more with each character.
    public static TimeSpan ReadingTime(string text) => TimeSpan.FromSeconds(Math.Max(5, 2 + text.Sum(c => c < 0x1100 ? 1 : 3) / 17.0));
}
