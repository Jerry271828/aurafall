using Microsoft.Win32;

namespace Jarvis.App;

/// Starting with Windows: a line in the user's own part of the registry, which the installer's uninstaller removes too.
internal static class Startup
{
    private const string Place = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Jarvis";
    public const string Quietly = "--quiet";

    public static void Set(bool isOn)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Place);
        if (isOn && Environment.ProcessPath is { } program) key.SetValue(Name, $"\"{program}\" {Quietly}");
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
