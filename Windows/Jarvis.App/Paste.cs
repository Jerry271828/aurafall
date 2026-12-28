using System.Runtime.InteropServices;
using System.Windows;
using Jarvis.Core;

namespace Jarvis.App;

/// Puts a text into the app in front all at once, by way of the clipboard. Only for when typing went wrong.
internal static class Paste
{
    private static readonly KeyCombo keys = KeyCombo.Parse("ctrl+v");

    /// Called on the thread of the bar. False: the user has something in the clipboard that couldn't be put back, such as a picture, so it is left alone.
    public static async Task<bool> Text(string text, CancellationToken pass)
    {
        string? before;
        // The text is meant for the window in front now, and for no other.
        nint window = Native.GetForegroundWindow();
        try
        {
            var there = Clipboard.GetDataObject();
            bool isEmpty = there is null || there.GetFormats(false).Length == 0, isText = !isEmpty && Clipboard.ContainsText() && !Clipboard.ContainsImage() && !Clipboard.ContainsFileDropList();
            if (!isEmpty && !isText) return false;
            before = isEmpty ? null : Clipboard.GetText();
            // Formatted text would lose its looks.
            if (isText && (Clipboard.ContainsText(TextDataFormat.Rtf) || Clipboard.ContainsText(TextDataFormat.Html))) return false;
            await Hands.FreeKeys(pass);
            Gate.Check(pass);
            Put(text);
        }
        catch (COMException) { return false; }   // another app is using it
        try
        {
            if (Native.GetForegroundWindow() != window) return false;
            Hands.Press(keys, pass);
            // The app fetches it when it gets to the keys, not before.
            await Task.Delay(700, pass);
        }
        finally
        {
            try { if (before is null) Clipboard.Clear(); else Put(before); } catch (COMException) { }
        }
        return true;
    }

    /// Neither goes into Windows' clipboard history or to the user's other PCs.
    private static void Put(string text)
    {
        var data = new DataObject();
        data.SetText(text.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        foreach (var name in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" }) data.SetData(name, new MemoryStream(new byte[4]));
        Clipboard.SetDataObject(data, copy: true);
    }
}
