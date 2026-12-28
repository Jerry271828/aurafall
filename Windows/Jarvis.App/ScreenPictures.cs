using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Jarvis.Core;

namespace Jarvis.App;

internal static class ScreenPictures
{
    private static readonly ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);

    /// The screen as the user sees it, without Jarvis's own windows (see `Look.HideFromCapture`) and with password apps blacked out.
    /// `secrets` lists where those are; it is asked before and after, as one could open in between.
    public static Picture Take(ScreenRect screen, Func<IReadOnlyList<ScreenRect>> secrets, long quality = 75)
    {
        var mapping = ScreenMapping.For(screen);
        var before = secrets();
        using var whole = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(whole))
        {
            try { g.CopyFromScreen(screen.X, screen.Y, 0, 0, whole.Size, CopyPixelOperation.SourceCopy); }
            catch (System.ComponentModel.Win32Exception) { throw new ToolException("The screen can't be seen at the moment. Perhaps the PC is locked."); }
            foreach (var (x, y, width, height) in before.Concat(secrets())) g.FillRectangle(Brushes.Black, x - screen.X, y - screen.Y, width, height);
        }
        bool hid = before.Concat(secrets()).Any(r => !r.Intersect(screen).IsEmpty);
        using var small = new Bitmap(mapping.Width, mapping.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            (g.InterpolationMode, g.PixelOffsetMode, g.CompositingMode) = (InterpolationMode.HighQualityBicubic, PixelOffsetMode.HighQuality, CompositingMode.SourceCopy);
            g.DrawImage(whole, new Rectangle(0, 0, small.Width, small.Height), 0, 0, whole.Width, whole.Height, GraphicsUnit.Pixel);
        }
        using var file = new MemoryStream();
        using var options = new EncoderParameters(1) { Param = [new EncoderParameter(Encoder.Quality, quality)] };
        small.Save(file, jpeg, options);
        return new(file.ToArray(), mapping, hid);
    }
}
