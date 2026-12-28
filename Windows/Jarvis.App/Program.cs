using System.Windows;

namespace Jarvis.App;

internal static class Program
{
    /// `--data <folder>`: where the settings are kept, for tests. Only one Jarvis runs for each folder.
    [STAThread] private static int Main(string[] args)
    {
        int at = Array.IndexOf(args, "--data");
        var data = at >= 0 && at + 1 < args.Length ? Path.GetFullPath(args[at + 1]) : null;
        var name = "Jarvis-" + (data is null ? "" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToLowerInvariant())))[..16]);
        using var only = new Mutex(true, name, out bool isFirst);
        using var call = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-open");
        if (!isFirst) { call.Set(); return 0; }   // the one that runs already opens its bar

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var host = new Host(app, data);
        var waiting = ThreadPool.RegisterWaitForSingleObject(call, (_, _) => app.Dispatcher.BeginInvoke(host.OpenBar), null, Timeout.Infinite, false);
        app.Startup += (_, _) => host.Start(isQuiet: args.Contains(Startup.Quietly));
        app.SessionEnding += (_, _) => host.Dispose();
        int result = app.Run();
        waiting.Unregister(null);
        return result;
    }
}
