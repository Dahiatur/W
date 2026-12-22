# EdgeWidgets

Turns web apps (Google Calendar, Tasks, ...) into desktop widgets on Windows, using your real
Microsoft Edge profile so you stay signed in. Each widget is an Edge app window (`msedge --app=<url>`)
that the manager strips of its frame, clips to the page area, hides from the taskbar and Alt-Tab,
and keeps on the desktop layer.

Status: **M5 (UX & Resilience)**. Left-click the tray icon for the settings window (add, edit, remove, turn widgets
on and off, start with Windows). **Edit layout** shows a handle over each widget: drag to move, drag
edges to resize (with magnetic snapping to screen edges/margins and other widgets; hold `Alt` to
bypass), or use arrow keys to nudge (`Shift+Arrow` by 10 px, `Ctrl+Arrow` to resize), then Done (or
Esc). Each widget's tray submenu also has **Refresh now**. Outside edit mode widgets are locked.
M1 findings: [FINDINGS.md](FINDINGS.md).

## Build and run

Needs the .NET 10 SDK to build, and the .NET 10 Desktop Runtime (x64) to run the small installer's app.
The self-contained installer needs no runtime.

```powershell
dotnet build EdgeWidgets.slnx
src\EdgeWidgets.App\bin\Debug\net10.0-windows\EdgeWidgets.exe
```

On first run it creates `%APPDATA%\EdgeWidgets\config.json` and opens the welcome guide, which
places the widgets you pick along the right side of the main screen. A tray icon shows each widget's status and has
**Reload config**, **Open config file**, **Open log folder** and **Quit**.

Use `--config <path>` to run with another config file (one manager per config file), and
`--log-level <debug|info|warn|error>` to override the log level.

## Installing

