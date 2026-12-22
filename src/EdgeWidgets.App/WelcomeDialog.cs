using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Launching;

namespace EdgeWidgets.App;

/// <summary>
/// The first-run guide: pick the Edge profile you're signed in with and the widgets you want.
/// The widgets are then placed on the screen for you, and the extension guide can follow.
/// </summary>
internal sealed class WelcomeDialog : Form
{
    private readonly ComboBox _profile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly CheckedListBox _widgets = new() { CheckOnClick = true, Width = 300, Height = 220, IntegralHeight = false };
    private readonly CheckBox _autostart = new() { Text = "Start EdgeWidgets when I sign in to Windows", AutoSize = true, Checked = true };
    private readonly CheckBox _extension = new() { Text = "Then show me how to add the extension (recommended)", AutoSize = true, Checked = true };

    public BrowserProfile Profile => (BrowserProfile)_profile.SelectedItem!;
    public IReadOnlyList<WidgetPreset> Picks => _widgets.CheckedItems.Cast<WidgetPreset>().ToList();
    public bool StartWithWindows => _autostart.Checked;
    public bool SetUpExtension => _extension.Checked;

    public WelcomeDialog(IReadOnlyList<BrowserProfile> profiles)
    {
        Text = "Welcome to EdgeWidgets";
        Icon = AppIcon.Create();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        Label L(string text, bool bold = false, int top = 0) => new()
        {
            Text = text, AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(0, top, 0, 4),
            Font = bold ? new Font(Font, FontStyle.Bold) : Font,
        };

        flow.Controls.Add(new Label { Text = "Welcome to EdgeWidgets", AutoSize = true, Font = new Font("Segoe UI", 14f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) });
        flow.Controls.Add(L("EdgeWidgets keeps web apps such as your calendar, tasks and mail on the desktop, as widgets " +
                            "that sit behind your windows. Pick a few to start with; you can add, remove and move them later."));

        flow.Controls.Add(L("1. The Edge profile you're signed in with", true, 12));
        flow.Controls.Add(L("Widgets use this profile's sign-ins, so you won't need to sign in again."));
        foreach (var p in profiles) _profile.Items.Add(p);
        string? last = EdgeProfiles.LastUsed();
        int li = profiles.ToList().FindIndex(p => p.Directory.Equals(last, StringComparison.OrdinalIgnoreCase));
        if (_profile.Items.Count > 0) _profile.SelectedIndex = Math.Max(0, li);
        flow.Controls.Add(_profile);

        flow.Controls.Add(L("2. Widgets to add", true, 12));
        foreach (var p in WidgetPreset.All) _widgets.Items.Add(p, p == WidgetPreset.All[0]);
        flow.Controls.Add(_widgets);
        flow.Controls.Add(L("They're placed along the right side of your screen. To move or resize them, use tray > Edit layout.", false, 4));

        flow.Controls.Add(_autostart);
        _autostart.Margin = new Padding(0, 10, 0, 2);
        flow.Controls.Add(_extension);

        var ok = new Button { Text = "Add widgets", AutoSize = true, DialogResult = DialogResult.OK };
        var skip = new Button { Text = "Skip", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = false, Margin = new Padding(0, 14, 0, 0), Width = 420, Height = 34 };
        buttons.Controls.Add(skip);
        buttons.Controls.Add(ok);
        flow.Controls.Add(buttons);
        Controls.Add(flow);
        AcceptButton = ok;
        CancelButton = skip;

        _widgets.ItemCheck += (_, e) => BeginInvoke(() => ok.Enabled = _widgets.CheckedItems.Count > 0);
    }
}
