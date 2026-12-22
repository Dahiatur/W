using EdgeWidgets.Core.Updates;

namespace EdgeWidgets.App;

/// <summary>
/// Offers a new version. Update downloads the matching installer, checks its SHA-256 against
/// the one GitHub published, and returns its path; the caller runs it and quits.
/// </summary>
internal sealed class UpdateDialog : Form
{
    private readonly ProgressBar _bar = new() { Width = 380, Visible = false, Maximum = 1000 };
    private readonly Label _state = new() { AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText };
    private readonly Button _update = new() { Text = "Update now", AutoSize = true };
    private readonly CancellationTokenSource _cts = new();

    public string? DownloadedInstaller { get; private set; }
    public bool OpenReleasePage { get; private set; }

    public UpdateDialog(AvailableUpdate u, Version current, ReleaseInstaller? installer)
    {
        Text = "EdgeWidgets update";
        Icon = AppIcon.Create();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        flow.Controls.Add(new Label { Text = $"EdgeWidgets {u.Version} is available", AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) });
        flow.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(380, 0), Margin = new Padding(0, 0, 0, 10),
            Text = $"You have {current}. Update now downloads the new version, checks it, and installs it. " +
                   "EdgeWidgets restarts by itself; your widgets and settings are kept and stay on the screen.",
        });
        var notes = new LinkLabel { Text = "What's new (release page)", AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        notes.LinkClicked += (_, _) => { OpenReleasePage = true; DialogResult = DialogResult.Cancel; };
        flow.Controls.Add(notes);
        flow.Controls.Add(_bar);
        flow.Controls.Add(_state);

        var later = new Button { Text = "Later", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = false, Width = 380, Height = 34, Margin = new Padding(0, 12, 0, 0) };
        buttons.Controls.Add(later);
        buttons.Controls.Add(_update);
        flow.Controls.Add(buttons);
        Controls.Add(flow);
        AcceptButton = _update;
        CancelButton = later;

        if (installer is null)
        {
            _update.Enabled = false;
            _state.Text = "This release has no installer for your kind of install. Use the release page instead.";
        }
        _update.Click += async (_, _) => await DownloadAsync(installer!);
        FormClosing += (_, _) => _cts.Cancel();
    }

    private async Task DownloadAsync(ReleaseInstaller installer)
    {
        _update.Enabled = false;
        _bar.Visible = true;
        _state.Text = $"Downloading {installer.Name}...";
        var progress = new Progress<double>(p => _bar.Value = (int)Math.Clamp(p * 1000, 0, 1000));
        string folder = Path.Combine(Path.GetTempPath(), "EdgeWidgets-update");
        try
        {
            DownloadedInstaller = await new UpdateDownloader().DownloadAsync(installer, folder, progress, _cts.Token);
            _state.Text = "Checked. Installing...";
            DialogResult = DialogResult.OK;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _bar.Visible = false;
            _update.Enabled = true;
            _state.ForeColor = Color.DarkOrange;
            _state.Text = "The update didn't download: " + ex.Message + " You can try again, or use the release page.";
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cts.Dispose();
        base.Dispose(disposing);
    }
}
