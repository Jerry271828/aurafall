namespace Jarvis.Core;

/// Screen pixels, from the top left of the main screen. Screens to the left of it or above it have negative ones.
public readonly record struct ScreenPoint(int X, int Y);

public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public ScreenPoint Center => new(X + Width / 2, Y + Height / 2);

    public bool Contains(ScreenPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public ScreenRect Intersect(ScreenRect other)
    {
        int left = Math.Max(X, other.X), top = Math.Max(Y, other.Y);
        return new(left, top, Math.Max(0, Math.Min(Right, other.Right) - left), Math.Max(0, Math.Min(Bottom, other.Bottom) - top));
    }

    public ScreenRect Inflate(int by) => new(X - by, Y - by, Width + 2 * by, Height + 2 * by);
}

/// Between the picture Claude sees and the screen it shows.
public sealed record ScreenMapping(ScreenRect Screen, int Width, int Height)
{
    /// About a third fewer image tokens than with 1280; the text of windows stays readable.
    public const int MaxWidth = 1024, MaxHeight = 1024;

    public static ScreenMapping For(ScreenRect screen)
    {
        double scale = Math.Min(1, Math.Min((double)MaxWidth / screen.Width, (double)MaxHeight / screen.Height));
        return new(screen, Math.Max(1, (int)Math.Round(screen.Width * scale)), Math.Max(1, (int)Math.Round(screen.Height * scale)));
    }

    /// The middle of that picture pixel. What lies outside the picture is a mistake, not a click at its edge.
    public ScreenPoint ToScreen(double x, double y)
    {
        if (!(x >= 0 && y >= 0 && x <= Width && y <= Height))
            throw new ToolException($"{x:0},{y:0} is outside the screenshot, which is {Width}x{Height}.");
        double Along(double at, int picture, int start, int size) => start + Math.Min((at + 0.5) * size / picture, size - 1);
        // Down, not toward zero: screens left of or above the main one have negative coordinates.
        return new((int)Math.Floor(Along(x, Width, Screen.X, Screen.Width)), (int)Math.Floor(Along(y, Height, Screen.Y, Screen.Height)));
    }

    /// From the middle of the screen pixel, as ToScreen goes to the middle of the picture pixel: so each leads back to the other.
    public (int X, int Y) ToPicture(ScreenPoint p) =>
        ((int)Math.Floor((p.X - Screen.X + 0.5) * Width / Screen.Width), (int)Math.Floor((p.Y - Screen.Y + 0.5) * Height / Screen.Height));
}
