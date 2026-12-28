using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jarvis.App;

/// Colours and small parts of Jarvis's own windows.
internal static class Look
{
    public static readonly Brush Coral = Brush(0xFF, 0x8A, 0x5C), Peach = Brush(0xFF, 0xC2, 0xA1);
    public static readonly Brush Panel = Brush(0x1C, 0x1B, 0x1F, 0xF5), Field = Brush(0xFF, 0xFF, 0xFF, 0x14), Edge = Brush(0xFF, 0xFF, 0xFF, 0x24), Over = Brush(0xFF, 0xFF, 0xFF, 0x2E);
    public static readonly Brush Ink = Brush(0xF6, 0xF4, 0xF2), Quiet = Brush(0xB9, 0xB4, 0xB0), Dark = Brush(0x24, 0x12, 0x0A);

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
        box.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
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