Download **EdgeWidgets-Setup-x.y.z.exe** (needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)) or the larger **-self-contained** one (needs nothing) from the [latest release](https://github.com/Dahiatur/W/releases/latest) and run it. On first start a short guide asks which Edge profile you use and which widgets you want, places them for you, and then shows how to add the extension.

**"Windows protected your PC".** The installer isn't signed with a paid code-signing certificate, so Microsoft Defender SmartScreen may show this warning. Click **More info**, then **Run anyway**. To check the file first, compare its SHA-256 (`Get-FileHash .\EdgeWidgets-Setup-x.y.z.exe`) with the one shown next to the download on the release page.

**Updates.** EdgeWidgets checks for a new version once a day (you can turn this off in the manager, under Backup and updates). Click **Update now** and it downloads the installer, checks its SHA-256 against the release, installs it and restarts, keeping your widgets.

## Building the installer

Build a per-user Inno Setup installer (installs to `%LOCALAPPDATA%\Programs\EdgeWidgets` so
**Start with Windows** keeps a stable path across updates):

```powershell
.\installer\build-installer.ps1                # framework-dependent (~2 MB, needs .NET 10 desktop runtime)
.\installer\build-installer.ps1 -SelfContained # self-contained (~50 MB, no prerequisites)
```

### Publishing a release

Push a version tag and GitHub Actions ([.github/workflows/release.yml](.github/workflows/release.yml)) runs the tests, builds both installers and publishes a release with them:

```powershell
git tag v0.7.0
git push origin v0.7.0
```

Bump `<Version>` in `EdgeWidgets.App.csproj` to match before tagging, so local builds report the same version.

## Config

`%APPDATA%\EdgeWidgets\config.json`. Edits are applied as soon as you save the file. Comments and
trailing commas are allowed. Coordinates are physical screen pixels (at 125% scaling, 100 logical
pixels = 125 physical).

```jsonc
{
  "closeWidgetsOnExit": true,      // Quit closes the widget windows
  "logLevel": "info",              // debug, info, warn, error
  "peekHotkey": "Win+Ctrl+W",     // shows widgets on top; "none" turns it off
  "checkForUpdates": true,         // look for a newer release on GitHub once a day
  "widgets": [
    {
      "id": "cal",                 // any unique text
      "name": "Google Calendar",
      "url": "https://calendar.google.com/calendar/r/day",
      "edgeProfile": "Default",    // Edge profile folder: Default, Profile 1, ...
      "titleMatch": "Calendar",    // text in the window title, helps pick the right window
      "x": 1365, "y": 30, "width": 525, "height": 700,
      "opacity": 1.0,              // 0.2 to 1
      "cornerRadius": 12,          // logical pixels, 0 = square
      "enabled": true,
      "locked": true,              // always locked until edit mode
      "zoom": 1.0,
      "monitor": "\\\\.\\DISPLAY1",
      "monitorDpi": 120,
      "refreshMinutes": 0          // stored for future use
    }
  ]
}
```

Changing `url` or `edgeProfile` relaunches the widget; changing position, size, opacity or corners
applies in place; setting `enabled` to false or removing the entry closes the window.

The manager writes the file through a temp file and keeps `config.json.bak`; if `config.json`
is broken it falls back to the backup and logs a warning.

Page zoom: press Ctrl+- / Ctrl+= while a widget is focused. Edge remembers zoom per site, so it
also applies to normal tabs of that site in the same profile.

## How it behaves

- **The manager.** Tray > Manage widgets opens one window with a sidebar: Widgets, Layouts, General, Appearance, Shortcuts, Extension, Backup and updates, Help, and About (Ctrl+1 to Ctrl+9 jump between them). Every option is there, so config.json never needs editing, and changes apply at once.
- **Light and dark.** The manager and its dialogs follow Windows' light or dark mode; Appearance can pin either one.
- **Managing widgets.** Each widget has a card with a live picture of it, refreshed every few seconds, a status light (green running, amber needs attention, grey hidden), and Show, Refresh and Edit. The ... button has Duplicate (copies the widget with its style), Move earlier and Move later (the order of the cards and the tray menu), and Remove, which can be undone with Undo remove.
- **Widget gallery.** Add widget opens a gallery of ready-made widgets by category (Calendar, Tasks and notes, Mail, Music) with search, plus Any website. Picking one opens the widget dialog already filled in; for a website you can type an address such as `calendar.google.com`, and https:// and the name are filled in for you.
- **Live preview.** While you edit a widget, zoom, opacity, corners and CSS change on the real widget as you go; Cancel puts it back.
- **Widget menu button.** Move the mouse over a widget and a small round button appears in its top-right corner, with Refresh, Go back to its page, Edit, Hide and Edit layout. It never moves the widget (turn it off under General).
- **Go back to its page.** From the menu button or the card's ... menu. In the widget dialog, "Go back to its page" sends a widget back by itself after it has sat on another page (an opened email, a clicked link) for that many idle minutes. Needs the extension; without it, Go back restarts the widget.
- **Show only part of a page.** From the widget's menu, choose "Show only part of the page...", then click the chart, list or score you want; scroll the wheel to take a bigger part, Esc cancels. The widget then shows just that part, filling the widget. "Show the whole page" undoes it. If the site changes and the part is gone, the whole page shows again. Needs the extension.
- **Stacks.** In the widget's menu, Stack > "Stack on ..." puts the widget on top of another one: they share one spot and size, one shows at a time, and Stack > "Next in stack" (or "Show ...") flips between them. Moving one in Edit layout moves the stack. "Take out of stack" puts it back beside the others.
- **Light or dark.** Per widget, from its menu or the widget dialog: the site's own look, Follow Windows, Dark or Light. When the page isn't already that way, its colours are turned around (pictures and video keep their colours). Needs the extension.
- **Built-in widgets.** The gallery's "Built in" group has a Clock (click it to switch 12/24 hours), Notes (a sticky note that keeps what you type), a Countdown to a date you choose, and a Photo widget (one photo or a slideshow; the photos are kept in Edge, so moving the originals doesn't matter). They work offline and don't need the extension. Their address is `builtin:clock`, `builtin:notes`, `builtin:countdown` or `builtin:photo`.
- **Quiet mode.** Tray menu > Quiet mode hides every widget until you turn it off. Quiet hours (Settings > General) hide them at set times, such as at night; turning quiet mode off during quiet hours shows them until the hours end.
- **Automatic layouts.** In Layouts, "Use automatically..." makes a layout switch on by itself at set times and days, or when a number of monitors is connected (a laptop layout and a docked one). You can still switch by hand; the rule takes over again the next time it starts to fit.
- **Layouts.** The Layouts section lists saved layouts with Switch to, Update with current, Rename and Delete.

- **Locked.** Widgets can't be dragged or resized. If anything moves or resizes one, it is put back.
- **Companion Edge extension (optional).** The extension ships with EdgeWidgets (folder `extension`
  next to EdgeWidgets.exe). Tray > **Set up Edge extension...** walks through adding it, with a drawing
  for each step: it opens `edge://extensions` in the right Edge profile, copies the folder's address
  for **Load unpacked**, and checks the connection at the end. Do it once per Edge profile your widgets use. With it, each widget's zoom applies to that widget only (not
  to normal tabs of the same site), **Custom CSS** in the widget dialog is applied to the page, **Refresh
  every N minutes** works, and **Refresh now** reloads in the background without taking focus. The
  extension talks to EdgeWidgets through Edge native messaging (EdgeWidgets registers itself under
  `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.edgewidgets.bridge`); it only acts on tabs the
  app names and doesn't read page content. Widgets are matched to tabs by window title, and by window
  position when two widgets show the same title. Without the extension everything else works as
  before. If you zoomed a widget before installing it, press Ctrl+0 in a normal tab of that site once to
  reset Edge's remembered zoom there. After an update, EdgeWidgets asks the extension to reload itself
  so Edge picks up the new files (extension 0.12 and later). Coming from 0.11 or older, click **Reload** on
  the extension in `edge://extensions` once.
