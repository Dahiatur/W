using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

/// <summary>
/// Picks when something happens: between two times, on some days, and (for layouts) when a
/// number of monitors is connected. Used for quiet hours and "use this layout automatically".
/// </summary>
internal sealed class ScheduleDialog : Form
{
    private readonly CheckBox _useTime = new() { Text = "Between", AutoSize = true, Margin = new Padding(0, 6, 6, 0) };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 80 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 80 };
    private readonly CheckBox[] _days = new CheckBox[7];
    private readonly CheckBox _useMonitors = new() { Text = "Only when this many monitors are connected:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) };
    private readonly NumericUpDown _monitors = new() { Minimum = 1, Maximum = 8, Value = 1, Width = 60 };

    public string From { get; private set; } = "";
    public string To { get; private set; } = "";
    public string Days { get; private set; } = "";
    public int Monitors { get; private set; }

    /// <param name="withMonitors">Show the monitor-count option (layouts only).</param>
    public ScheduleDialog(string title, string intro, string from, string to, string days, int monitors, bool withMonitors, int monitorsNow)
    {
        Text = title;
        Icon = AppIcon.Create();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);
        Font = new Font("Segoe UI", 9f);

        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        col.Controls.Add(new Label { Text = intro, AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 10) });

        var timeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        timeRow.Controls.Add(_useTime);
        timeRow.Controls.Add(_from);
        timeRow.Controls.Add(new Label { Text = "and", AutoSize = true, Margin = new Padding(6, 6, 6, 0) });
        timeRow.Controls.Add(_to);
        col.Controls.Add(timeRow);
        col.Controls.Add(new Label
        {
            Text = "An end time before the start time runs past midnight (22:00 and 07:00).",
            AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 2, 0, 10),
        });

        col.Controls.Add(new Label { Text = "On these days (none ticked: every day):", AutoSize = true });
        var dayRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 10) };
        var picked = TimeWindow.ParseDays(days);
        // Monday first, as most calendars show it.
        foreach (int d in new[] { 1, 2, 3, 4, 5, 6, 0 })
        {
            var cb = new CheckBox { Text = TimeWindow.DayNames[d], AutoSize = true, Checked = picked.Contains((DayOfWeek)d), Margin = new Padding(0, 0, 8, 0) };
            _days[d] = cb;
            dayRow.Controls.Add(cb);
        }
        col.Controls.Add(dayRow);

        if (withMonitors)
        {
            var monRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            monRow.Controls.Add(_useMonitors);
            monRow.Controls.Add(_monitors);
            col.Controls.Add(monRow);
            col.Controls.Add(new Label
            {
                Text = $"Connected now: {monitorsNow}. Handy for a laptop layout and a docked layout.",
                AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 2, 0, 10),
            });
            _useMonitors.Checked = monitors > 0;
            _monitors.Value = Math.Clamp(monitors > 0 ? monitors : monitorsNow, 1, 8);
            _monitors.Enabled = _useMonitors.Checked;
            _useMonitors.CheckedChanged += (_, _) => _monitors.Enabled = _useMonitors.Checked;
        }

        var f = TimeWindow.ParseTime(from);
        var t = TimeWindow.ParseTime(to);
        _useTime.Checked = f is not null || t is not null;
        _from.Value = DateTime.Today + (f ?? TimeSpan.FromHours(withMonitors ? 9 : 22));
        _to.Value = DateTime.Today + (t ?? TimeSpan.FromHours(withMonitors ? 17 : 7));
        _from.Enabled = _to.Enabled = _useTime.Checked;
        _useTime.CheckedChanged += (_, _) => _from.Enabled = _to.Enabled = _useTime.Checked;

        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
        var off = new Button { Text = withMonitors ? "Never automatically" : "No quiet hours", AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        off.Click += (_, _) => { From = To = Days = ""; Monitors = 0; DialogResult = DialogResult.OK; };
        ok.Click += (_, _) =>
        {
            From = _useTime.Checked ? _from.Value.ToString("HH:mm") : "";
            To = _useTime.Checked ? _to.Value.ToString("HH:mm") : "";
            Days = TimeWindow.FormatDays(Enumerable.Range(0, 7).Where(d => _days[d].Checked).Select(d => (DayOfWeek)d));
            Monitors = withMonitors && _useMonitors.Checked ? (int)_monitors.Value : 0;
            // Quiet "hours" with only days ticked: those whole days ("00:00" to "00:00" is all day).
            if (!withMonitors && From.Length == 0 && Days.Length > 0) From = To = "00:00";
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(off);
        col.Controls.Add(buttons);
        Controls.Add(col);
        AcceptButton = ok;
        CancelButton = cancel;

    }
}
