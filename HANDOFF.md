# EdgeWidgets handoff

Status on 2026-12-21: **M1, M2 and M3 are done and pushed** (`main` on https://github.com/Dahiatur/W).
**M4 is next.** The owner wants work to **stop for their review after each milestone**.

## Goal

Turn web apps (Google Calendar, Tasks, Keep, Gmail, ...) into Android-style widgets on the Windows
desktop, using the user's real Microsoft Edge profile so they stay signed in.

Approach (decided): each widget is an Edge app-mode window
(`msedge.exe --app=<url> --profile-directory="<Profile>"`). A C# .NET 8 WinForms tray app (the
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
| M4 | Polish: rounded corners, per-monitor DPI and multi-monitor layouts, presets, logging, installer | **Next** |

### M4 to do

- **Multi-monitor and mixed DPI.** Never tested (dev machine has one 1920x1200 screen at 125%).
  Check widgets on a second monitor, moving between monitors in edit mode, monitors being
  unplugged (widget off-screen: move it back onto a visible screen), DPI change of a monitor.
  `WidgetDefinition.Monitor` is stored but not used yet.
- **Logging.** A basic file log exists (`%APPDATA%\EdgeWidgets\logs\edgewidgets.log`, one 1 MB
  rollover). Consider levels, an unhandled-exception handler that logs and keeps the manager alive,
  and Edge version in the log header.
- **Installer.** MSIX or Inno Setup; publish self-contained or require the .NET 8 desktop runtime.
  Autostart currently writes the exe path to `HKCU\...\Run`, so an install location must be stable.
- **Presets.** Calendar (day, schedule), Tasks, Keep, Gmail exist in `WidgetPreset.All`. Possibly
  more, plus better default sizes/zoom.
- **Optional:** `refreshMinutes` (stored, not implemented; posted keystrokes don't reach Chromium,
  `SendInput` needs focus), compact CSS or mobile layouts, shadow.
- Known nits: the 1b "icons host" layering and the M1 spike harness can stay as they are.

## Key findings (read before changing window code)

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
| `src/EdgeWidgets.App` | `EdgeWidgets.exe`: `TrayApp`, `ManagerForm`, `WidgetEditorDialog`, `EditOverlay`, autostart, icon |
| `src/EdgeWidgets.Spike` | M1 test harness (`selftest`, `manual`, `run`) |
| `tests/EdgeWidgets.Tests` | xUnit tests |

Config: `%APPDATA%\EdgeWidgets\config.json` (format in [README.md](README.md)), applied live on save.

## Build, run, test

```powershell
dotnet build EdgeWidgets.slnx
dotnet test EdgeWidgets.slnx
src\EdgeWidgets.App\bin\Debug\net8.0-windows\EdgeWidgets.exe            # add --settings to open the window
src\EdgeWidgets.App\bin\Debug\net8.0-windows\EdgeWidgets.exe --config <path>   # separate config for testing
src\EdgeWidgets.App\bin\Debug\net8.0-windows\EdgeWidgets.exe --snapshot-ui <dir>  # render dialogs to PNG
```

The dev machine has only the .NET 10 SDK; it builds `net8.0-windows` fine and the .NET 8 desktop
runtime is installed. Quit the running manager before building, or its DLLs are locked.
