using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;

namespace EdgeWidgets.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string configPath = ConfigStore.DefaultPath;
        LogLevel? cliLogLevel = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--config" && i + 1 < args.Length) configPath = Path.GetFullPath(args[++i]);
            else if (args[i] == "--log-level" && i + 1 < args.Length && LogLevelParser.TryParse(args[++i], out var lvl))
                cliLogLevel = lvl;
        }

        // One manager per config file.
        string mutexName = "EdgeWidgets.Manager." + new ConfigStore(configPath).Scope;
        using var mutex = new Mutex(true, mutexName, out bool first);
        if (!first)
        {
            MessageBox.Show("EdgeWidgets is already running (see the tray icon).", "EdgeWidgets",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ApplicationConfiguration.Initialize();

        // Developer aid: render the dialogs to PNG files and exit.
        int snap = Array.IndexOf(args, "--snapshot-ui");
        if (snap >= 0 && snap + 1 < args.Length)
        {
            string dir = Directory.CreateDirectory(args[snap + 1]).FullName;
            void Shot(Form f, string name)
            {
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-5000, -5000);
                f.Show();
                Application.DoEvents();
                using var bmp = new Bitmap(f.Width, f.Height);
                f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
                bmp.Save(Path.Combine(dir, name + ".png"));
                f.Close();
            }
            var sample = EdgeWidgets.Core.Config.WidgetPreset.All[0].ToDefinition(100, 100, 1.25);
            Shot(new WidgetEditorDialog(new EdgeWidgets.Core.Config.WidgetDefinition(), isNew: true), "add-dialog");
            Shot(new WidgetEditorDialog(sample, isNew: false), "edit-dialog");
            Shot(new EditOverlay(sample, _ => { }, _ => { }, () => { }) { Opacity = 1 }, "edit-overlay");
            return 0;
        }

        string logDir = Path.Combine(Path.GetDirectoryName(configPath)!, "logs");
        using var log = new FileLog(Path.Combine(logDir, "edgewidgets.log"), cliLogLevel ?? LogLevel.Info);

        Application.ThreadException += (_, e) =>
            log.Error("Unhandled UI thread exception (manager kept running)", e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            log.Write(LogLevel.Error, $"Unhandled domain exception (terminating={e.IsTerminating}): {e.ExceptionObject}");
            log.Flush();
        };

        using var app = new TrayApp(configPath, showManager: args.Contains("--settings"), log: log, cliLogLevel: cliLogLevel);
        Application.Run(app);
        return 0;
    }
}
