using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.App;

/// <summary>
/// The manager: one window with a sidebar of sections. Widgets shows a card per widget with a
/// live picture and its controls; the other sections hold every setting, so nothing needs
/// editing in config.json. Changes apply at once (there is no Save button).
/// </summary>
internal sealed class MainWindow : Form
{
    public const string WidgetsPage = "Widgets";
    public static IReadOnlyList<string> AllPages => Pages;
    private static readonly string[] Pages = { WidgetsPage, "Layouts", "General", "Appearance", "Shortcuts", "Extension", "Backup and updates", "Help", "About" };

    private readonly TrayApp _app;
    private readonly Panel _sidebar = new() { Dock = DockStyle.Left, Width = 200, Padding = new Padding(8, 12, 8, 8) };
    private readonly Panel _content = new() { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 16, 12), AutoScroll = true };
    private readonly List<NavButton> _nav = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    private readonly Font _h1 = new("Segoe UI Semibold", 16f);
    private readonly Font _h2 = new("Segoe UI Semibold", 10.5f);
    private readonly Font _bold = new("Segoe UI", 9f, FontStyle.Bold);
    private readonly Dictionary<string, WidgetCard> _cards = new();
    private Label? _extStatus;
    private int _thumbCountdown;

    public string CurrentPage { get; private set; } = WidgetsPage;

    public MainWindow(TrayApp app, string page)
    {
        _app = app;
        Text = "EdgeWidgets";
        Icon = AppIcon.Create();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(960, 620);
        MinimumSize = new Size(760, 480);
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        KeyPreview = true;

        _sidebar.BackColor = Theme.Sidebar;
        var brand = new Label { Text = "EdgeWidgets", Font = _h2, AutoSize = false, Dock = DockStyle.Top, Height = 40, Padding = new Padding(8, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft };
        var navPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        foreach (var name in Pages)
        {
            var b = new NavButton(name) { Width = 180 };
            b.Click += (_, _) => ShowPage(name);
            _nav.Add(b);
            navPanel.Controls.Add(b);
        }
        _sidebar.Controls.Add(navPanel);
        _sidebar.Controls.Add(brand);

        Controls.Add(_content);
        Controls.Add(_sidebar);

        _tick.Tick += (_, _) => OnTick();
        _tick.Start();
        ShowPage(Pages.Contains(page) ? page : WidgetsPage);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Ctrl+1..9 jump between sections.
        if (e.Control && e.KeyCode is >= Keys.D1 and <= Keys.D9)
        {
            ShowPage(Pages[e.KeyCode - Keys.D1]);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    public void ShowPage(string page)
    {
        CurrentPage = page;
        foreach (var b in _nav) b.Selected = b.Text == page;
        Rebuild();
    }

    private bool _fillPending;

    /// <summary>
    /// Rebuilds the current section from the config (after add, edit, remove, layouts...). Done
    /// on the next message so a control can trigger it from its own event without being disposed mid-event.
    /// </summary>
    public void Fill()
    {
        if (_fillPending || !IsHandleCreated) { if (!IsHandleCreated) Rebuild(); return; }
        _fillPending = true;
        BeginInvoke(() => { _fillPending = false; if (!IsDisposed) Rebuild(); });
    }

    private void Rebuild()
    {
        _content.SuspendLayout();
        foreach (Control c in _content.Controls) c.Dispose();
        _content.Controls.Clear();
        _cards.Clear();
        _extStatus = null;
        var page = CurrentPage switch
        {
            "Layouts" => LayoutsPage(),
            "General" => GeneralPage(),
            "Appearance" => AppearancePage(),
            "Shortcuts" => ShortcutsPage(),
            "Extension" => ExtensionPage(),
            "Backup and updates" => BackupPage(),
            "About" => AboutPage(),
            "Help" => HelpPage(),
            _ => WidgetsPageControl(),
        };
        page.Dock = DockStyle.Fill;
        _content.Controls.Add(page);
        _content.ResumeLayout();
        _thumbCountdown = 0;
        OnTick();
    }

    private void OnTick()
    {
        foreach (var (id, card) in _cards) card.SetStatus(_app.StatusOf(id), _app.HealthOf(id));
        if (_extStatus is not null) SetExtensionStatus(_extStatus);
        if (_cards.Count > 0 && --_thumbCountdown <= 0)
        {
            _thumbCountdown = 5; // pictures every 5 s
            foreach (var (id, card) in _cards) card.SetPicture(Capture(id));
        }
    }

    // ---------- building blocks ----------

    private static FlowLayoutPanel Column() => new()
    {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
    };

    private Label Title(string text) => new() { Text = text, Font = _h1, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
    private Label Heading(string text) => new() { Text = text, Font = _h2, AutoSize = true, Margin = new Padding(0, 18, 0, 4) };
    private static Label Para(string text, int width = 560) => new()
    {
        Text = text, AutoSize = true, MaximumSize = new Size(width, 0), ForeColor = Theme.Muted, Margin = new Padding(0, 0, 0, 8),
    };

    private static Button Btn(string text, Action onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 8, 0), FlatStyle = FlatStyle.System };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static LinkLabel Link(string text, Action onClick)
    {
        var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 0, 16, 6), LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent };
        l.LinkClicked += (_, _) => onClick();
        return l;
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 4) };
        r.Controls.AddRange(controls);
        return r;
    }

    private static CheckBox Toggle(string text, bool value, Action<bool> changed)
    {
        var c = new CheckBox { Text = text, AutoSize = true, Checked = value, Margin = new Padding(0, 4, 0, 4) };
        c.CheckedChanged += (_, _) => changed(c.Checked);
        return c;
    }

    // ---------- Widgets ----------

    private Control WidgetsPageControl()
    {
        var page = new TableLayoutPanel { ColumnCount = 1, RowCount = 2 };
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var head = Column();
        head.Controls.Add(Title("Widgets"));
        var bar = Row(Btn("+ Add widget", () => _app.AddWidget(this)), Btn(_app.InEditMode ? "Finish editing layout" : "Edit layout", () => _app.SetEditMode(!_app.InEditMode)));
        if (_app.LastRemovedName is { } removed) bar.Controls.Add(Btn($"Undo remove of \"{removed}\"", _app.UndoRemove));
        head.Controls.Add(bar);
        page.Controls.Add(head);

        var cards = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(0, 8, 0, 0) };
        var widgets = _app.Config.Widgets;
        if (widgets.Count == 0)
            cards.Controls.Add(Para("No widgets yet. Click Add widget to pick one from the gallery, or add any web page."));
        for (int i = 0; i < widgets.Count; i++)
        {
            var w = widgets[i];
            var card = new WidgetCard(w, i, widgets.Count, _bold, this);
            _cards[w.Id] = card;
            cards.Controls.Add(card);
        }
        page.Controls.Add(cards);
        return page;
    }

    private Image? Capture(string id)
    {
        if (_app.RunningWindow(id) is not { } win) return null;
        try
        {
            GetWindowRect(win.Hwnd, out var r);
            if (r.Width < 20 || r.Height < 20) return null;
            using var full = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(full))
            {
                IntPtr hdc = g.GetHdc();
                try { PrintWindow(win.Hwnd, hdc, PW_RENDERFULLCONTENT); }
                finally { g.ReleaseHdc(hdc); }
            }
            var i = win.Insets;
            var crop = new Rectangle(i.Left, i.Top, Math.Max(1, r.Width - i.Left - i.Right), Math.Max(1, r.Height - i.Top - i.Bottom));
            crop.Intersect(new Rectangle(0, 0, full.Width, full.Height));
            // Keep it small: a card shows about 260 px.
            double k = Math.Min(1.0, 520.0 / crop.Width);
            var thumb = new Bitmap(Math.Max(1, (int)(crop.Width * k)), Math.Max(1, (int)(crop.Height * k)));
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(full, new Rectangle(0, 0, thumb.Width, thumb.Height), crop, GraphicsUnit.Pixel);
            }
            return thumb;
        }
        catch (Exception) { return null; }
    }

    /// <summary>One widget: picture, status light, name, address, and its buttons.</summary>
    private sealed class WidgetCard : Panel
    {
        private readonly PictureBox _picture = new() { SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Top, Height = 150 };
        private readonly Label _status = new() { AutoSize = false, Dock = DockStyle.Top, Height = 20, ForeColor = Theme.Muted, AutoEllipsis = true };
        private readonly Dot _dot = new();
        private string _health = "";

        public WidgetCard(WidgetDefinition w, int index, int count, Font bold, MainWindow owner)
        {
            var app = owner._app;
            string id = w.Id;
            Width = 300;
            Height = 300;
            Margin = new Padding(0, 0, 14, 14);
            Padding = new Padding(10);
            BackColor = Theme.Card;
            AccessibleName = w.Name;
            _picture.BackColor = Theme.Window;
            _picture.Cursor = Cursors.Hand;
            _picture.Click += (_, _) => app.EditWidget(id, owner);
            _picture.Paint += (_, e) =>
            {
                if (_picture.Image is not null) return;
                string text = _health == "off" ? "Hidden. Tick Show to put it on the desktop." : "Picture appears once the page is up.";
                TextRenderer.DrawText(e.Graphics, text, Font, Rectangle.Inflate(_picture.ClientRectangle, -12, 0), Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            };

            var nameRow = new Panel { Dock = DockStyle.Top, Height = 26, Padding = new Padding(0, 6, 0, 0) };
            var name = new Label { Text = w.Name, Font = bold, AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, Padding = new Padding(4, 0, 0, 0) };
            _dot.Dock = DockStyle.Left;
            nameRow.Controls.Add(name);
            nameRow.Controls.Add(_dot);
            var address = new Label { Text = w.Url, AutoSize = false, Dock = DockStyle.Top, Height = 18, ForeColor = Theme.Muted, AutoEllipsis = true };

            var show = new CheckBox { Text = "Show", Checked = w.Enabled, AutoSize = true, Margin = new Padding(0, 6, 8, 0) };
            show.CheckedChanged += (_, _) => app.SetEnabled(id, show.Checked);
            var refresh = new Button { Text = "Refresh", AutoSize = true, Enabled = w.Enabled };
            refresh.Click += (_, _) => app.RefreshWidget(id);
            var edit = new Button { Text = "Edit...", AutoSize = true };
            edit.Click += (_, _) => app.EditWidget(id, owner);
            var more = new Button { Text = "\u2026", Width = 36, Height = 27, AccessibleName = "More actions", Margin = new Padding(0, 3, 0, 3) };
            var menu = new ContextMenuStrip();
            int fixedItems = 5; // Duplicate, Move earlier, Move later, separator, Remove
            menu.Opening += (_, _) =>
            {
                // Rebuilt each time: stacks and the picked part change.
                while (menu.Items.Count > fixedItems) menu.Items.RemoveAt(menu.Items.Count - 1);
                menu.Items.Add(new ToolStripSeparator());
                app.AddWidgetActions(menu.Items, id);
            };
            menu.Items.Add("Duplicate", null, (_, _) => app.DuplicateWidget(id));
            menu.Items.Add(new ToolStripMenuItem("Move earlier", null, (_, _) => app.MoveWidget(id, -1)) { Enabled = index > 0 });
            menu.Items.Add(new ToolStripMenuItem("Move later", null, (_, _) => app.MoveWidget(id, +1)) { Enabled = index < count - 1 });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Remove", null, (_, _) => app.RemoveWidget(id));
            more.Click += (_, _) => menu.Show(more, new Point(0, more.Height));
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { show, refresh, edit, more });

            Controls.Add(_status);
            Controls.Add(address);
            Controls.Add(nameRow);
            Controls.Add(_picture);
            Controls.Add(buttons);
        }

        public void SetStatus(string status, string health)
        {
            if (_status.Text != status) _status.Text = status;
            if (_health == health) return;
            _health = health;
            _dot.Color = health switch { "ok" => Theme.Good, "warn" => Theme.Warn, _ => Theme.Muted };
            _dot.AccessibleName = health switch { "ok" => "Running", "warn" => "Needs attention", _ => "Off" };
            if (health == "off") SetPicture(null, force: true);
            _picture.Invalidate();
        }

        public void SetPicture(Image? image, bool force = false)
        {
            if (!force && image is null && _picture.Image is not null && _health == "ok") return; // keep the last good picture
            var old = _picture.Image;
            _picture.Image = image;
            old?.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(Theme.CardBorder);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _picture.Image?.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class Dot : Control
    {
        private Color _color = Theme.Muted;
        public Dot()
        {
            Width = 14;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            AccessibleRole = AccessibleRole.Indicator;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Color Color { get => _color; set { _color = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int d = Math.Min(Width, Height) - 4;
            using var b = new SolidBrush(_color);
            e.Graphics.FillEllipse(b, 1, (Height - d) / 2, d, d);
        }
    }

    // ---------- Layouts ----------

    private Control LayoutsPage()
    {
        var col = Column();
        col.Controls.Add(Title("Layouts"));
        col.Controls.Add(Para("A layout remembers which widgets are shown and where. Save one for work and one for home, " +
                              "then switch with one click here or from the tray menu."));
        var list = new ListBox { Width = 360, Height = 200, IntegralHeight = false, Margin = new Padding(0, 8, 0, 8) };
        foreach (var l in _app.Config.Layouts)
            list.Items.Add(new LayoutItemView(l, string.Equals(l.Name, _app.Config.ActiveLayout, StringComparison.OrdinalIgnoreCase)));
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        SavedLayout? Sel() => (list.SelectedItem as LayoutItemView)?.Layout;

        var actions = Row(
            Btn("Switch to", () => { if (Sel() is { } l) _app.SwitchLayout(l); }),
            Btn("Update with current", () => { if (Sel() is { } l) _app.UpdateLayout(l); }),
            Btn("Use automatically...", () =>
            {
                if (Sel() is not { } l) return;
                using var dlg = new ScheduleDialog($"Use \"{l.Name}\" automatically",
                    "EdgeWidgets switches to this layout when the time, day or number of monitors fits. " +
                    "You can still switch by hand; the rule takes over again the next time it starts to fit.",
                    l.AutoFrom, l.AutoTo, l.AutoDays, l.AutoMonitors, withMonitors: true, Core.Windows.MonitorLayout.QueryAll().Count);
                if (dlg.ShowDialog(this) == DialogResult.OK) _app.SetLayoutRule(l, dlg.From, dlg.To, dlg.Days, dlg.Monitors);
            }),
            Btn("Rename...", () =>
            {
                if (Sel() is not { } l) return;
                string? n = TextPrompt.Ask("Rename layout", "New name:", l.Name);
                if (n is not null && !_app.RenameLayout(l, n))
                    MessageBox.Show(this, "That name is empty or already used.", "Rename layout");
            }),
            Btn("Delete", () =>
            {
                if (Sel() is not { } l) return;
                if (MessageBox.Show(this, $"Delete the layout \"{l.Name}\"? Your widgets stay as they are.", "Delete layout",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) _app.DeleteLayout(l);
            }));
        list.DoubleClick += (_, _) => { if (Sel() is { } l) _app.SwitchLayout(l); };
        foreach (Control c in actions.Controls) c.Enabled = list.Items.Count > 0;

        col.Controls.Add(Row(Btn("Save current as new layout...", _app.SaveLayoutAs)));
        if (list.Items.Count == 0) col.Controls.Add(Para("No layouts saved yet."));
        else
        {
            col.Controls.Add(list);
            col.Controls.Add(actions);
        }
        return col;
    }

    private sealed record LayoutItemView(SavedLayout Layout, bool Active)
    {
        public override string ToString() => Layout.Name + (Active ? "  (in use)" : "") + $"  \u2022  {Layout.Items.Count(i => i.Enabled)} shown" +
            (LayoutRules.HasRule(Layout) ? $"  \u2022  auto: {LayoutRules.Describe(Layout)}" : "");
    }

    // ---------- General ----------

    private Control GeneralPage()
    {
        var cfg = _app.Config;
        var col = Column();
        col.Controls.Add(Title("General"));
        col.Controls.Add(Toggle("Start EdgeWidgets when I sign in to Windows", Autostart.IsEnabled, _app.SetAutostart));
        col.Controls.Add(Toggle("Close the widget windows when I quit EdgeWidgets", cfg.CloseWidgetsOnExit, _app.SetCloseWidgetsOnExit));
        col.Controls.Add(Para("When this is off, widgets stay on the desktop after Quit and are picked up again at the next start."));
        col.Controls.Add(Toggle("Show a small menu button on a widget when the mouse is over it", cfg.HoverButton, _app.SetHoverButton));
        col.Controls.Add(Para("The button opens Refresh, Go back to its page, Edit and Hide. Widgets still can't be moved by accident."));

        col.Controls.Add(Heading("Quiet mode"));
        col.Controls.Add(Toggle("Quiet mode: hide all widgets now", _app.IsQuiet, _app.SetQuiet));
        string hours = cfg.QuietFrom.Length > 0 || cfg.QuietTo.Length > 0
            ? (cfg.QuietFrom == cfg.QuietTo ? "all day" : $"from {cfg.QuietFrom} to {cfg.QuietTo}") +
              (cfg.QuietDays.Length > 0 ? $" on {cfg.QuietDays.Replace(",", ", ")}" : " every day")
            : "none";
        col.Controls.Add(Para($"Quiet hours hide the widgets at set times, such as at night or during class. Quiet hours: {hours}. " +
                              "Also in the tray menu."));
        col.Controls.Add(Row(Btn("Set quiet hours...", () =>
        {
            using var dlg = new ScheduleDialog("Quiet hours", "Your widgets are hidden during these hours and shown again afterwards.",
                cfg.QuietFrom, cfg.QuietTo, cfg.QuietDays, 0, withMonitors: false, 0);
            if (dlg.ShowDialog(this) == DialogResult.OK) _app.SetQuietHours(dlg.From, dlg.To, dlg.Days);
        })));
        return col;
    }

    // ---------- Appearance ----------

    private Control AppearancePage()
    {
        var col = Column();
        col.Controls.Add(Title("Appearance"));
        col.Controls.Add(Heading("Manager colours"));
        string current = (_app.Config.Theme ?? "system").ToLowerInvariant();
        foreach (var (value, label) in new[] { ("system", "Follow Windows"), ("light", "Light"), ("dark", "Dark") })
        {
            var r = new RadioButton { Text = label, AutoSize = true, Checked = current == value, Margin = new Padding(0, 2, 0, 2) };
            r.CheckedChanged += (_, _) =>
            {
                if (!r.Checked || current == value) return;
                _app.SetTheme(value);
                BeginInvoke(_app.ReopenManager);
            };
            col.Controls.Add(r);
        }
        col.Controls.Add(Para("Applies to this window and the dialogs. Widgets show the website's own colours."));
        return col;
    }

    // ---------- Shortcuts ----------

    private Control ShortcutsPage()
    {
        var col = Column();
        col.Controls.Add(Title("Shortcuts"));
        col.Controls.Add(Heading("Show widgets on top"));
        col.Controls.Add(Para("Brings every widget above your windows until you press it again or click elsewhere. " +
                              "Click the box and press the new keys."));
        var hint = Para("");
        var box = new HotkeyBox(_app.Config.PeekHotkey, _app.SuspendHotkey);
        box.Hint += t => hint.Text = t;
        box.Recorded += v =>
        {
            string? warning = _app.SetPeekHotkey(v);
            hint.ForeColor = warning is null ? Theme.Good : Theme.Warn;
            hint.Text = warning ?? (v.Length == 0 ? "No shortcut." : $"Saved: {v}.");
        };
        col.Controls.Add(Row(box,
            Btn("No shortcut", () => { box.Value = ""; hint.Text = _app.SetPeekHotkey("") ?? "No shortcut."; }),
            Btn("Default", () => { string d = new EdgeWidgetsConfig().PeekHotkey; box.Value = d; hint.Text = _app.SetPeekHotkey(d) ?? $"Saved: {d}."; })));
        col.Controls.Add(hint);

        col.Controls.Add(Heading("In Edit layout"));
        col.Controls.Add(Para("Drag a widget to move it and its edges to resize it; it snaps to screen edges and other widgets. " +
                              "Finish from the tray menu or the Widgets section."));
        col.Controls.Add(Heading("In this window"));
        col.Controls.Add(Para("Ctrl+1 to Ctrl+9 jump between sections."));
        return col;
    }

    // ---------- Extension ----------

    private Control ExtensionPage()
    {
        var col = Column();
        col.Controls.Add(Title("Edge extension"));
        col.Controls.Add(Para("The extension comes with EdgeWidgets. With it, widgets get their own zoom, compact styles and " +
                              "background refresh, and the Edge toolbar gets an \"Add this page as a widget\" button. " +
                              "It only acts on widget windows and never reads what's on the page."));
        _extStatus = new Label { AutoSize = true, Font = _bold, MaximumSize = new Size(560, 0), Margin = new Padding(0, 8, 0, 4) };
        col.Controls.Add(_extStatus);
        var profiles = _app.ExtensionProfiles;
        if (profiles.Count > 0)
            col.Controls.Add(Para("Profiles your widgets use:\n" + string.Join("\n",
                profiles.Select(p => (p.Connected ? "\u2713 " : "\u2022 ") + p.Profile + (p.Connected ? ": working" : ": not set up yet")))));
        col.Controls.Add(Row(Btn("Set up or check the extension...", _app.ShowExtensionSetup)));
        return col;
    }

    private void SetExtensionStatus(Label l)
    {
        if (_app.ExtensionOutdated is { } old) { l.Text = $"Edge is running an older copy ({old}). Open the setup to reload it."; l.ForeColor = Theme.Warn; }
        else if (_app.ExtensionConnected) { l.Text = "Connected."; l.ForeColor = Theme.Good; }
        else { l.Text = "Not set up. Everything else works without it."; l.ForeColor = Theme.Warn; }
    }

    // ---------- Backup and updates ----------

    private static readonly (string Value, string Label)[] LogLevels =
    {
        ("error", "Errors only"), ("warn", "Warnings and errors"), ("info", "Normal (recommended)"), ("debug", "Everything, for troubleshooting"),
    };

    private Control BackupPage()
    {
        var cfg = _app.Config;
        var col = Column();
        col.Controls.Add(Title("Backup and updates"));

        col.Controls.Add(Heading("Updates"));
        col.Controls.Add(Para($"You have version {AppVersion}."));
        col.Controls.Add(Toggle("Check for a new version once a day", cfg.CheckForUpdates, _app.SetCheckForUpdates));
        col.Controls.Add(Row(Btn("Check now", () => _ = _app.CheckForUpdatesNow())));

        col.Controls.Add(Heading("Backup"));
        col.Controls.Add(Para("A backup holds your widgets, their styles, your layouts and settings, in one file you can keep or move to another PC."));
        col.Controls.Add(Row(Btn("Back up to a file...", _app.BackUpToFile), Btn("Restore from a backup...", _app.RestoreFromFile)));

        col.Controls.Add(Heading("Troubleshooting"));
        var level = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
        foreach (var (_, label) in LogLevels) level.Items.Add(label);
        int li = Array.FindIndex(LogLevels, l => l.Value.Equals(cfg.LogLevel?.Trim(), StringComparison.OrdinalIgnoreCase));
        level.SelectedIndex = li < 0 ? 2 : li;
        level.SelectedIndexChanged += (_, _) => _app.SetLogLevel(LogLevels[level.SelectedIndex].Value);
        col.Controls.Add(Row(new Label { Text = "Log detail", AutoSize = true, Margin = new Padding(0, 6, 12, 0) }, level));
        if (_app.LogLevelFromCommandLine) col.Controls.Add(Para("A --log-level option was given at start; it wins until the next start."));
        col.Controls.Add(Row(Link("Open log folder", _app.OpenLogFolder), Link("Open config file", _app.OpenConfigFile)));
        return col;
    }

    // ---------- Help ----------

    private Control HelpPage()
    {
        var col = Column();
        col.Controls.Add(Title("Help"));
        col.Controls.Add(Heading("Shortcuts"));
        string peek = Hotkey.TryParse(_app.Config.PeekHotkey, out var hk, out _) ? hk.ToString() : "none";
        col.Controls.Add(Para(
            $"{peek}: show widgets on top of your windows, press again to send them back\n" +
            "Edit layout: drag to move, drag an edge to resize, Alt while dragging to skip snapping\n" +
            "Edit layout: arrow keys nudge (Shift for 10 px, Ctrl to resize), Ctrl+Z undo, Ctrl+Y redo, Enter or Esc to finish\n" +
            "This window: Ctrl+1 to Ctrl+9 jump between sections"));
        col.Controls.Add(Heading("Common fixes"));
        col.Controls.Add(Para(
            "A widget shows a sign-in page: click into it and sign in once. It uses your Edge profile, so the sign-in stays.\n\n" +
            "A widget is blank or says it's offline: click Refresh on its card. Widgets also reload by themselves when the network is back (with the extension).\n\n" +
            "Zoom also changed normal tabs of the site, or the compact style doesn't show: set up the extension in the Extension section.\n\n" +
            "A widget is in the wrong place after changing monitors: use Edit layout, or Tidy up in its toolbar.\n\n" +
            "Something else: open the log folder from Backup and updates, and report the problem from About.", 600));
        col.Controls.Add(Row(Link("Open the README on GitHub", () => OpenUrl($"https://github.com/{EdgeWidgets.Core.Updates.UpdateChecker.Repository}#readme"))));
        return col;
    }

    // ---------- About ----------

    private static string AppVersion =>
        EdgeWidgets.Core.Updates.UpdateChecker.Normalize(typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0, 0)).ToString();

    private Control AboutPage()
    {
        var col = Column();
        col.Controls.Add(Title("About EdgeWidgets"));
        col.Controls.Add(Para($"Version {AppVersion}, running on .NET {Environment.Version}."));
        col.Controls.Add(Para("Web apps as desktop widgets, made from Microsoft Edge app windows. Free and open source under the MIT License."));
        col.Controls.Add(Row(
            Link("Project page", () => OpenUrl($"https://github.com/{EdgeWidgets.Core.Updates.UpdateChecker.Repository}")),
            Link("Report a problem", () => OpenUrl($"https://github.com/{EdgeWidgets.Core.Updates.UpdateChecker.Repository}/issues")),
            Link("License", () => OpenUrl($"https://github.com/{EdgeWidgets.Core.Updates.UpdateChecker.Repository}/blob/main/LICENSE"))));
        return col;
    }

    private void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "EdgeWidgets"); }
    }

    // ---------- sidebar ----------

    private sealed class NavButton : Control
    {
        private bool _selected, _hover;

        public NavButton(string text)
        {
            Text = text;
            Height = 34;
            Margin = new Padding(0, 0, 0, 2);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PageTab;
            AccessibleName = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Sidebar);
            if (_selected || _hover)
            {
                using var bg = new SolidBrush(Theme.Selected);
                g.FillRectangle(bg, 0, 0, Width, Height);
            }
            if (_selected)
            {
                using var accent = new SolidBrush(Theme.Accent);
                int bar = Math.Max(3, DeviceDpi / 32);
                g.FillRectangle(accent, 0, Height / 4, bar, Height / 2);
            }
            if (Focused)
            {
                using var pen = new Pen(Theme.Accent) { DashStyle = DashStyle.Dot };
                g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(14, 0, Width - 14, Height), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _tick.Dispose();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _h1.Dispose();
            _h2.Dispose();
            _bold.Dispose();
        }
        base.Dispose(disposing);
    }
}
