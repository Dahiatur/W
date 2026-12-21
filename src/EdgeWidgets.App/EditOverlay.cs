using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

/// <summary>
/// Edit mode handle over one widget: drag inside to move, drag an edge or corner to resize.
/// The widget follows live; the new rectangle is saved when the drag ends. Outside edit mode
/// widgets have no handles at all, so stray clicks can't move them.
/// </summary>
internal sealed class EditOverlay : Form
{
    private const int WM_NCHITTEST = 0x84;
    private const int HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14,
        HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    private readonly Action<Rectangle> _preview;
    private readonly Action<Rectangle> _commit;
    private readonly Action _done;
    private readonly string _name;
    private readonly Button _doneButton;

    public string WidgetId { get; }

    public EditOverlay(WidgetDefinition def, Action<Rectangle> preview, Action<Rectangle> commit, Action done, Rectangle? initialBounds = null)
    {
        WidgetId = def.Id;
        _name = def.Name;
        _preview = preview;
        _commit = commit;
        _done = done;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = initialBounds ?? new Rectangle(def.X, def.Y, def.Width, def.Height);
        MinimumSize = new Size(120, 120);
        BackColor = Color.FromArgb(0, 90, 170);
        Opacity = 0.45;
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "Edit " + def.Name;

        _doneButton = new Button
        {
            Text = "Done", AutoSize = true, BackColor = Color.White, FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold), Cursor = Cursors.Hand,
        };
        _doneButton.Click += (_, _) => _done();
        Controls.Add(_doneButton);

        KeyDown += (_, e) => { if (e.KeyCode is Keys.Escape or Keys.Enter) _done(); };
        Move += (_, _) => _preview(Bounds);
        Resize += (_, _) => { _preview(Bounds); PlaceButton(); Invalidate(); };
        ResizeEnd += (_, _) => _commit(Bounds); // also raised at the end of a move
        PlaceButton();
    }

    private int Edge => (int)(10 * DeviceDpi / 96.0);

    private void PlaceButton() =>
        _doneButton.Location = new Point(ClientSize.Width - _doneButton.Width - Edge - 4, Edge + 4);

    protected override bool ShowWithoutActivation => false;

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Bounds = e.SuggestedRectangle;
        PlaceButton();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int b = Math.Max(3, Edge / 2);
        using var pen = new Pen(Color.White, b) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
        g.DrawRectangle(pen, b / 2, b / 2, ClientSize.Width - b, ClientSize.Height - b);
        using var big = new Font("Segoe UI", 14f, FontStyle.Bold);
        using var small = new Font("Segoe UI", 10f);
        var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var r = ClientRectangle;
        g.DrawString(_name, big, Brushes.White, new RectangleF(r.X, r.Y, r.Width, r.Height - 40 * DeviceDpi / 96f), fmt);
        g.DrawString($"Drag to move, drag edges to resize\n{Width} x {Height}", small, Brushes.White,
            new RectangleF(r.X, r.Y + 50 * DeviceDpi / 96f, r.Width, r.Height), fmt);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WM_NCHITTEST || (int)m.Result != 1 /* HTCLIENT */) return;

        long lp = m.LParam.ToInt64();
        var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
        if (_doneButton.Bounds.Contains(p)) return;
        int e = Edge, w = ClientSize.Width, h = ClientSize.Height;
        bool left = p.X < e, right = p.X >= w - e, top = p.Y < e, bottom = p.Y >= h - e;
        m.Result = (IntPtr)((left, right, top, bottom) switch
        {
            (true, _, true, _) => HTTOPLEFT,
            (_, true, true, _) => HTTOPRIGHT,
            (true, _, _, true) => HTBOTTOMLEFT,
            (_, true, _, true) => HTBOTTOMRIGHT,
            (true, _, _, _) => HTLEFT,
            (_, true, _, _) => HTRIGHT,
            (_, _, true, _) => HTTOP,
            (_, _, _, true) => HTBOTTOM,
            _ => HTCAPTION,
        });
    }
}
