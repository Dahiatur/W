using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using EdgeWidgets.Core.Bridge;
using EdgeWidgets.Core.Launching;

namespace EdgeWidgets.App;

/// <summary>
/// A step-by-step guide for adding the companion extension that ships with the app (an unpacked
/// folder, once per Edge profile that widgets use), with a drawing for each step and a live
/// connection check at the end. Loading an unpacked extension is a manual step in Edge: an app
/// can't do it for the person.
/// </summary>
internal sealed class ExtensionSetupDialog : Form
{
    private static ExtensionSetupDialog? _open;
    private readonly CompanionBridge _bridge;
    private readonly string? _folder;
    private readonly IReadOnlyList<BrowserProfile> _profiles;
    private readonly ComboBox _profile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Label _stepCount = new() { AutoSize = true, ForeColor = Theme.Muted };
    private readonly Label _title = new() { AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) };
    private readonly Label _body = new() { AutoSize = true, MaximumSize = new Size(340, 0), Margin = new Padding(0, 0, 0, 10) };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(340, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
    private readonly FlowLayoutPanel _extra = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
    private readonly Picture _picture = new();
    private readonly Button _back = new() { Text = "< Back", AutoSize = true };
    private readonly Button _next = new() { Text = "Next >", AutoSize = true };
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 1000 };
    private int _step;
    private bool _wasConnected;

    private const int StepIntro = 0, StepOpen = 1, StepDevMode = 2, StepLoad = 3, StepCheck = 4, StepReload = 5;

    /// <summary>True while the guide is on screen.</summary>
    public static bool IsOpen => _open is { IsDisposed: false };

    public static void ShowFor(CompanionBridge bridge)
    {
        if (_open is { IsDisposed: false }) { _open.Activate(); return; }
        _open = new ExtensionSetupDialog(bridge);
        _open.Show();
    }

    private ExtensionSetupDialog(CompanionBridge bridge)
    {
        _bridge = bridge;
        _folder = BridgeRegistration.FindExtensionFolder(AppContext.BaseDirectory);
        _profiles = EdgeProfiles.Read();
        Text = "Set up the EdgeWidgets extension";
        Icon = AppIcon.Create();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);
        Font = new Font("Segoe UI", 9f);

        foreach (var p in _profiles) _profile.Items.Add(p);
        var status = _bridge.ProfileStatus();
        string wanted = status.FirstOrDefault(s => !s.Connected).Profile ?? status.FirstOrDefault().Profile ?? "Default";
        int idx = _profiles.ToList().FindIndex(p => p.Directory.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        _profile.SelectedIndex = Math.Max(0, idx);
        _profile.SelectedIndexChanged += (_, _) => { _wasConnected = SelectedConnected(); UpdateStatus(); };

        var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(16, 0, 0, 0) };
        text.Controls.AddRange(new Control[] { _stepCount, _title, _body, _extra, _status });

        var top = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        top.Controls.Add(_picture);
        top.Controls.Add(text);

        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        close.Click += (_, _) => Close();
        _back.Click += (_, _) => Go(_step == StepReload ? StepIntro : _step - 1);
        _next.Click += (_, _) => { if (_step == StepCheck || _step == StepReload) Close(); else Go(_step + 1); };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        buttons.Controls.AddRange(new Control[] { close, _next, _back });

        var outer = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        outer.Controls.Add(top);
        outer.Controls.Add(buttons);
        Controls.Add(outer);
        CancelButton = close;
        AcceptButton = _next;

        _poll.Tick += (_, _) => UpdateStatus();
        _poll.Start();
        _wasConnected = SelectedConnected();
        Go(_bridge.OutdatedVersion is not null ? StepReload : StepIntro);
    }

    private BrowserProfile SelectedProfile => (BrowserProfile)_profile.SelectedItem!;

    private bool SelectedConnected() =>
        _bridge.ProfileStatus().Any(s => s.Connected && s.Profile.Equals(SelectedProfile.Directory, StringComparison.OrdinalIgnoreCase));

    private void Go(int step)
    {
        _step = step;
        _extra.Controls.Clear();
        _back.Visible = step is > StepIntro and <= StepCheck or StepReload;
        _next.Text = step is StepCheck or StepReload ? "Done" : step == StepIntro ? "Start >" : "Next >";
        _stepCount.Text = step is >= StepOpen and <= StepCheck ? $"Step {step} of 4" : "";
        _picture.Step = step;
        string name = SelectedProfile.Name;

        switch (step)
        {
            case StepIntro:
                _title.Text = "Add the EdgeWidgets extension";
                _body.Text =
                    "The extension comes with EdgeWidgets. It lets widgets zoom, use compact styles and refresh in the " +
                    "background, without changing your normal tabs. It only acts on widget windows and never reads " +
                    "what's on the page.\n\nIt takes about a minute, once for each Edge profile your widgets use.";
                _extra.Controls.Add(new Label { Text = "Edge profile to set up", AutoSize = true });
                _extra.Controls.Add(_profile);
                _extra.Controls.Add(ProfileList());
                break;
            case StepOpen:
                _title.Text = "Open Edge's extensions page";
                _body.Text = $"Click the button. Edge opens edge://extensions in the \"{name}\" profile.";
                _extra.Controls.Add(ActionButton("Open Edge extensions", OpenExtensionsPage));
                break;
            case StepDevMode:
                _title.Text = "Turn on Developer mode";
                _body.Text =
                    "On the left side of the extensions page, turn on \"Developer mode\". If the side panel is hidden, " +
                    "widen the window or click the menu button at the top left.\n\nEdge may later remind you that a " +
                    "developer-mode extension is on. That's expected for extensions that aren't from the store.";
                break;
            case StepLoad:
                CopyFolder();
                _title.Text = "Load the extension folder";
                _body.Text =
                    "Click \"Load unpacked\" at the top of the page. In the folder window, click the address bar, press " +
                    "Ctrl+V to paste, press Enter, then click \"Select Folder\".\n\nThe folder's address is already copied:";
                _extra.Controls.Add(new TextBox { Text = _folder ?? "(not found: reinstall EdgeWidgets)", ReadOnly = true, Width = 340 });
                _extra.Controls.Add(ActionButton("Copy again", CopyFolder));
                break;
            case StepCheck:
                _title.Text = "Checking the connection";
                _body.Text = "EdgeWidgets is waiting to hear from the extension. This usually takes a few seconds.";
                break;
            case StepReload:
                _title.Text = "Reload the extension";
                _body.Text =
                    "Edge is still running an older copy of the extension. On edge://extensions, find " +
                    "\"EdgeWidgets companion\" and click Reload (the round arrow).";
                _extra.Controls.Add(ActionButton("Open Edge extensions", OpenExtensionsPage));
                break;
        }
        UpdateStatus();
    }

    private Control ProfileList()
    {
        var status = _bridge.ProfileStatus();
        if (status.Count == 0) return new Label { AutoSize = true, ForeColor = Theme.Muted, Text = "No widgets are shown yet." };
        var lines = status.Select(s =>
        {
            string n = _profiles.FirstOrDefault(p => p.Directory.Equals(s.Profile, StringComparison.OrdinalIgnoreCase))?.Name ?? s.Profile;
            return (s.Connected ? "\u2713 " : "\u2022 ") + n + (s.Connected ? ": working" : ": not set up yet");
        });
        return new Label { AutoSize = true, Margin = new Padding(0, 8, 0, 0), Text = "Profiles your widgets use:\n" + string.Join("\n", lines) };
    }

    private Button ActionButton(string text, Action action)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        b.Click += (_, _) => action();
        return b;
    }

    private void CopyFolder()
    {
        if (_folder is null) return;
        try { Clipboard.SetText(_folder); } catch (ExternalException) { /* clipboard busy; the box still shows it */ }
    }

    private void UpdateStatus()
    {
        bool connected = SelectedConnected();
        if (_step == StepReload)
        {
            bool fixedNow = _bridge.OutdatedVersion is null && _bridge.IsConnected;
            Show(fixedNow ? "\u2713 Reloaded. The extension is up to date." : "Waiting for the Reload...", fixedNow);
            if (fixedNow) _picture.Done = true;
            return;
        }
        if (_step != StepCheck)
        {
            _status.Text = connected ? "\u2713 Already working in this profile." : "";
            _status.ForeColor = Theme.Good;
            return;
        }
        if (connected || (!_wasConnected && _bridge.IsConnected && _bridge.ProfileStatus().Count == 0))
        {
            Show($"\u2713 Connected. {_bridge.LinkedCount} widget(s) linked. You can close this window.", true);
            _picture.Done = true;
        }
        else if (_bridge.OutdatedVersion is not null) Go(StepReload);
        else
        {
            Show("Not connected yet. Check that \"EdgeWidgets companion\" is on in edge://extensions. " +
                 "If its card says \"native messaging host not found\", quit EdgeWidgets from the tray and start it again.", false);
            _picture.Done = false;
        }
    }

    private void Show(string text, bool ok)
    {
        _status.Text = text;
        _status.ForeColor = ok ? Theme.Good : Theme.Warn;
    }

    private void OpenExtensionsPage()
    {
        try
        {
            string? edge = new EdgeLauncher().ExecutablePath;
            if (edge is null) throw new InvalidOperationException("Microsoft Edge was not found.");
            var psi = new ProcessStartInfo(edge) { UseShellExecute = false };
            psi.ArgumentList.Add($"--profile-directory={SelectedProfile.Directory}");
            psi.ArgumentList.Add("edge://extensions/");
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Couldn't open Edge: " + ex.Message + "\n\nOpen edge://extensions in Edge yourself.", "EdgeWidgets");
        }
    }

    /// <summary>For --snapshot-ui: the drawing of one step.</summary>
    internal static Control PictureFor(int step, bool done) => new Picture { Step = step, Done = done };

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _poll.Dispose();
        _open = null;
        base.OnFormClosed(e);
    }

    /// <summary>Simple drawings of the Edge extensions page, one per step, with the spot to click marked.</summary>
    private sealed class Picture : Control
    {
        private int _step;
        private bool _done;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int Step { get => _step; set { _step = value; Invalidate(); } }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Done { get => _done; set { if (_done != value) { _done = value; Invalidate(); } } }

        public Picture()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Size = new Size(300, 230);
            Margin = Padding.Empty;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(243, 243, 243));
            g.ScaleTransform(Width / 300f, Height / 230f); // drawn on a 300x230 grid, scaled to the control
            using var font = new Font("Segoe UI", 10f, GraphicsUnit.Pixel);
            using var bold = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var dialogPen = new Pen(Color.Gray);
            using var line = new Pen(Color.FromArgb(200, 200, 200));
            using var accent = new Pen(Color.FromArgb(0, 103, 192), 2.5f);
            using var text = new SolidBrush(Color.FromArgb(40, 40, 40));
            using var grey = new SolidBrush(Color.FromArgb(225, 225, 225));
            using var blue = new SolidBrush(Color.FromArgb(0, 103, 192));
            using var white = new SolidBrush(Color.White);

            if (_step == StepIntro || _step == StepCheck)
            {
                // Widget window and Edge, joined by the extension.
                g.FillRectangle(white, 20, 50, 110, 130); g.DrawRectangle(line, 20, 50, 110, 130);
                g.DrawString("Widget", bold, text, 30, 58);
                for (int i = 0; i < 5; i++) g.FillRectangle(grey, 30, 85 + i * 17, 90 - i * 8, 9);
                g.FillRectangle(white, 170, 50, 110, 130); g.DrawRectangle(line, 170, 50, 110, 130);
                g.DrawString("EdgeWidgets", bold, text, 180, 58);
                g.DrawString("app", font, text, 180, 74);
                var c = _step == StepCheck && _done ? Theme.Good : Color.FromArgb(0, 103, 192);
                using var link = new Pen(c, 3) { DashStyle = _step == StepCheck && !_done ? DashStyle.Dash : DashStyle.Solid };
                g.DrawLine(link, 130, 115, 170, 115);
                using var cb = new SolidBrush(c);
                g.FillEllipse(cb, 138, 103, 24, 24);
                g.DrawString(_step == StepCheck && _done ? "\u2713" : "\u2194", bold, white, 143, 108);
                g.DrawString("extension", font, text, 125, 132);
                return;
            }

            // A browser window showing edge://extensions.
            g.FillRectangle(white, 10, 10, 280, 210); g.DrawRectangle(line, 10, 10, 280, 210);
            g.FillRectangle(grey, 10, 10, 280, 22);
            g.FillRectangle(white, 40, 14, 200, 14);
            g.DrawString("edge://extensions", font, text, 44, 14);
            g.DrawLine(line, 100, 32, 100, 220);
            g.DrawString("Extensions", bold, text, 16, 40);
            for (int i = 0; i < 3; i++) g.FillRectangle(grey, 16, 62 + i * 14, 60, 7);

            // Developer mode switch at the bottom of the side panel.
            g.DrawString("Developer mode", font, text, 14, 182);
            bool devOn = _step >= StepLoad;
            g.FillEllipse(devOn ? blue : grey, 16, 198, 26, 12);
            g.FillEllipse(white, devOn ? 31 : 17, 199, 10, 10);
            if (_step == StepDevMode) g.DrawEllipse(accent, 6, 176, 90, 40);

            // Load unpacked button appears with Developer mode.
            if (devOn)
            {
                g.FillRectangle(grey, 108, 40, 72, 16);
                g.DrawString("Load unpacked", font, text, 110, 41);
                if (_step == StepLoad) g.DrawEllipse(accent, 102, 34, 84, 28);
            }

            // Extension cards.
            for (int i = 0; i < 2; i++)
            {
                int y = 70 + i * 62;
                g.DrawRectangle(line, 108, y, 174, 54);
                bool ours = _step == StepReload && i == 0 || _step == StepLoad && i == 0;
                g.DrawString(ours ? "EdgeWidgets companion" : "", font, text, 114, y + 4);
                if (!ours) g.FillRectangle(grey, 114, y + 8, 90, 7);
                g.FillRectangle(grey, 114, y + 22, 140, 6);
                if (ours && _step == StepReload)
                {
                    g.DrawString("\u21bb", bold, text, 236, y + 34);
                    g.DrawEllipse(accent, 228, y + 28, 26, 24);
                }
            }

            if (_step == StepOpen) g.DrawRectangle(accent, 38, 12, 204, 18);

            // Folder picker over the page for the Load step.
            if (_step == StepLoad)
            {
                g.FillRectangle(white, 120, 120, 165, 95); g.DrawRectangle(dialogPen, 120, 120, 165, 95);
                g.DrawString("Select the extension folder", font, text, 124, 122);
                g.DrawRectangle(line, 126, 140, 152, 14);
                g.DrawString("Ctrl+V, Enter", font, blue, 130, 140);
                g.DrawRectangle(accent, 124, 138, 156, 18);
                g.FillRectangle(blue, 206, 192, 72, 16);
                g.DrawString("Select Folder", font, white, 210, 193);
            }
        }
    }
}
