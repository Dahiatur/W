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
        string mutexName = "EdgeWidgets.Manager." + new ConfigStore(configPath).Scope;
        using var mutex = new Mutex(true, mutexName, out bool first);
        if (!first)
        {
            MessageBox.Show("EdgeWidgets is already running (see the tray icon).", "EdgeWidgets",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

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

        using var app = new TrayApp(configPath, showManager: args.Contains("--settings"));
        Application.Run(app);
        return 0;
    }
}
