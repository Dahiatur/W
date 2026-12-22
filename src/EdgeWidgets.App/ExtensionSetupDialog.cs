using System.Diagnostics;
using EdgeWidgets.Core.Bridge;
using EdgeWidgets.Core.Launching;

namespace EdgeWidgets.App;

/// <summary>
/// Explains how to load the companion extension (unpacked, once per Edge profile used by
/// widgets) and shows whether it is connected. Loading it is a manual step in Edge: an app
/// can't install an unpacked extension for the user.
/// </summary>
internal sealed class ExtensionSetupDialog : Form
{
    private static ExtensionSetupDialog? _open;
    private readonly CompanionBridge _bridge;
    private readonly Label _status = new() { AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 1000 };

    public static void ShowFor(CompanionBridge bridge)
    {
        if (_open is { IsDisposed: false }) { _open.Activate(); return; }
        _open = new ExtensionSetupDialog(bridge);
        _open.Show();
    }

    private ExtensionSetupDialog(CompanionBridge bridge)
    {
        _bridge = bridge;
        Text = "EdgeWidgets companion extension";
        Icon = AppIcon.Create();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);
        Font = new Font("Segoe UI", 9f);

        string? folder = BridgeRegistration.FindExtensionFolder(AppContext.BaseDirectory);

        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        Label Para(string text) => new()
        {
            Text = text, AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 10),
        };

        flow.Controls.Add(_status);
        flow.Controls.Add(Para(
            "The extension lets EdgeWidgets zoom, style and refresh widgets in the background, without changing " +
            "your normal tabs or taking focus. It only acts on widget windows and doesn't read page content."));
        flow.Controls.Add(Para(
            "To add it (once for each Edge profile your widgets use):\n" +
            "1. Click \"Open Edge extensions\" below.\n" +
            "2. Turn on \"Developer mode\" (bottom left of that page).\n" +
            "3. Click \"Load unpacked\" and choose the folder below (\"Copy folder path\" puts it on the clipboard).\n\n" +
            "Edge may remind you that a developer-mode extension is on; that's expected for extensions that aren't " +
            "from the store. To remove it later, click Remove on the same page."));

        var path = new TextBox
        {
            Text = folder ?? "(extension folder not found next to EdgeWidgets.exe; reinstall EdgeWidgets)",
            ReadOnly = true, Width = 520, Margin = new Padding(0, 0, 0, 10),
        };
        flow.Controls.Add(path);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var copy = new Button { Text = "Copy folder path", AutoSize = true, Enabled = folder is not null };
        copy.Click += (_, _) => Clipboard.SetText(folder!);
        var open = new Button { Text = "Open Edge extensions", AutoSize = true };
        open.Click += (_, _) => OpenExtensionsPage();
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        close.Click += (_, _) => Close();
        buttons.Controls.Add(copy);
        buttons.Controls.Add(open);
        buttons.Controls.Add(close);
        flow.Controls.Add(buttons);
        Controls.Add(flow);
        CancelButton = close;

        _poll.Tick += (_, _) => UpdateStatus();
        _poll.Start();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_bridge.OutdatedVersion is { } old)
        {
            _status.Text = $"Edge is running an older copy ({old}). Open Edge extensions and click Reload on EdgeWidgets companion.";
            _status.ForeColor = Color.DarkOrange;
        }
        else if (_bridge.IsConnected)
        {
            _status.Text = $"Connected. {_bridge.LinkedCount} widget(s) linked.";
            _status.ForeColor = Color.ForestGreen;
        }
        else
        {
            _status.Text = "Not connected yet.";
            _status.ForeColor = Color.DarkOrange;
        }
    }

    private static void OpenExtensionsPage()
    {
        try
        {
            string? edge = new EdgeLauncher().ExecutablePath;
            if (edge is null) throw new InvalidOperationException("Microsoft Edge was not found.");
            Process.Start(new ProcessStartInfo(edge, "edge://extensions/") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't open Edge: " + ex.Message + "\n\nOpen edge://extensions in Edge yourself.",
                "EdgeWidgets");
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _poll.Dispose();
        _open = null;
        base.OnFormClosed(e);
    }
}
