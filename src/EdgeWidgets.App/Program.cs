using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string configPath = ConfigStore.DefaultPath;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--config" && i + 1 < args.Length) configPath = Path.GetFullPath(args[++i]);

        // One manager per config file.
        string mutexName = "EdgeWidgets.Manager." + configPath.ToLowerInvariant().GetHashCode().ToString("X8");
        using var mutex = new Mutex(true, mutexName, out bool first);
        if (!first)
        {
            MessageBox.Show("EdgeWidgets is already running (see the tray icon).", "EdgeWidgets",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        ApplicationConfiguration.Initialize();
        using var app = new TrayApp(configPath);
        Application.Run(app);
        return 0;
    }
}
