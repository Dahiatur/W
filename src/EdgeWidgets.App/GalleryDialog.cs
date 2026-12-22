using EdgeWidgets.Core.Config;

namespace EdgeWidgets.App;

/// <summary>
/// Ready-made widgets by category, with search. Picking one opens the widget dialog filled in;
/// "Any website" opens it empty.
/// </summary>
internal sealed class GalleryDialog : Form
{
    private const string All = "All", Custom = "Any website";
    private readonly ListBox _categories = new() { Width = 150, BorderStyle = BorderStyle.None, IntegralHeight = false, ItemHeight = 30, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly TextBox _search = new() { Width = 300, PlaceholderText = "Search, e.g. mail or calendar" };
    private readonly FlowLayoutPanel _tiles = new() { AutoScroll = true, Dock = DockStyle.Fill, Padding = new Padding(4) };
    private readonly Label _detail = new() { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Theme.Muted };
    private readonly Button _add = new() { Text = "Add", AutoSize = true, Enabled = false };
    private Tile? _selected;

    /// <summary>The chosen preset, or null for "Any website".</summary>
    public WidgetPreset? Choice { get; private set; }

    public GalleryDialog()
    {
        Text = "Add a widget";
        Icon = AppIcon.Create();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(800, 520);
        MinimumSize = new Size(600, 400);
        MinimizeBox = false;
        ShowInTaskbar = false;
        Padding = new Padding(12);

        _categories.Items.Add(All);
        foreach (var c in WidgetPreset.All.Select(p => p.Category).Distinct()) _categories.Items.Add(c);
        _categories.Items.Add(Custom);
        _categories.SelectedIndex = 0;
        _categories.Dock = DockStyle.Left;
        _categories.BackColor = Theme.Sidebar;
        _categories.ForeColor = Theme.Text;
        _categories.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using var bg = new SolidBrush(sel ? Theme.Selected : Theme.Sidebar);
            e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics, (string)_categories.Items[e.Index], Font, Rectangle.Inflate(e.Bounds, -10, 0), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        };
        _categories.SelectedIndexChanged += (_, _) => Fill();
        _search.TextChanged += (_, _) => Fill();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 0, 0, 8) };
        top.Controls.Add(_search);
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        bottom.Controls.Add(cancel);
        bottom.Controls.Add(_add);
        bottom.Controls.Add(_detail);
        _detail.Margin = new Padding(0, 6, 12, 0);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 0, 0) };
        right.Controls.Add(_tiles);
        right.Controls.Add(top);
        Controls.Add(right);
        Controls.Add(_categories);
        Controls.Add(bottom);
        AcceptButton = _add;
        CancelButton = cancel;
        _add.Click += (_, _) => Finish();
        Fill();
    }

    private void Fill()
    {
        string cat = (string)_categories.SelectedItem!;
        string q = _search.Text.Trim();
        _tiles.SuspendLayout();
        _tiles.Controls.Clear();
        _selected = null;
        _add.Enabled = false;
        _detail.Text = "";
        if (cat != Custom)
        {
            foreach (var p in WidgetPreset.All)
            {
                if (cat != All && p.Category != cat) continue;
                if (q.Length > 0 && !(p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                      p.Site.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                      p.Category.Contains(q, StringComparison.OrdinalIgnoreCase))) continue;
                AddTile(new Tile(p, p.Name.Split(" (")[0], SubtitleOf(p), Font));
            }
        }
        if (cat is All or Custom) AddTile(new Tile(null, "Any website", "Type an address", Font));
        _tiles.ResumeLayout();
        if (_tiles.Controls.Count == 1 || cat == Custom) Select((Tile)_tiles.Controls[0]);
    }

    /// <summary>"Google Calendar (week)" shows "Week view"; others show their site.</summary>
    private static string SubtitleOf(WidgetPreset p)
    {
        int i = p.Name.IndexOf(" (", StringComparison.Ordinal);
        if (i < 0) return p.Site;
        string v = p.Name[(i + 2)..].TrimEnd(')');
        return char.ToUpperInvariant(v[0]) + v[1..] + " view";
    }

    private void AddTile(Tile t)
    {
        t.Click += (_, _) => Select(t);
        t.DoubleClick += (_, _) => { Select(t); Finish(); };
        _tiles.Controls.Add(t);
    }

    private void Select(Tile t)
    {
        if (_selected is not null) _selected.Selected = false;
        _selected = t;
        t.Selected = true;
        _add.Enabled = true;
        var p = t.Preset;
        _detail.Text = p is null
            ? "Any web page can be a widget. You'll type its address next."
            : BuiltinWidgets.Kind(p.Url) is string kind
            ? BuiltinWidgets.Kinds.First(k => k.Kind == kind).About + " Works offline, no extension needed."
            : $"{p.Name}: {p.Width} x {p.Height}, zoom {p.Zoom:P0}" + (p.Css.Length > 0 ? ". Includes a compact style (needs the extension)." : ".");
    }

    private void Finish()
    {
        if (_selected is null) return;
        Choice = _selected.Preset;
        DialogResult = DialogResult.OK;
    }

    /// <summary>One gallery entry: a coloured letter badge, the name and the site.</summary>
    private sealed class Tile : Control
    {
        private bool _selected;
        public WidgetPreset? Preset { get; }
        private readonly string _title, _sub;
        private readonly Font _bold;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

        public Tile(WidgetPreset? preset, string title, string sub, Font font)
        {
            Preset = preset;
            _title = title;
            _sub = sub;
            Font = font;
            _bold = new Font(font, FontStyle.Bold);
            Size = new Size(180, 116);
            Margin = new Padding(6);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleName = title;
            AccessibleRole = AccessibleRole.ListItem;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Window);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var bg = new SolidBrush(_selected ? Theme.Selected : Theme.Card)) g.FillRectangle(bg, r);
            using (var border = new Pen(_selected || Focused ? Theme.Accent : Theme.CardBorder, _selected ? 2 : 1)) g.DrawRectangle(border, r);

            float k = DeviceDpi / 96f;
            int badge = (int)(32 * k), pad = (int)(12 * k);
            using (var b = new SolidBrush(BadgeColor(_title))) g.FillEllipse(b, pad, pad, badge, badge);
            TextRenderer.DrawText(g, _title[..1], _bold, new Rectangle(pad, pad, badge, badge), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            var text = new Rectangle(pad, pad + badge + (int)(6 * k), Width - 2 * pad, (int)(20 * k));
            TextRenderer.DrawText(g, _title, _bold, text, Theme.Text, TextFormatFlags.EndEllipsis);
            text.Offset(0, (int)(18 * k));
            TextRenderer.DrawText(g, _sub, Font, text, Theme.Muted, TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _bold.Dispose();
            base.Dispose(disposing);
        }

        private static Color BadgeColor(string name)
        {
            // Stable colour per name (not string.GetHashCode, which changes between runs).
            int h = 0;
            foreach (char c in name) h = h * 31 + c;
            Color[] palette = { Color.FromArgb(0, 120, 212), Color.FromArgb(16, 124, 16), Color.FromArgb(196, 43, 28),
                                Color.FromArgb(135, 100, 184), Color.FromArgb(202, 80, 16), Color.FromArgb(0, 153, 188) };
            return palette[Math.Abs(h % palette.Length)];
        }
    }
}
