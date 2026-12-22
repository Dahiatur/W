using System.Drawing.Drawing2D;
using EdgeWidgets.Core.Widgets;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.App;

/// <summary>
/// A small round button that appears in a widget's top-right corner while the mouse is over the
/// widget. It opens a menu (Refresh, Go back to its page, Edit, Hide). It never moves or resizes
/// the widget, so widgets stay locked on the normal desktop.
/// </summary>
internal sealed class HoverButton : Form
{
    private readonly TrayApp _app;
    private readonly ContextMenuStrip _menu = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 150 };
    private readonly Func<IEnumerable<WidgetHost>> _hosts;
    private readonly Func<bool> _enabled;
    private string? _widgetId;
    private IntPtr _widgetHwnd;
    private DateTime _lastOver;
    private bool _menuOpen, _hot;

    public HoverButton(TrayApp app, Func<IEnumerable<WidgetHost>> hosts, Func<bool> enabled)
    {
        _app = app;
        _hosts = hosts;
        _enabled = enabled;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(32, 32, 32);
        Cursor = Cursors.Hand;
        Text = "Widget menu";
        AccessibleName = "Widget menu";
        _menu.Opening += (_, _) => _menuOpen = true;
        _menu.Closed += (_, _) => { _menuOpen = false; _lastOver = DateTime.UtcNow; };
        _tick.Tick += (_, _) => Track();
        _tick.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80 /* WS_EX_TOOLWINDOW */ | 0x08000000 /* WS_EX_NOACTIVATE */;
            return cp;
        }
    }

    private void Track()
    {
        if (_menuOpen) return;
        if (!_enabled() || _app.InEditMode) { HideButton(); return; }
        GetCursorPos(out var pt);
        IntPtr under = WindowFromPoint(pt);
        IntPtr root = under == IntPtr.Zero ? IntPtr.Zero : GetAncestor(under, GA_ROOT);
        if (Visible && root == Handle) { _lastOver = DateTime.UtcNow; return; }

        var host = _hosts().FirstOrDefault(h => h.State == WidgetState.Running && h.Hwnd == root);
        if (host is null)
        {
            // Linger a moment so the mouse can travel from the page to the button.
            if (Visible && DateTime.UtcNow - _lastOver > TimeSpan.FromMilliseconds(700)) HideButton();
            return;
        }
        _lastOver = DateTime.UtcNow;
        ShowOn(host);
    }

    private void ShowOn(WidgetHost host)
    {
        var r = host.EffectiveTargetRect;
        uint dpi = GetDpiForWindow(host.Hwnd);
        double k = dpi > 0 ? dpi / 96.0 : 1;
        int size = (int)Math.Round(26 * k), pad = (int)Math.Round(8 * k);
        var bounds = new Rectangle(r.Right - size - pad, r.Top + pad, size, size);
        if (_widgetId != host.Definition.Id || Bounds != bounds)
        {
            Bounds = bounds;
            using var path = new GraphicsPath();
            path.AddEllipse(0, 0, size, size);
            Region = new Region(path);
        }
        _widgetId = host.Definition.Id;
        _widgetHwnd = host.Hwnd;
        if (!Visible) Show();
        // Sit just above the widget in the window order, not above windows that cover it.
        IntPtr above = GetWindow(host.Hwnd, 3 /* GW_HWNDPREV */);
        if (above != Handle)
            SetWindowPos(Handle, above == IntPtr.Zero ? IntPtr.Zero /* HWND_TOP */ : above, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void HideButton()
    {
        if (Visible) Hide();
        _widgetId = null;
        _hot = false;
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_widgetId is not { } id) return;
        var def = _app.Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null) return;
        _menu.Items.Clear();
        _menu.Items.Add(new ToolStripMenuItem(def.Name + (def.Stack.Length > 0 ? $"  ({def.Stack})" : "")) { Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Refresh", null, (_, _) => _app.RefreshWidget(id));
        _app.AddWidgetActions(_menu.Items, id);
        _menu.Items.Add("Edit widget...", null, (_, _) => _app.EditWidget(id, null));
        _menu.Items.Add("Hide", null, (_, _) => _app.SetEnabled(id, false));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Edit layout", null, (_, _) => _app.SetEditMode(true));
        _menu.Items.Add("Manage widgets...", null, (_, _) => _app.ShowManager(MainWindow.WidgetsPage));
        _menu.Show(this, new Point(0, Height));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(_hot ? Color.FromArgb(0, 95, 184) : Color.FromArgb(40, 40, 40));
        float d = Width / 9f;
        using var b = new SolidBrush(Color.White);
        for (int i = -1; i <= 1; i++)
            g.FillEllipse(b, Width / 2f + i * d * 2.2f - d / 2, Height / 2f - d / 2, d, d);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
