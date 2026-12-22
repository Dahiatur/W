using System.Runtime.InteropServices;
using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

/// <summary>
/// General settings, so nothing needs editing in config.json: the peek shortcut (recorded by
/// pressing it), start with Windows, what Quit does, update checks, logging, and backups.
/// </summary>
internal sealed class SettingsDialog : Form
{
    private readonly TrayApp _app;
    private readonly TextBox _hotkey = new() { ReadOnly = true, Width = 200, TabStop = true };
    private readonly Label _hotkeyHint = new() { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(420, 0) };
    private readonly CheckBox _autostart = new() { Text = "Start EdgeWidgets when I sign in to Windows", AutoSize = true };
    private readonly CheckBox _closeOnExit = new() { Text = "Close the widget windows when I quit EdgeWidgets", AutoSize = true };
    private readonly CheckBox _updates = new() { Text = "Check for a new version once a day", AutoSize = true };
    private readonly ComboBox _logLevel = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private string _hotkeyText;

    private static readonly (string Value, string Label)[] LogLevels =
    {
        ("error", "Errors only"), ("warn", "Warnings and errors"), ("info", "Normal (recommended)"), ("debug", "Everything, for troubleshooting"),
    };

    public SettingsDialog(TrayApp app)
    {
        _app = app;
        var cfg = app.Config;
        Text = "EdgeWidgets settings";
        Icon = AppIcon.Create();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Heading(string text)
        {
            var l = new Label { Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 12, 0, 4) };
            grid.Controls.Add(l);
            grid.SetColumnSpan(l, 2);
        }
        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 10, 0) });
            grid.Controls.Add(c);
        }
        void Full(Control c)
        {
            grid.Controls.Add(c);
            grid.SetColumnSpan(c, 2);
        }

        // Peek shortcut
        Heading("Show widgets on top");
        var hotkeyRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var clear = new Button { Text = "No shortcut", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
        var reset = new Button { Text = "Default", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
        hotkeyRow.Controls.AddRange(new Control[] { _hotkey, clear, reset });
        Row("Shortcut", hotkeyRow);
        Full(_hotkeyHint);
        _hotkeyText = Hotkey.TryParse(cfg.PeekHotkey, out var current, out _) ? current.ToString() : "";
        ShowHotkey();
        _hotkey.Enter += (_, _) => { _app.SuspendHotkey(true); _hotkeyHint.Text = "Press the new shortcut now, for example Ctrl+Alt+W."; };
        _hotkey.Leave += (_, _) => { _app.SuspendHotkey(false); ShowHotkey(); };
        _hotkey.KeyDown += OnHotkeyKeyDown;
        _hotkey.PreviewKeyDown += (_, e) => e.IsInputKey = true; // let Tab-free keys such as F-keys reach KeyDown
        clear.Click += (_, _) => { _hotkeyText = ""; ShowHotkey(); };
        reset.Click += (_, _) => { _hotkeyText = new EdgeWidgetsConfig().PeekHotkey; ShowHotkey(); };

        // General
        Heading("General");
        _autostart.Checked = Autostart.IsEnabled;
        _closeOnExit.Checked = cfg.CloseWidgetsOnExit;
        Full(_autostart);
        Full(_closeOnExit);

        // Updates
        Heading("Updates");
        _updates.Checked = cfg.CheckForUpdates;
        var checkNow = new Button { Text = "Check now", AutoSize = true, Margin = new Padding(12, 0, 0, 0) };
        checkNow.Click += async (_, _) => { checkNow.Enabled = false; try { await _app.CheckForUpdatesNow(); } finally { checkNow.Enabled = true; } };
        var updRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        updRow.Controls.AddRange(new Control[] { _updates, checkNow });
        Full(updRow);

        // Troubleshooting
        Heading("Troubleshooting");
        foreach (var (_, label) in LogLevels) _logLevel.Items.Add(label);
        int li = Array.FindIndex(LogLevels, l => l.Value.Equals(cfg.LogLevel?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (li < 0 && "warning".Equals(cfg.LogLevel?.Trim(), StringComparison.OrdinalIgnoreCase)) li = 1;
        _logLevel.SelectedIndex = li < 0 ? 2 : li;
        Row("Log detail", _logLevel);
        if (_app.LogLevelFromCommandLine)
            Full(new Label { Text = "A --log-level option was given when EdgeWidgets started; it wins until the next start.", AutoSize = true, ForeColor = SystemColors.GrayText });
        var tools = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 0), MaximumSize = new Size(520, 0) };
        tools.Controls.Add(Link("Open log folder", _app.OpenLogFolder));
        tools.Controls.Add(Link("Open config file", _app.OpenConfigFile));
        tools.Controls.Add(Link("Back up widgets to a file...", _app.BackUpToFile));
        tools.Controls.Add(Link("Restore from a backup...", _app.RestoreFromFile));
        Full(tools);

        var ok = new Button { Text = "Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        Full(buttons);
        Controls.Add(grid);
        CancelButton = cancel;

        ok.Click += (_, _) =>
        {
            _app.SetAutostart(_autostart.Checked);
            string? warning = _app.ApplySettings(
                _hotkeyText.Length == 0 ? "none" : _hotkeyText,
                _closeOnExit.Checked,
                _updates.Checked,
                LogLevels[Math.Max(0, _logLevel.SelectedIndex)].Value);
            if (warning is not null)
            {
                MessageBox.Show(this, warning, "Shortcut", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _hotkey.Focus();
                return;
            }
            DialogResult = DialogResult.OK;
        };
        FormClosed += (_, _) => _app.SuspendHotkey(false);
        Shown += (_, _) => ActiveControl = ok; // don't start in the shortcut box, or the shortcut is paused at once
    }

    private LinkLabel Link(string text, Action action)
    {
        var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 0, 14, 4) };
        l.LinkClicked += (_, _) => action();
        return l;
    }

    private void ShowHotkey()
    {
        _hotkey.Text = _hotkeyText.Length == 0 ? "(none)" : _hotkeyText;
        _hotkeyHint.Text = "Click the box and press a new shortcut. It shows every widget above other windows until you press it again.";
    }

    [DllImport("user32.dll")] private static extern short GetKeyState(int vKey);
    private static bool WinDown => (GetKeyState(0x5B) & 0x8000) != 0 || (GetKeyState(0x5C) & 0x8000) != 0;

    private void OnHotkeyKeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;
        var key = e.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return; // wait for the real key
        if (key == Keys.Escape) { ActiveControl = null; ShowHotkey(); return; }
        if (key is Keys.Back or Keys.Delete && e.Modifiers == Keys.None) { _hotkeyText = ""; ShowHotkey(); return; }

        uint mods = 0;
        if (e.Control) mods |= Hotkey.MOD_CONTROL;
        if (e.Alt) mods |= Hotkey.MOD_ALT;
        if (e.Shift) mods |= Hotkey.MOD_SHIFT;
        if (WinDown) mods |= Hotkey.MOD_WIN;

        uint vk = key switch
        {
            >= Keys.A and <= Keys.Z => (uint)key,
            >= Keys.D0 and <= Keys.D9 => (uint)key,
            >= Keys.F1 and <= Keys.F24 => (uint)key,
            Keys.Space => 0x20,
            _ => 0,
        };
        if (vk == 0) { _hotkeyHint.Text = "Use a letter, a number, an F-key or Space, with Ctrl, Alt, Shift or Win."; return; }
        if (mods == 0) { _hotkeyHint.Text = "Hold Ctrl, Alt, Shift or Win too, so normal typing isn't taken over."; return; }
        _hotkeyText = new Hotkey(mods, vk).ToString();
        _hotkey.Text = _hotkeyText;
        _hotkeyHint.Text = $"{_hotkeyText} will be used after you click Save.";
    }
}
