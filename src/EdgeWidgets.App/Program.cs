using System.Diagnostics;
using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Native;
using EdgeWidgets.Core.Widgets;
using EdgeWidgets.Core.Windows;

namespace EdgeWidgets.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Edge starts us as the companion extension's native messaging host.
        if (EdgeWidgets.Core.Bridge.BridgeRegistration.IsNativeHostLaunch(args))
            return RunNativeHost();

        string configPath = ConfigStore.DefaultPath;
        LogLevel? cliLogLevel = null;
        bool closeWidgets = false;
        string? installDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--config" && i + 1 < args.Length) configPath = Path.GetFullPath(args[++i]);
            else if (args[i] == "--log-level" && i + 1 < args.Length && LogLevelParser.TryParse(args[++i], out var lvl))
                cliLogLevel = lvl;
            else if (args[i] == "--close-widgets") closeWidgets = true;
            else if (args[i] == "--install-dir" && i + 1 < args.Length) installDir = Path.GetFullPath(args[++i]);
        }

        if (closeWidgets)
            return CloseRunningWidgets(configPath, installDir);

        // One manager per config file.
        string mutexName = "EdgeWidgets.Manager." + new ConfigStore(configPath).Scope;
        using var mutex = new Mutex(true, mutexName, out bool first);
        if (!first)
        {
            // Starting it again (Start menu, desktop shortcut) opens the running manager's window.
            if (EventWaitHandle.TryOpenExisting(TrayApp.ShowSignalName(new ConfigStore(configPath).Scope), out var show))
            {
                AllowSetForegroundWindow(-1); // ASFW_ANY: let the running manager come to the front
                using (show) show.Set();
                return 0;
            }
            MessageBox.Show("EdgeWidgets is already running (see the tray icon).", "EdgeWidgets",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ApplicationConfiguration.Initialize();
        // Light or dark, before any window or menu is created.
        try { Theme.Apply(new ConfigStore(configPath).Load(out _).Theme); } catch (Exception) { Theme.Apply("system"); }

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
            Shot(new WelcomeDialog(EdgeProfiles.Read()), "welcome");
            for (int step = 0; step <= 5; step++)
            {
                var f = new Form { FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.Dpi, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
                f.Controls.Add(ExtensionSetupDialog.PictureFor(step, done: step == 4));
                Shot(f, $"extension-step{step}");
            }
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

        int snapManager = Array.IndexOf(args, "--snapshot-manager");
        using var app = new TrayApp(configPath, showManager: args.Contains("--settings") && snapManager < 0, log: log, cliLogLevel: cliLogLevel);
        if (snapManager >= 0 && snapManager + 1 < args.Length)
        {
            // Developer aid: render every section of the manager to PNG files and exit.
            app.SnapshotManager(Directory.CreateDirectory(args[snapManager + 1]).FullName);
            return 0;
        }
        Application.Run(app);
        return 0;
    }

    private static int RunNativeHost()
    {
        FileLog? log = null;
        try
        {
            string dir = Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "logs");
            Directory.CreateDirectory(dir);
            log = new FileLog(Path.Combine(dir, "bridge-host.log"), LogLevel.Info);
            log.Info($"--- native host started (pid {Environment.ProcessId})");
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();
            new EdgeWidgets.Core.Bridge.NativeHostRelay(stdin, stdout, m => log.Info(m)).Run();
            log.Info("Edge closed the connection; exiting");
            return 0;
        }
        catch (Exception ex)
        {
            log?.Error("native host failed", ex);
            return 1;
        }
    }

    private static int CloseRunningWidgets(string configPath, string? installDir)
    {
        if (!string.IsNullOrWhiteSpace(installDir))
        {
            string normDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir)) + Path.DirectorySeparatorChar;
            int myPid = Environment.ProcessId;
            foreach (var p in Process.GetProcessesByName("EdgeWidgets"))
            {
                try
                {
                    if (p.Id == myPid) continue;
                    string? path = p.MainModule?.FileName;
                    if (path is not null && !path.StartsWith(normDir, StringComparison.OrdinalIgnoreCase))
                        return 0; // A different installation (or dev build) is running; leave it alone.
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        string scope = new ConfigStore(configPath).Scope;
        uint msg = NativeMethods.RegisterWindowMessage("EdgeWidgets.ShutdownClose." + scope);
        if (msg != 0)
            NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);

        string mutexName = "EdgeWidgets.Manager." + scope;
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            if (Mutex.TryOpenExisting(mutexName, out var existing))
            {
                existing.Dispose();
                Thread.Sleep(100);
            }
            else
            {
                break;
            }
        }

        var finder = new WindowFinder(new EdgeLauncher().ProcessNames);
        foreach (var w in finder.Enumerate())
        {
            if (WidgetMarker.Read(w.Handle, scope) is not null)
            {
                WidgetMarker.Unmark(w.Handle);
                NativeMethods.PostMessage(w.Handle, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
        }
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
