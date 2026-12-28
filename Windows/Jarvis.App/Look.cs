using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jarvis.App;

/// Colours and small parts of Jarvis's own windows.
internal static class Look
{
    /// With a high-contrast theme the user's own colours count, not Jarvis's. Read at start: a change shows after Jarvis is started again.
    /// Otherwise the bar is dark in light and dark mode alike, like the Mac's, and its colours are chosen for that.
    public static readonly bool IsHighContrast = SystemParameters.HighContrast;
    public static readonly Brush Coral = IsHighContrast ? SystemColors.HighlightBrush : Brush(0xFF, 0x8A, 0x5C), Peach = IsHighContrast ? SystemColors.HotTrackBrush : Brush(0xFF, 0xC2, 0xA1);
    public static readonly Brush Panel = IsHighContrast ? SystemColors.WindowBrush : Brush(0x1C, 0x1B, 0x1F, 0xF5), Field = IsHighContrast ? SystemColors.WindowBrush : Brush(0xFF, 0xFF, 0xFF, 0x14),
        Edge = IsHighContrast ? SystemColors.WindowTextBrush : Brush(0xFF, 0xFF, 0xFF, 0x24), Over = IsHighContrast ? SystemColors.HighlightBrush : Brush(0xFF, 0xFF, 0xFF, 0x2E);
    public static readonly Brush Ink = IsHighContrast ? SystemColors.WindowTextBrush : Brush(0xF6, 0xF4, 0xF2), Quiet = IsHighContrast ? SystemColors.GrayTextBrush : Brush(0xB9, 0xB4, 0xB0),
        Dark = IsHighContrast ? SystemColors.HighlightTextBrush : Brush(0x24, 0x12, 0x0A);

    public static Brush Brush(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public static readonly ImageSource Logo = Picture("Logo.png"), Icon = Picture("Jarvis.ico");
    private static BitmapImage Picture(string name)
    {
        var image = new BitmapImage(new Uri($"pack://application:,,,/Jarvis;component/{name}"));
        image.Freeze();
        return image;
    }

    public static Button Button(string text, Action onClick, bool isMain = false)
    {
        var box = new FrameworkElementFactory(typeof(Border), "box");
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        box.SetValue(Border.PaddingProperty, new Thickness(14, 6, 14, 7));
        box.SetValue(Border.BackgroundProperty, isMain ? Coral : Field);
        box.SetValue(Border.BorderBrushProperty, IsHighContrast ? Edge : Brushes.Transparent);   // in high contrast a button needs its edge
        box.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        box.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = box };
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, isMain ? Peach : Over, "box"));
        var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, Ink, "box"));
        template.Triggers.Add(over);
        template.Triggers.Add(focused);
        var button = new Button { Content = text, Template = template, Foreground = isMain ? Dark : Ink, FontSize = 13, FontWeight = isMain ? FontWeights.SemiBold : FontWeights.Normal, Cursor = System.Windows.Input.Cursors.Hand, FocusVisualStyle = null };
        button.Click += (_, _) => onClick();
        return button;
    }

    /// Jarvis's own windows are never in the pictures Claude gets. Returns whether Windows does that.
    public static bool HideFromCapture(Window window) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(window).EnsureHandle(), Native.ExcludeFromCapture);
}