- **Compact styles (needs the extension).** The Google Calendar, Tasks, Keep and Gmail presets come
  with CSS that hides Google's top bar (and, in Calendar, the Create button; in Tasks, the sidebar of
  lists; in Gmail, the folder list, with each message shown as a two-line card) so the widget shows
  only your events, tasks, notes or mail. After an update EdgeWidgets tells you (tray and a
  notification) when Edge still runs an older copy of the extension and needs a Reload. For an existing widget, open **Edit...** and click
  **Use the compact style for this site**. The styles target page landmarks rather than Google's
  generated class names, so they survive most redesigns; if Google changes something, clear the
  Custom CSS box to get the normal page back.
- **Add any page as a widget (needs the extension).** Click the EdgeWidgets button in Edge's toolbar
  (or right-click a page > **Add this page as an EdgeWidgets widget**). The add dialog opens filled in
  with that page, its Edge profile and, for known sites, the matching preset's size, zoom and style.
- **Layouts.** Tray > **Layouts** > **Save current layout as...** remembers which widgets are shown and
  where, under a name such as "Work". Pick a saved layout to switch to it; widgets added after a
  layout was saved stay hidden in it until you save it again.
- **Backup.** Tray > **Advanced** > **Back up widgets to a file...** saves your widgets, layouts and
  settings as one JSON file; **Restore from a backup...** loads one back (your current setup is kept
  as `config.json.bak`).
- **Recovery after sleep and network drops (needs the extension).** About 15 seconds after the PC wakes
  up, linked widgets reload in the background so they don't show stale data. A widget whose page fails
  to load (no internet, DNS error) is reloaded automatically once Windows reports the network is back,
  and the settings window shows "page failed to load; retrying when online" until it does. Widgets
  linked to the extension show "(extension)" in their status, and the settings window shows whether the
  extension is connected.
- **Updates.** Once a day (first check a minute after start) EdgeWidgets asks GitHub for the latest release. If it's newer, a notification appears and the tray menu shows **Update available**, which opens the release page; nothing is downloaded or installed automatically. **Advanced > Check for updates now** checks on demand. Set `checkForUpdates` to false to turn it off. The request carries no personal data.
- **Peek shortcut.** Press **Win+Ctrl+W** (or tray > Show widgets on top) to bring every widget above your open windows and focus the first one. Press it again, or click any other window, to send them back; focus returns to the window you were using. Change it in the manager under Shortcuts: click the shortcut box and press the new keys, or choose No shortcut. If another app already owns the shortcut, the manager tells you so.
- **Edit layout snapping & nudging.** Dragging or resizing in Edit layout snaps to monitor working-area edges, a 24 logical-px screen margin, and other widgets (aligned edges and a 12 logical-px gap); hold `Alt` to move freely. Arrow keys nudge by 1 px (`Shift+Arrow` by 10 px, `Ctrl+Arrow` to resize), and small intentional edge overhangs (up to 32 logical px) are preserved across restarts. Dashed guide lines show what a widget lines up with. The bar at the top of the screen has Undo and Redo (also `Ctrl+Z` and `Ctrl+Y`), Same size (every widget gets the size of the one you clicked last), Tidy up (neat columns from the right edge, sizes kept), Cancel (everything goes back to where it was) and Done.
- **Multi-monitor and mixed DPI.** Widgets can be placed on any monitor and dragged between monitors in Edit layout. If a widget's monitor is unplugged, it is temporarily moved onto the primary screen without overwriting its saved placement, so plugging the monitor back in restores it. If a monitor's DPI changes, the widget scales its size while keeping its top-left corner in place (clamped only if needed to stay on screen) and re-measures Edge's title-bar insets.
- **Desktop layer & Explorer recovery.** Widgets sit under all normal windows, show over the desktop on Win+D or when
  you click the desktop, are restored if minimised, and re-apply their tray icon and desktop layer if Windows Explorer restarts.
- **Clean uninstall.** Uninstalling EdgeWidgets closes any managed widget windows first (`--close-widgets`) so frameless Edge windows are not left on screen.
- **Self-repair.** If a widget window is closed or Edge crashes, it is relaunched (after 2 s, then
  5, 15, 30 and 60 s if it keeps failing). If Edge puts its frame back, it is stripped again.
- **Manager restart.** Widget windows are tagged with their id, so a restarted manager re-adopts
  them instead of opening duplicates, and closes tagged windows of widgets that no longer exist.
- Widgets launch one at a time, because Edge runs all windows in one process and the only way to
  tell which window is new is to compare before and after.

Log: `%APPDATA%\EdgeWidgets\logs\edgewidgets.log`.

## Projects

| Project | What |
|---|---|
| `src/EdgeWidgets.Core` | Launcher (`IBrowserLauncher`, `EdgeLauncher`), window finder/styler, desktop layer, widget host and supervisor, config |
| `src/EdgeWidgets.App` | Tray manager (`EdgeWidgets.exe`) |
| `src/EdgeWidgets.Spike` | M1 test harness (`selftest`, `manual`, `run`) |
| `tests/EdgeWidgets.Tests` | Unit tests (`dotnet test EdgeWidgets.slnx`) |

## License

EdgeWidgets is released under the [MIT License](LICENSE).
