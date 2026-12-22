using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Windows;

namespace EdgeWidgets.App;

/// <summary>Add or edit one widget: preset, URL, Edge profile, zoom, opacity, corners.</summary>
internal sealed class WidgetEditorDialog : Form
{
    private readonly WidgetDefinition _def;
    private readonly bool _isNew;
    private MonitorSnapshot _selectedMonitor;
    private readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _name = new() { Dock = DockStyle.Fill };
    private readonly TextBox _url = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _profile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _monitor = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _title = new() { Dock = DockStyle.Fill, PlaceholderText = "optional, e.g. Calendar" };
    private readonly ComboBox _zoom = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TrackBar _opacity = new() { Minimum = 20, Maximum = 100, TickFrequency = 10, Dock = DockStyle.Fill };
    private readonly Label _opacityValue = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly NumericUpDown _corners = new() { Minimum = 0, Maximum = 64, Width = 80 };
    private readonly CheckBox _enabled = new() { Text = "Show this widget", AutoSize = true };
    private readonly NumericUpDown _refresh = new() { Minimum = 0, Maximum = 1440, Width = 80 };
    private readonly NumericUpDown _home = new() { Minimum = 0, Maximum = 1440, Width = 80 };
    private readonly ComboBox _look = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly TextBox _part = new() { Dock = DockStyle.Fill, PlaceholderText = "the whole page (pick a part from the widget's menu)" };
    private static readonly (string Value, string Label)[] LookChoices =
        { ("", "Site's own"), ("auto", "Follow Windows"), ("dark", "Dark"), ("light", "Light") };
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 250 };

    /// <summary>
    /// For an existing widget: raised (shortly after a change) with the look being edited, so
    /// zoom, opacity, corners and CSS can be shown on the real widget before Save.
    /// </summary>
    public event Action<WidgetDefinition>? PreviewChanged;
    private readonly TextBox _css = new()
    {
        Dock = DockStyle.Fill, Multiline = true, Height = 72, ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 9f), AcceptsReturn = true,
        PlaceholderText = "optional, e.g.  header { display: none !important; }",
    };

    private sealed record MonitorItem(MonitorSnapshot Snapshot, int Index)
    {
        public override string ToString() => Snapshot.DisplayLabel(Index);
    }

    /// <summary>The edited copy. Only valid after OK.</summary>
    public WidgetDefinition Result => _def;

    /// <summary>The monitor selected in the dialog.</summary>
    public MonitorSnapshot SelectedMonitor => _selectedMonitor;

    public WidgetEditorDialog(WidgetDefinition def, bool isNew, IReadOnlyList<MonitorSnapshot>? monitors = null, string? initialMonitorDevice = null)
    {
        _def = def.Clone();
        _isNew = isNew;
        Text = isNew ? "Add widget" : $"Edit widget: {def.Name}";
        Icon = AppIcon.Create();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Font = new Font("Segoe UI", 9f);

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            c.Margin = new Padding(0, 3, 0, 3);
            grid.Controls.Add(c);
        }

        _preset.Items.Add("Custom");
        foreach (var p in WidgetPreset.All) _preset.Items.Add(p);
        _preset.SelectedIndex = 0;
        _preset.SelectedIndexChanged += (_, _) => ApplyPreset();
        if (isNew) Row("Start from", _preset);

        Row("Name", _name);
        Row("Web address", _url);

        var profiles = EdgeProfiles.Read();
        foreach (var p in profiles) _profile.Items.Add(p);
        _profile.SelectedItem = profiles.FirstOrDefault(p => p.Directory.Equals(_def.EdgeProfile, StringComparison.OrdinalIgnoreCase))
                                ?? profiles[0];
        Row("Edge profile", _profile);

        var mons = monitors ?? MonitorLayout.QueryAll();
        string? wantedMon = !string.IsNullOrWhiteSpace(_def.Monitor) ? _def.Monitor : initialMonitorDevice;
        for (int i = 0; i < mons.Count; i++)
            _monitor.Items.Add(new MonitorItem(mons[i], i));
        var initialItem = _monitor.Items.Cast<MonitorItem>()
            .FirstOrDefault(m => wantedMon is not null && m.Snapshot.DeviceName.Equals(wantedMon, StringComparison.OrdinalIgnoreCase))
            ?? _monitor.Items.Cast<MonitorItem>().FirstOrDefault(m => m.Snapshot.IsPrimary)
            ?? (MonitorItem)_monitor.Items[0]!;
        _monitor.SelectedItem = initialItem;
        _selectedMonitor = initialItem.Snapshot;
        if (_def.MonitorDpi <= 0) _def.MonitorDpi = _selectedMonitor.Dpi;
        _monitor.SelectedIndexChanged += (_, _) => OnMonitorChanged();
        Row("Monitor", _monitor);

        Row("Window title contains", _title);

        foreach (var s in ZoomController.Steps.Where(s => s is >= 0.5 and <= 2.0)) _zoom.Items.Add($"{s * 100:0}%");
        Row("Page zoom", _zoom);

        var opacityRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        _opacity.Width = 260;
        opacityRow.Controls.Add(_opacity);
        opacityRow.Controls.Add(_opacityValue);
        _opacity.ValueChanged += (_, _) => _opacityValue.Text = $"{_opacity.Value}%";
        Row("Opacity", opacityRow);
        Row("Corner radius", _corners);
        var refreshRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        refreshRow.Controls.Add(_refresh);
        refreshRow.Controls.Add(new Label { Text = "minutes (0 = never)", AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
        Row("Refresh every", refreshRow);
        var homeRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        homeRow.Controls.Add(_home);
        homeRow.Controls.Add(new Label { Text = "idle minutes on another page (0 = never)", AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
        Row("Go back to its page", homeRow);
        foreach (var (_, label) in LookChoices) _look.Items.Add(label);
        Row("Light or dark", _look);
        Row("Show only", _part);
        Row("Custom CSS", _css);
        var compact = new LinkLabel { Text = "Use the compact style for this site", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        compact.LinkClicked += (_, _) =>
        {
            var p = WidgetPreset.ForUrl(_url.Text.Trim());
            if (p is null || p.Css.Length == 0)
            {
                MessageBox.Show(this, "There's no ready-made compact style for this site yet. You can write your own CSS above.",
                    "Compact style", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _css.Text = p.Css.Replace("\n", "\r\n");
        };
        Row("", compact);
        Row("", _enabled);

        var hint = new Label
        {
            AutoSize = true, MaximumSize = new Size(480, 0), ForeColor = Theme.Muted,
            Text = (isNew ? "" : "Zoom, opacity, corners and CSS show on the widget as you change them; Cancel puts them back. ") +
                   "Auto refresh, going back to its page and custom CSS need the EdgeWidgets companion extension (Extension in the manager). " +
                   "With it, zoom applies to this widget only. Without it, Edge remembers zoom per website, so it also " +
                   "changes normal tabs of that site. Position and size are set in Edit layout mode.",
        };
        grid.Controls.Add(hint);
        grid.SetColumnSpan(hint, 2);

        var ok = new Button { Text = isNew ? "Add" : "Save", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);
        Controls.Add(grid);
        AcceptButton = ok;
        CancelButton = cancel;

        _name.Text = _def.Name;
        _url.Text = _def.Url;
        _title.Text = _def.TitleMatch;
        SelectZoom(_def.Zoom);
        _opacity.Value = (int)Math.Clamp(Math.Round(_def.Opacity * 100), 20, 100);
        _opacityValue.Text = $"{_opacity.Value}%";
        _corners.Value = Math.Clamp(_def.CornerRadius, 0, 64);
        _enabled.Checked = _def.Enabled;
        _refresh.Value = Math.Clamp(_def.RefreshMinutes, 0, 1440);
        _home.Value = Math.Clamp(_def.HomeAfterMinutes, 0, 1440);
        int li = Array.FindIndex(LookChoices, l => l.Value == _def.Look);
        _look.SelectedIndex = li < 0 ? 0 : li;
        _part.Text = _def.FocusSelector;

        if (!isNew)
        {
            _previewTimer.Tick += (_, _) =>
            {
                _previewTimer.Stop();
                PreviewChanged?.Invoke(CurrentLook());
            };
            void Changed() { _previewTimer.Stop(); _previewTimer.Start(); }
            _zoom.SelectedIndexChanged += (_, _) => Changed();
            _opacity.ValueChanged += (_, _) => Changed();
            _corners.ValueChanged += (_, _) => Changed();
            _css.TextChanged += (_, _) => Changed();
            _look.SelectedIndexChanged += (_, _) => Changed();
            _part.TextChanged += (_, _) => Changed();
        }
        _css.Text = _def.Css.Replace("\r\n", "\n").Replace("\n", "\r\n");

        // Tidy the address when leaving the box, and fill in a name if none was typed yet.
        string autoName = _def.Name;
        _url.Leave += (_, _) =>
        {
            if (!WidgetAddress.TryNormalize(_url.Text, out var typed)) return;
            _url.Text = typed.ToString();
            if (string.IsNullOrWhiteSpace(_name.Text) || (isNew && (_name.Text == autoName || _name.Text == "Widget")))
            {
                autoName = WidgetAddress.SuggestName(typed);
                _name.Text = autoName;
            }
        };

        ok.Click += (_, _) =>
        {
            if (!WidgetAddress.TryNormalize(_url.Text, out var u))
            {
                MessageBox.Show(this, "Enter a web address, such as calendar.google.com", "EdgeWidgets");
                DialogResult = DialogResult.None;
                return;
            }
            _def.Name = string.IsNullOrWhiteSpace(_name.Text) ? WidgetAddress.SuggestName(u) : _name.Text.Trim();
            _def.Url = u.ToString();
            _def.EdgeProfile = ((BrowserProfile)_profile.SelectedItem!).Directory;
            _def.Monitor = _selectedMonitor.DeviceName;
            _def.MonitorDpi = _selectedMonitor.Dpi;
            _def.TitleMatch = _title.Text.Trim();
            _def.Zoom = double.Parse(((string)_zoom.SelectedItem!).TrimEnd('%')) / 100.0;
            _def.Opacity = _opacity.Value / 100.0;
            _def.CornerRadius = (int)_corners.Value;
            _def.Enabled = _enabled.Checked;
            _def.RefreshMinutes = (int)_refresh.Value;
            _def.HomeAfterMinutes = (int)_home.Value;
            _def.Look = LookChoices[Math.Max(0, _look.SelectedIndex)].Value;
            string part = _part.Text.Trim();
            if (part.Length > 0 && !WidgetFocus.IsSafeSelector(part))
            {
                MessageBox.Show(this, "\"Show only\" must be a CSS selector, without { } ; < or @.", "EdgeWidgets");
                DialogResult = DialogResult.None;
                return;
            }
            if (part != _def.FocusSelector) _def.FocusBackground = "";
            _def.FocusSelector = part;
            _def.Css = _css.Text.Replace("\r\n", "\n").Trim();
        };
    }

    /// <summary>The saved widget with the look as it is in the dialog now.</summary>
    private WidgetDefinition CurrentLook()
    {
        var d = _def.Clone();
        if (_zoom.SelectedItem is string z) d.Zoom = double.Parse(z.TrimEnd('%')) / 100.0;
        d.Opacity = _opacity.Value / 100.0;
        d.CornerRadius = (int)_corners.Value;
        d.Css = _css.Text.Replace("\r\n", "\n").Trim();
        d.Look = LookChoices[Math.Max(0, _look.SelectedIndex)].Value;
        string part = _part.Text.Trim();
        d.FocusSelector = WidgetFocus.IsSafeSelector(part) ? part : "";
        return d;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _previewTimer.Dispose();
        base.Dispose(disposing);
    }

    private void SelectZoom(double zoom)
    {
        string want = $"{ZoomController.Snap(Math.Clamp(zoom, 0.5, 2.0)) * 100:0}%";
        _zoom.SelectedItem = _zoom.Items.Cast<string>().FirstOrDefault(s => s == want) ?? "100%";
    }

    private void OnMonitorChanged()
    {
        if (_monitor.SelectedItem is not MonitorItem next || next.Snapshot == _selectedMonitor) return;
        var prev = _selectedMonitor;
        var cur = next.Snapshot;
        double ratio = prev.Dpi > 0 ? (double)cur.Dpi / prev.Dpi : 1.0;
        var wa = cur.WorkingArea;
        _def.Width = Math.Clamp((int)Math.Round(_def.Width * ratio), 120, Math.Max(120, wa.Width));
        _def.Height = Math.Clamp((int)Math.Round(_def.Height * ratio), 120, Math.Max(120, wa.Height));

        if (!_isNew)
        {
            int dx = _def.X - prev.WorkingArea.Left;
            int dy = _def.Y - prev.WorkingArea.Top;
            _def.X = Math.Clamp(wa.Left + dx, wa.Left, Math.Max(wa.Left, wa.Right - _def.Width));
            _def.Y = Math.Clamp(wa.Top + dy, wa.Top, Math.Max(wa.Top, wa.Bottom - _def.Height));
        }

        _selectedMonitor = cur;
        _def.Monitor = cur.DeviceName;
        _def.MonitorDpi = cur.Dpi;
    }

    private void ApplyPreset()
    {
        if (_preset.SelectedItem is not WidgetPreset p) return;
        double scale = _selectedMonitor.Scale;
        _name.Text = p.Name.Split(" (")[0];
        _url.Text = p.Url;
        _title.Text = p.TitleMatch;
        SelectZoom(p.Zoom);
        _css.Text = p.Css.Replace("\n", "\r\n");
        _def.Width = (int)Math.Round(p.Width * scale);
        _def.Height = (int)Math.Round(p.Height * scale);
        _def.Monitor = _selectedMonitor.DeviceName;
        _def.MonitorDpi = _selectedMonitor.Dpi;
    }
}
