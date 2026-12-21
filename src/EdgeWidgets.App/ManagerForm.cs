using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

/// <summary>The settings window: list of widgets with add, edit, remove, on/off and edit layout.</summary>
internal sealed class ManagerForm : Form
{
    private readonly TrayApp _app;
    private readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
        Dock = DockStyle.Fill, CheckBoxes = true,
    };
    private readonly Button _edit, _remove;
    private readonly Label _extStatus = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly CheckBox _autostart = new() { Text = "Start with Windows", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };
    private bool _filling, _shown;

    public ManagerForm(TrayApp app)
    {
        _app = app;
        Text = "EdgeWidgets";
        Icon = AppIcon.Create();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(760, 380);
        MinimumSize = new Size(560, 300);
        Padding = new Padding(10);

        _list.Columns.Add("On", 40);
        _list.Columns.Add("Name", 150);
        _list.Columns.Add("Address", 260);
        _list.Columns.Add("Profile", 90);
        _list.Columns.Add("Status", 190);

        var add = new Button { Text = "Add widget...", AutoSize = true };
        _edit = new Button { Text = "Edit...", AutoSize = true };
        _remove = new Button { Text = "Remove", AutoSize = true };
        var layout = new Button { Text = "Edit layout", AutoSize = true };
        var close = new Button { Text = "Close", AutoSize = true };

        add.Click += (_, _) => _app.AddWidget(this);
        _edit.Click += (_, _) => { if (Selected is { } d) _app.EditWidget(d.Id, this); };
        _remove.Click += (_, _) =>
        {
            if (Selected is not { } d) return;
            if (MessageBox.Show(this, $"Remove the widget \"{d.Name}\"?", "EdgeWidgets", MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question) == DialogResult.OK)
                _app.RemoveWidget(d.Id);
        };
        layout.Click += (_, _) => { _app.SetEditMode(true); };
        close.Click += (_, _) => Close();
        _list.DoubleClick += (_, _) => { if (Selected is { } d) _app.EditWidget(d.Id, this); };
        _list.ItemChecked += (_, e) =>
        {
            // ListView raises ItemChecked again while creating its handle; ignore until shown.
            if (_filling || !_shown || e.Item.Tag is not string id) return;
            _app.SetEnabled(id, e.Item.Checked);
        };
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();

        _autostart.Checked = Autostart.IsEnabled;
        _autostart.CheckedChanged += (_, _) => _app.SetAutostart(_autostart.Checked);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange(new Control[] { add, _edit, _remove, layout, _autostart });
        var closeRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        closeRow.Controls.Add(close);
        var extButton = new Button { Text = "Edge extension...", AutoSize = true };
        extButton.Click += (_, _) => _app.ShowExtensionSetup();
        closeRow.Controls.Add(extButton);
        _extStatus.Margin = new Padding(0, 8, 12, 0);
        closeRow.Controls.Add(_extStatus);

        Controls.Add(_list);
        Controls.Add(buttons);
        Controls.Add(closeRow);
        CancelButton = close;

        _refresh.Tick += (_, _) => RefreshStatus();
        _refresh.Start();
        Fill();
        _extStatus.Text = _app.ExtensionStatus;
    }

    private WidgetDefinition? Selected =>
        _list.SelectedItems.Count == 1 && _list.SelectedItems[0].Tag is string id ? _app.Config.Widgets.FirstOrDefault(w => w.Id == id) : null;

    /// <summary>Rebuilds the list from the config (after add, edit or remove).</summary>
    public void Fill()
    {
        string? keep = Selected?.Id;
        _filling = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var w in _app.Config.Widgets)
        {
            var item = new ListViewItem("") { Tag = w.Id, Checked = w.Enabled };
            item.SubItems.Add(w.Name);
            item.SubItems.Add(w.Url);
            item.SubItems.Add(w.EdgeProfile);
            item.SubItems.Add(_app.StatusOf(w.Id));
            _list.Items.Add(item);
            if (w.Id == keep) item.Selected = true;
        }
        _list.EndUpdate();
        _filling = false;
        UpdateButtons();
    }

    private void RefreshStatus()
    {
        foreach (ListViewItem item in _list.Items)
            if (item.Tag is string id)
            {
                string s = _app.StatusOf(id);
                if (item.SubItems[4].Text != s) item.SubItems[4].Text = s;
            }
        if (_autostart.Checked != Autostart.IsEnabled) _autostart.Checked = Autostart.IsEnabled;
        if (_extStatus.Text != _app.ExtensionStatus) _extStatus.Text = _app.ExtensionStatus;
    }

    private void UpdateButtons() => _edit.Enabled = _remove.Enabled = Selected is not null;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _shown = true;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _refresh.Dispose();
        base.OnFormClosed(e);
    }
}
