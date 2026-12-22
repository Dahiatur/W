# EdgeWidgets handoff

Status on 2026-12-21: **M1, M2, M3 and M4 are done and pushed**; **M5 is implemented** (ready for owner review before pushing to `main` on https://github.com/Dahiatur/W).

## Goal

Turn web apps (Google Calendar, Tasks, Keep, Gmail, ...) into Android-style widgets on the Windows
desktop, using the user's real Microsoft Edge profile so they stay signed in.

Approach (decided): each widget is an Edge app-mode window
(`msedge.exe --app=<url> --profile-directory="<Profile>"`). A C# .NET 10 WinForms tray app (the
manager) finds the window, strips its frame, clips it to the page area, hides it from the taskbar
and Alt-Tab, and keeps it on the desktop layer.

Out of scope for now: cross-platform, cloud sync, marketplace, other browsers (the launcher is behind
`IBrowserLauncher` so Chrome/Brave can be added later).

## Milestones

| | Scope | Status |
|---|---|---|
| M1 | Feasibility spike: launch, find, strip, layering strategies | Done. See [FINDINGS.md](FINDINGS.md) |
| M2 | Config model and persistence, multiple widgets, launch on start, supervisor/re-style, save and restore layout | Done |
| M3 | Tray menu, settings window, edit/lock overlay, add-widget dialog with profile picker, autostart, zoom, opacity | Done |
| M4 | Polish: per-monitor DPI and multi-monitor layouts, presets, logging/crash handlers, Inno Setup installer, DWM backdrop fix | Done and pushed |
| M5 | Edit layout snapping/nudging/overhang, manual "Refresh now", clean uninstall (`--close-widgets`), Explorer restart recovery | Done |
| M6 | Peek shortcut (`peekHotkey`, default Win+Ctrl+W): widgets on top until another window is clicked or the shortcut is pressed again | Done |
| M7 | Releases: tag `v*.*.*` triggers .github/workflows/release.yml (tests, both installers, GitHub release). Daily update check (`checkForUpdates`) against the latest release; tray links to the release page, never auto-installs | Done (v0.7.0 released) |
| M8 | Companion Edge extension (`extension/`, MV3) + native messaging bridge: per-tab zoom, per-widget `css`, background reload, `refreshMinutes`; tray setup guide | Done (v0.8.0 released) |
| M9 | Self-recovery: background reload of linked widgets 15 s after resume (`PowerModeChanged`); extension retries widget tabs that hit a load error when `online` fires or on the 1-minute alarm; status and extension row in the settings window | Done (v0.9.0 released) |
| M10 | Compact styles: `WidgetPreset.Css` for Calendar/Keep/Gmail on landmark selectors; "Use the compact style" link in the widget dialog. Extension `outline` command lists a page's landmarks (no text) for writing styles | Done (v0.10.0 released) |
| M11 | Extension toolbar button / page menu "Add this page as an EdgeWidgets widget" -> `addWidget` message -> prefilled add dialog (profile learned from widgets linked on the same connection, preset by `WidgetPreset.ForUrl`) | Done (v0.10.0 released) |
| M12 | Layouts: `layouts`/`activeLayout` in config, `SavedLayout` capture/apply, tray Layouts menu | Done (v0.10.0 released) |
| M13 | Backup/restore to a JSON file (`ConfigBackup`), tray Advanced menu | Done (v0.10.0 released) |
| M14 | Extension "hello" with its version; tray/balloon when Edge runs an older copy than the one installed. Tasks compact style (sidebar via `:has`), Gmail rows as two-line cards. Outline also lists tall layout blocks | Done (v0.11.0 released) |
| 0.12 | Roadmap "solid base": .NET 10 (R1); Settings window for every general option with a shortcut recorder (M2, `SettingsDialog`); Duplicate, Move up/down, Undo remove (M3); addresses without https:// (E3, `WidgetAddress`); same-title widgets matched to tabs by window bounds (R2, extension reports `left/top/width/height`, `BridgeMatcher` picks the nearest in DIPs); extension `selfReload` message (for 0.13's automatic Reload); MIT license | Done (v0.12.0 released) |
| 0.13 | Easy setup: first-run welcome guide (`WelcomeDialog`, `FirstRun.Place`, Edge's last-used profile preselected); extension setup as a 4-step guide with drawings, per-profile status and a live connection check (`ExtensionSetupDialog`); outdated extensions 0.12+ are asked to `selfReload` once per version (checked in real Edge: it reconnects in under a second); one-click updates (`UpdateDialog`, `UpdateDownloader`: only this repo's GitHub release URLs, SHA-256 must equal the asset `digest`, installer run with `/SILENT /restart=1` and the app quits without closing widgets); README and release notes explain the SmartScreen warning (no code signing, owner's decision) | Done (v0.13.0 released) |
| 0.14 | New manager app: `MainWindow` replaces ManagerForm and SettingsDialog, a sidebar with Widgets, Layouts, General, Appearance, Shortcuts, Extension, Backup and updates, About (M1); widget cards with a live picture (`PrintWindow` with `PW_RENDERFULLCONTENT`, cropped by `WidgetHost.ContentInsets`, every 5 s), status light, Show, Refresh, Edit and a ... menu (M4); `GalleryDialog` by category with search and Any website, new widgets get the profile most widgets use (M5); light and dark via `Application.SetColorMode` (WFO5001 suppressed in `Theme`), `config.theme` = system, light or dark, colours from `Theme` (M6); `--snapshot-manager <dir>` renders every section | Done (v0.14.0 released) |
| 0.15 | Easier editing: live preview in the widget dialog (`PreviewChanged`, host `Update` + `CompanionBridge.ApplyNow`; zoom previewed only through the extension; Cancel restores) (M7); Edit layout bar `EditToolbar` with Undo/Redo (`LayoutHistory`, Ctrl+Z/Y on overlays), Same size, Tidy up (`LayoutTools.Tidy`), Cancel (E5, E6); dashed guide lines in click-through `GuideOverlay` per monitor (`LayoutTools.Guides`) (E6); `HoverButton`, a round menu button above the widget under the mouse (WindowFromPoint root = widget hwnd, z-ordered just above the widget, `config.hoverButton`) (E7); Go back to its page: extension `navigate` message, else restart; `homeAfterMinutes` per widget with `HomeTracker` (home = first loaded URL on the configured host; idle = not foreground) (E8); Help section (E11) | Done (v0.15.0 released) |
| 0.16 | Smarter widgets. W1 show one part of a page: extension `pick` message runs a click-to-pick overlay in the widget (scroll widens to parent, Esc cancels) and answers `picked` with a CSS selector and background; stored as `focusSelector`/`focusBackground`; `WidgetFocus.Css` hides everything else, guarded by `html:has(sel)` so a vanished part shows the whole page; `DesktopLayer.Pin` keeps the widget on top while picking. W2 stacks: `stack` name per widget plus `config.stackShown`; `WidgetStacks` (Join/Leave/Next/Parked/SyncGeometry); non-shown members are parked at x=-30000 by `WidgetHost.Parked` (window stays open, flip is instant); moving one moves the stack. W4 light/dark per widget: `look` = ""/auto/dark/light sent with apply; extension measures the page background (centre element upwards) and, when the page isn't the wanted look, inverts the body (not the root: a filtered root renders black) and paints the inverted background on html; images re-inverted; remembers the page's own darkness so it doesn't flip back. Shared widget menu `TrayApp.AddWidgetActions` (hover button and card "..."). W3 compact styles not done: Outlook/To Do/Todoist need a sign-in and YouTube Music doesn't show in PrintWindow captures, so styles couldn't be checked | Done except W3 (v0.16.0 released) |
| 0.16.1 | Calendar compact style fills the widget (it kept the hidden Google bar's height and a 16 px right margin, seen as a dark border). `WidgetPreset.UpgradeCss` replaces an unchanged old built-in style on load (`ConfigStore.Normalize`) | Done, in 0.17 |
| 0.17 | W7 built-in widgets: `builtin/` pages (clock, notes, countdown, photo, shared common.css/js) copied next to the exe; address `builtin:<kind>` resolved by `BuiltinWidgets.Resolve` to a file URL with `?id=` so each widget keeps its own data in Edge (localStorage; photos in IndexedDB); title mark "EdgeWidgets". W6 quiet mode: `quiet` + `quietFrom/To/Days`, `QuietMode`, parks every widget (same as stacks); a manual "off" during quiet hours lasts until they end. W5 automatic layouts: `autoFrom/To/Days/Monitors` per layout, `LayoutRules.Choose` (most conditions wins), checked every 30 s, on display change and on reload; switches only when the pick changes, so a manual switch sticks. `ScheduleDialog` for both. Note: a `--config` test manager re-registers the native host to its own exe; put the path back in `%LOCALAPPDATA%\EdgeWidgets\bridge\com.edgewidgets.bridge.json` after testing with a dev build. Also fixed: Gmail list reaches the bottom; the extension's `removeCSS` names the USER origin (before, old styles were never removed and piled up) and keeps what it inserted in `chrome.storage.session` | Done (v0.17.0 released) |

### M5 status & future ideas

Implemented in M5:
- **Edit layout snapping, keyboard nudging & small overhang:** `LayoutSnapper` snaps `EditOverlay` drag/resize to monitor working-area edges, a 24 logical-px margin, and sibling widgets on the same monitor (hold `Alt` to bypass). `EditOverlay.ProcessCmdKey` supports `Arrow` (1 px), `Shift+Arrow` (10 px), and `Ctrl+Arrow` (resize) with a live coordinates/size readout. `MonitorLayout.Resolve` preserves intentional small edge overhangs up to 32 logical px when DPI is unchanged.
- **Manual page refresh:** Added **Refresh now** to each widget's tray submenu (`ZoomController.Reload` + `WidgetHost.Refresh`), triggered only on explicit user click (no scheduled/idle focus stealing).
- **Resilience & clean uninstall:** `TrayApp.ShellMessageWindow` handles `TaskbarCreated` to re-register the tray icon and re-apply `DesktopLayer` after Explorer restarts, and handles `EdgeWidgets.ShutdownClose.<scope>` for `--close-widgets` (run from Inno Setup `InitializeUninstall()`).

Future ideas (deferred by owner):
- **Compact/mobile view & per-widget CSS/reload (Option B):** Edge `--app` ignores `--user-agent`/`--load-extension`/`--remote-debugging-port` when handing off to an already-running Edge process. A lightweight optional unpacked companion Edge extension (loaded once in `edge://extensions`) could inject per-site compact CSS (e.g. hiding Google Calendar/Gmail sidebars in narrow widgets), apply per-widget CSS zoom without affecting normal tabs, and reload tabs in the background without stealing focus.
- **Optional:** drop shadow companion window, scheduled `refreshMinutes`, GitHub update check.

Needs a real second monitor (ideally at a different DPI than 125%) to verify live:
1. Dragging `EditOverlay` across a mixed-DPI seam and confirming `WidgetHost` re-measures insets cleanly.
2. Hot-unplugging and hot-replugging the second monitor while widgets are running.
3. `DesktopLayer` z-order (`Win+D`, focus changes) with widgets on Screen 2.
4. `ZoomController` focusing/zooming a widget on Screen 2 from Settings on Screen 1.
5. Leaving a widget straddling two mixed-DPI monitors.
- **Optional (deferred):** `refreshMinutes`, compact CSS or mobile layouts, shadow.

## Key findings (read before changing window code)

- **Testing the extension (M10).** Any process can create a `\\.\pipe\EdgeWidgets.Bridge.<anything>`
  pipe and talk to the extension like a manager (the host relays to every such pipe), e.g. send
  `{"type":"outline","tabId":N}` to read a page's landmarks or `apply` to try CSS on a non-widget app
  window. A widget's own tab gets re-applied by the real manager on the next tab report. Edge loads the
  unpacked extension from the *installed* folder, so copy changes there and click Reload. Processes
  started from the Claude desktop app see a private copy of HKCU, so let the owner start the manager.
- **Companion bridge (M8).** Edge starts `EdgeWidgets.exe chrome-extension://<id>/ --parent-window=0`
  (no custom args are possible), so `Program` detects the `chrome-extension://` argument and runs
  `NativeHostRelay`, which connects to every `\\.\pipe\EdgeWidgets.Bridge.<scope>` it finds and relays
  JSON lines both ways. The manager (`CompanionBridge`) matches tabs to widgets by exact window
  title. The extension id is fixed by the `key` in `extension/manifest.json` (a test checks it);
  the private key was discarded, which is fine for an unpacked extension. Per-tab zoom
  (`setZoomSettings` scope `per-tab`) resets on navigation, so the extension re-reports on every
  load and the manager re-applies. Branded Edge ignores `--load-extension` unless started with
  `--disable-features=DisableLoadExtensionCommandLineSwitch` (used only for testing with a scratch
  `--user-data-dir`); real users load it unpacked by hand.
- **Peek (M6).** `DesktopLayer.Peek()` raises all widgets to topmost and focuses the first one, so
  the existing foreground hook ends the peek as soon as another window is activated. Focusing an
  Edge window clears its topmost flag, which is fine because it is then the active window.
  Win+Shift+W is already taken on the dev machine; Win+Ctrl+W was free. A global hotkey steals
  the combination from every app, so keep the default on a Win combination.

1. **Layering: use the bottom-of-z-order strategy** (`DesktopLayer`). Top-level window at
   `HWND_BOTTOM`, pushed back down on every foreground change (one `SetWinEventHook`), made topmost
   while the desktop (`Progman`/`WorkerW`) is foreground so it shows on Win+D, un-minimised
   immediately. Parenting into the wallpaper `WorkerW` does not get clicks on Windows 11 24H2+
   (icons layer on top); parenting into `Progman` loses mouse-wheel input.
2. **Edge draws its own title bar inside the client area.** Removing `WS_CAPTION` does not hide it.
   The window is made bigger than the widget and clipped with `SetWindowRgn` to the page area
   (`Chrome_RenderWidgetHostHWND` rect; insets about l8 t36 r7 b8 px at 120 DPI).
3. **Chromium resets the window region when the window is resized** (and on some other events),
   which shows black bars around the widget. `WidgetHost.EnsureClip()` checks it, called every
   100 ms from `TrayApp` and on every supervisor tick. Don't remove this.
4. Edge runs all windows in one process: never match by PID. New windows are found by snapshot
   diff, so widgets launch **one at a time**. Tabbed Edge windows (title ends in "Microsoft Edge")
   are ignored.
5. Widget windows are tagged with a window property holding a global atom
   `EdgeWidgets:<config scope>:<widget id>` so a restarted manager re-adopts them, and a manager only
   touches windows of its own config.
6. `GetParent` returns the owner for re-parented popups; use `GetAncestor(GA_PARENT)`.
7. The single-instance mutex name must be stable across processes (`ConfigStore.Scope`, a SHA-256
   of the config path). `string.GetHashCode()` is randomised per process in .NET and caused two
   managers to run at once.
8. Page zoom has no API: `ZoomController` sends Ctrl+0 then Ctrl+-/= to the focused widget. Edge
   saves zoom **per site in the profile**, so it also zooms normal tabs of that site. Suggest a
   separate Edge profile for widgets if that matters.
9. Everything runs per-monitor DPI aware (v2); coordinates in config are physical pixels.

## Owner's preferences

- Stop for review after each milestone; ask before installing anything.
- Widgets are **locked** on the normal desktop (no dragging or resizing, so misclicks can't move
  them). Moving and resizing only in edit mode, opened from the manager (tray or settings window).
- Their Calendar setup: zoomed out, side panel closed, Day view.
- Pushes to GitHub need the owner's OK.

## Code map

| Path | What |
|---|---|
| `src/EdgeWidgets.Core/Launching` | `IBrowserLauncher`, `EdgeLauncher`, `EdgeProfiles` (reads Edge `Local State`) |
| `src/EdgeWidgets.Core/Windows` | `WindowFinder`, `WindowStyler` (strip, clip, opacity), `ZoomController` |
| `src/EdgeWidgets.Core/Layering` | `DesktopLayer` (the strategy in use); `LayerStrategies`/`DesktopHost` are M1 experiments |
| `src/EdgeWidgets.Core/Widgets` | `WidgetHost` (one widget: launch, adopt, attach, repair), `WidgetSupervisor`, `WidgetMarker` |
| `src/EdgeWidgets.Core/Config` | `WidgetDefinition`, `ConfigStore` (atomic save + `.bak`), `WidgetPresets` |
| `src/EdgeWidgets.App` | `EdgeWidgets.exe`: `TrayApp`, `MainWindow` (manager), `GalleryDialog`, `WidgetEditorDialog`, `EditOverlay`, autostart, icon |
| `src/EdgeWidgets.Spike` | M1 test harness (`selftest`, `manual`, `run`) |
| `tests/EdgeWidgets.Tests` | xUnit tests |

Config: `%APPDATA%\EdgeWidgets\config.json` (format in [README.md](README.md)), applied live on save.

## Build, run, test

```powershell
dotnet build EdgeWidgets.slnx
dotnet test EdgeWidgets.slnx
src\EdgeWidgets.App\bin\Debug\net10.0-windows\EdgeWidgets.exe            # add --settings to open the window
src\EdgeWidgets.App\bin\Debug\net10.0-windows\EdgeWidgets.exe --config <path>   # separate config for testing
src\EdgeWidgets.App\bin\Debug\net10.0-windows\EdgeWidgets.exe --snapshot-ui <dir>  # render dialogs to PNG
```

Since 0.12 the app targets `net10.0-windows` (.NET 8 support ended November 10, 2026). The dev machine
has the .NET 10 SDK and the .NET 10 desktop runtime. Quit the running manager before building, or its DLLs are locked.
