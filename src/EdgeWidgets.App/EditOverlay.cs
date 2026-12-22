using System.Runtime.InteropServices;
using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Native;
using EdgeWidgets.Core.Windows;

namespace EdgeWidgets.App;

/// <summary>
/// Edit mode handle over one widget: drag inside to move, drag an edge or corner to resize
/// (with magnetic snapping; hold Alt to bypass), or use arrow keys to nudge/resize.
/// The widget follows live; the new rectangle is saved when the drag or nudge ends.
/// Outside edit mode widgets have no handles at all, so stray clicks can't move them.
/// </summary>
internal sealed class EditOverlay : Form
{
    private const int WM_NCHITTEST = 0x84;
    private const int WM_SIZING = 0x0214;
    private const int WM_MOVING = 0x0216;
    private const int WM_ENTERSIZEMOVE = 0x0231;
    private const int HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14,
        HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    private readonly Action<Rectangle> _preview;
    private readonly Action<Rectangle> _commit;
    private readonly Action _done;
    private readonly Func<IReadOnlyList<NativeMethods.RECT>>? _getSiblings;
    private readonly string _name;
    private readonly Button _doneButton;
    private readonly System.Windows.Forms.Timer _nudgeCommitTimer;
    private IReadOnlyList<MonitorSnapshot> _monitors = MonitorLayout.QueryAll();
    private bool _nudgeDirty;

    public string WidgetId { get; }

    /// <summary>Raised before a drag or a nudge changes the widget (for undo).</summary>
    public event Action? ChangeStarting;
    /// <summary>Raised while dragging, with the widget's new rectangle (for alignment guides).</summary>
    public event Action<NativeMethods.RECT>? Dragging;
    /// <summary>Raised when a drag ends.</summary>
    public event Action? DragEnded;
    /// <summary>Ctrl+Z (false) or Ctrl+Y / Ctrl+Shift+Z (true).</summary>
    public event Action<bool>? UndoRedo;

    public EditOverlay(
        WidgetDefinition def,
        Action<Rectangle> preview,
        Action<Rectangle> commit,
        Action done,
        Rectangle? initialBounds = null,
        Func<IReadOnlyList<NativeMethods.RECT>>? getSiblings = null)
    {
        WidgetId = def.Id;
        _name = def.Name;
        _preview = preview;
        _commit = commit;
        _done = done;
        _getSiblings = getSiblings;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = initialBounds ?? new Rectangle(def.X, def.Y, def.Width, def.Height);
        MinimumSize = new Size(LayoutSnapper.MinSizePx, LayoutSnapper.MinSizePx);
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
        _doneButton.Click += (_, _) => Finish();
        Controls.Add(_doneButton);

        _nudgeCommitTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _nudgeCommitTimer.Tick += (_, _) => FlushNudge();

        Move += (_, _) => { _preview(Bounds); Invalidate(); };
        Resize += (_, _) => { _preview(Bounds); PlaceButton(); Invalidate(); };
        ResizeEnd += (_, _) => { _commit(Bounds); DragEnded?.Invoke(); }; // also raised at the end of a move
        PlaceButton();
    }

    private int Edge => (int)(10 * DeviceDpi / 96.0);

    private void PlaceButton() =>
        _doneButton.Location = new Point(ClientSize.Width - _doneButton.Width - Edge - 4, Edge + 4);

    private void FlushNudge()
    {
        _nudgeCommitTimer.Stop();
        if (!_nudgeDirty) return;
        _nudgeDirty = false;
        _commit(Bounds);
    }

    private void Finish()
    {
        FlushNudge();
        _done();
    }

    protected override bool ShowWithoutActivation => false;

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Bounds = e.SuggestedRectangle;
        PlaceButton();
        Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key is Keys.Escape or Keys.Enter)
        {
            Finish();
            return true;
        }
        if (key == Keys.Z && (keyData & Keys.Control) != 0)
        {
            UndoRedo?.Invoke((keyData & Keys.Shift) != 0);
            return true;
        }
        if (key == Keys.Y && (keyData & Keys.Control) != 0)
        {
            UndoRedo?.Invoke(true);
            return true;
        }
        if (key is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
        {
            if (!_nudgeDirty) { FlushNudge(); ChangeStarting?.Invoke(); }
            int step = (keyData & Keys.Shift) != 0 ? 10 : 1;
            bool resize = (keyData & Keys.Control) != 0;
            int dx = key == Keys.Left ? -1 : key == Keys.Right ? 1 : 0;
            int dy = key == Keys.Up ? -1 : key == Keys.Down ? 1 : 0;
            Bounds = resize
                ? new Rectangle(Left, Top,
                    Math.Max(LayoutSnapper.MinSizePx, Width + dx * step),
                    Math.Max(LayoutSnapper.MinSizePx, Height + dy * step))
                : new Rectangle(Left + dx * step, Top + dy * step, Width, Height);
            _nudgeDirty = true;
            _nudgeCommitTimer.Stop();
            _nudgeCommitTimer.Start();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        FlushNudge();
        _nudgeCommitTimer.Dispose();
        base.OnFormClosing(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int b = Math.Max(3, Edge / 2);
        using var pen = new Pen(Color.White, b) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
        g.DrawRectangle(pen, b / 2, b / 2, ClientSize.Width - b, ClientSize.Height - b);
        using var big = new Font("Segoe UI", 14f, FontStyle.Bold);
        using var small = new Font("Segoe UI", 9.5f);
        var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var r = ClientRectangle;
        g.DrawString(_name, big, Brushes.White, new RectangleF(r.X, r.Y, r.Width, r.Height - 44 * DeviceDpi / 96f), fmt);
        g.DrawString($"Drag to move/resize (Alt: no snap) · Arrows to nudge · Ctrl+Z undo\n({Left}, {Top}) · {Width} × {Height}",
            small, Brushes.White, new RectangleF(r.X, r.Y + 46 * DeviceDpi / 96f, r.Width, r.Height), fmt);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_ENTERSIZEMOVE)
        {
            _monitors = MonitorLayout.QueryAll();
            FlushNudge();
            ChangeStarting?.Invoke();
        }
        else if (m.Msg == WM_MOVING && (ModifierKeys & Keys.Alt) == 0)
        {
            var r = Marshal.PtrToStructure<NativeMethods.RECT>(m.LParam);
            var snapped = LayoutSnapper.SnapMove(r, _monitors, _getSiblings?.Invoke() ?? Array.Empty<NativeMethods.RECT>());
            Marshal.StructureToPtr(snapped, m.LParam, false);
            Dragging?.Invoke(snapped);
            m.Result = new IntPtr(1);
            return;
        }
        else if (m.Msg == WM_SIZING && (ModifierKeys & Keys.Alt) == 0)
        {
            var r = Marshal.PtrToStructure<NativeMethods.RECT>(m.LParam);
            var edges = LayoutSnapper.FromWmsz((int)m.WParam.ToInt64());
            var snapped = LayoutSnapper.SnapResize(r, edges, _monitors, _getSiblings?.Invoke() ?? Array.Empty<NativeMethods.RECT>());
            Marshal.StructureToPtr(snapped, m.LParam, false);
            Dragging?.Invoke(snapped);
            m.Result = new IntPtr(1);
            return;
        }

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
