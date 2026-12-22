namespace EdgeWidgets.App;

/// <summary>
/// The bar at the top of the screen in Edit layout: Undo, Redo, Same size, Tidy up, Cancel, Done.
/// </summary>
internal sealed class EditToolbar : Form
{
    private readonly Button _undo, _redo;

    public EditToolbar(Action undo, Action redo, Action sameSize, Action tidy, Action cancel, Action done)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Padding = new Padding(10, 8, 10, 8);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Text = "Edit layout";
        KeyPreview = true;

        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        var title = new Label { Text = "Edit layout", Font = new Font("Segoe UI Semibold", 10f), AutoSize = true, Margin = new Padding(0, 6, 14, 0) };
        Button B(string text, string tip, Action a)
        {
            var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 6, 0), FlatStyle = FlatStyle.System };
            b.Click += (_, _) => a();
            _tips.SetToolTip(b, tip);
            return b;
        }
        _undo = B("Undo", "Undo the last move (Ctrl+Z)", undo);
        _redo = B("Redo", "Redo (Ctrl+Y)", redo);
        var same = B("Same size", "Give every widget the size of the one you clicked last", sameSize);
        var tidyB = B("Tidy up", "Line the widgets up in neat columns from the right edge, keeping their sizes", tidy);
        var cancelB = B("Cancel", "Put every widget back where it was and leave Edit layout", cancel);
        var doneB = B("Done", "Keep the changes and leave Edit layout (Enter or Esc)", done);
        doneB.Font = new Font(Font, FontStyle.Bold);
        row.Controls.AddRange(new Control[] { title, _undo, _redo, same, tidyB, cancelB, doneB });
        Controls.Add(row);
        SetHistory(false, false);
    }

    private readonly ToolTip _tips = new();

    public void SetHistory(bool canUndo, bool canRedo)
    {
        _undo.Enabled = canUndo;
        _redo.Enabled = canRedo;
    }

    /// <summary>Puts the bar at the top centre of the main screen.</summary>
    public void PlaceOn(Rectangle workArea)
    {
        var size = GetPreferredSize(Size.Empty);
        Location = new Point(workArea.Left + (workArea.Width - size.Width) / 2, workArea.Top + 8);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Accent, 2);
        e.Graphics.DrawRectangle(pen, 1, 1, Width - 2, Height - 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// See-through lines across a monitor that show what a moved widget lines up with. Clicks
/// pass through it.
/// </summary>
internal sealed class GuideOverlay : Form
{
    private List<int> _xs = new(), _ys = new();
    private static readonly Color Key = Color.FromArgb(255, 0, 255);

    public GuideOverlay(Rectangle bounds)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = bounds;
        BackColor = Key;
        TransparencyKey = Key;
        DoubleBuffered = true;
    }

    public Rectangle Area => Bounds;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x20 /* WS_EX_TRANSPARENT */ | 0x80000 /* WS_EX_LAYERED */ | 0x80 /* WS_EX_TOOLWINDOW */ | 0x08000000 /* WS_EX_NOACTIVATE */;
            return cp;
        }
    }

    /// <summary>Screen coordinates of the lines to show.</summary>
    public void SetLines(IEnumerable<int> xs, IEnumerable<int> ys)
    {
        var nx = xs.Where(x => x >= Left && x <= Right).ToList();
        var ny = ys.Where(y => y >= Top && y <= Bottom).ToList();
        if (nx.SequenceEqual(_xs) && ny.SequenceEqual(_ys)) return;
        _xs = nx;
        _ys = ny;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var pen = new Pen(Color.FromArgb(0, 200, 255), Math.Max(2, DeviceDpi / 64)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
        foreach (int x in _xs) e.Graphics.DrawLine(pen, x - Left, 0, x - Left, Height);
        foreach (int y in _ys) e.Graphics.DrawLine(pen, 0, y - Top, Width, y - Top);
    }
}
