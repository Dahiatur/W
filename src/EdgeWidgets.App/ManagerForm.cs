using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

/// <summary>The widget manager: list of widgets with add, edit, duplicate, reorder, remove (with undo), on/off and edit layout.</summary>
internal sealed class ManagerForm : Form
{
    private readonly TrayApp _app;
    private readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
        Dock = DockStyle.Fill, CheckBoxes = true,
    };
    private readonly Button _edit, _remove, _duplicate, _up, _down, _undo;
    private readonly Label _extStatus = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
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
        ClientSize = new Size(860, 400);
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
        _duplicate = new Button { Text = "Duplicate", AutoSize = true };
        _up = new Button { Text = "Move up", AutoSize = true };
        _down = new Button { Text = "Move down", AutoSize = true };
        _undo = new Button { Text = "Undo remove", AutoSize = true };
        var settings = new Button { Text = "Settings...", AutoSize = true };
        var layout = new Button { Text = "Edit layout", AutoSize = true };
        var close = new Button { Text = "Close", AutoSize = true };

        add.Click += (_, _) => _app.AddWidget(this);
        _edit.Click += (_, _) => { if (Selected is { } d) _app.EditWidget(d.Id, this); };
        _remove.Click += (_, _) =>
        {
            if (Selected is not { } d) return;
            _app.RemoveWidget(d.Id); // no question: Undo remove brings it back
        };
        layout.Click += (_, _) => { _app.SetEditMode(true); };
        _duplicate.Click += (_, _) => { if (Selected is { } d && _app.DuplicateWidget(d.Id) is { } newId) SelectId(newId); };
        _up.Click += (_, _) => { if (Selected is { } d) _app.MoveWidget(d.Id, -1); };
        _down.Click += (_, _) => { if (Selected is { } d) _app.MoveWidget(d.Id, +1); };
        _undo.Click += (_, _) => _app.UndoRemove();
        settings.Click += (_, _) => _app.ShowSettings(this);
        close.Click += (_, _) => Close();
        _list.DoubleClick += (_, _) => { if (Selected is { } d) _app.EditWidget(d.Id, this); };
        _list.ItemChecked += (_, e) =>
        {
            // ListView raises ItemChecked again while creating its handle; ignore until shown.
            if (_filling || !_shown || e.Item.Tag is not string id) return;
            _app.SetEnabled(id, e.Item.Checked);
        };
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();


        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange(new Control[] { add, _edit, _duplicate, _remove, _undo, _up, _down, layout });
        var closeRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        closeRow.Controls.Add(close);
        closeRow.Controls.Add(settings);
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
        if (_extStatus.Text != _app.ExtensionStatus) _extStatus.Text = _app.ExtensionStatus;
    }

    private void UpdateButtons()
    {
        var sel = Selected;
        _edit.Enabled = _remove.Enabled = _duplicate.Enabled = sel is not null;
        int i = sel is null ? -1 : _app.Config.Widgets.IndexOf(sel);
        _up.Enabled = i > 0;
        _down.Enabled = i >= 0 && i < _app.Config.Widgets.Count - 1;
        _undo.Visible = _app.LastRemovedName is not null;
        if (_app.LastRemovedName is { } n) _undo.Text = $"Undo remove of \"{n}\"";
    }

    private void SelectId(string id)
    {
        foreach (ListViewItem item in _list.Items)
            item.Selected = item.Tag is string t && t == id;
        if (_list.SelectedItems.Count == 1) _list.SelectedItems[0].EnsureVisible();
    }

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
