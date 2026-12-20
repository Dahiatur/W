using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Windows;

namespace EdgeWidgets.App;

/// <summary>Add or edit one widget: preset, URL, Edge profile, zoom, opacity, corners.</summary>
internal sealed class WidgetEditorDialog : Form
{
    private readonly WidgetDefinition _def;
    private readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _name = new() { Dock = DockStyle.Fill };
    private readonly TextBox _url = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _profile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _title = new() { Dock = DockStyle.Fill, PlaceholderText = "optional, e.g. Calendar" };
    private readonly ComboBox _zoom = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TrackBar _opacity = new() { Minimum = 20, Maximum = 100, TickFrequency = 10, Dock = DockStyle.Fill };
    private readonly Label _opacityValue = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly NumericUpDown _corners = new() { Minimum = 0, Maximum = 64, Width = 80 };
    private readonly CheckBox _enabled = new() { Text = "Show this widget", AutoSize = true };

    /// <summary>The edited copy. Only valid after OK.</summary>
    public WidgetDefinition Result => _def;

    public WidgetEditorDialog(WidgetDefinition def, bool isNew)
    {
        _def = def.Clone();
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
        Row("", _enabled);

        var hint = new Label
        {
            AutoSize = true, MaximumSize = new Size(480, 0), ForeColor = SystemColors.GrayText,
            Text = "Zoom is remembered by Edge per website, so it also changes normal tabs of that site in the same " +
                   "profile. Use a separate Edge profile for widgets if you don't want that. Position and size are set " +
                   "in Edit layout mode.",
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

        ok.Click += (_, _) =>
        {
            if (!Uri.TryCreate(_url.Text.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            {
                MessageBox.Show(this, "Enter a full web address starting with https://", "EdgeWidgets");
                DialogResult = DialogResult.None;
                return;
            }
            _def.Name = string.IsNullOrWhiteSpace(_name.Text) ? u.Host : _name.Text.Trim();
            _def.Url = u.ToString();
            _def.EdgeProfile = ((BrowserProfile)_profile.SelectedItem!).Directory;
            _def.TitleMatch = _title.Text.Trim();
            _def.Zoom = double.Parse(((string)_zoom.SelectedItem!).TrimEnd('%')) / 100.0;
            _def.Opacity = _opacity.Value / 100.0;
            _def.CornerRadius = (int)_corners.Value;
            _def.Enabled = _enabled.Checked;
        };
    }

    private void SelectZoom(double zoom)
    {
        string want = $"{ZoomController.Snap(Math.Clamp(zoom, 0.5, 2.0)) * 100:0}%";
        _zoom.SelectedItem = _zoom.Items.Cast<string>().FirstOrDefault(s => s == want) ?? "100%";
    }

    private void ApplyPreset()
    {
        if (_preset.SelectedItem is not WidgetPreset p) return;
        double scale = DeviceDpi / 96.0;
        _name.Text = p.Name.Split(" (")[0];
        _url.Text = p.Url;
        _title.Text = p.TitleMatch;
        SelectZoom(p.Zoom);
        _def.Width = (int)(p.Width * scale);
        _def.Height = (int)(p.Height * scale);
    }
}
