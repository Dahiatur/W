# M1 feasibility spike: findings

Date: 2026-12-20. Machine: Windows 11 build 26300, Edge 159, one 1920x1200 monitor at 125% (120 DPI),
.NET 10 SDK building `net8.0-windows` (the .NET 8 desktop runtime was already installed).

## Recommendation

**Use strategy 2 (top-level window at the bottom of the z-order) as the default.** It is the only one
that passed every manual check: Win+D, staying behind other windows, mouse wheel scrolling, clicking,
typing, hidden from Alt-Tab and the taskbar.

Keep strategy 1b (child of the desktop icons window) as an option to revisit in M2. It handles Win+D
natively and clicking and typing work, but mouse wheel scrolling does not reach the page. Strategy 1a
(child of the wallpaper WorkerW, the classic approach) is not viable on current Windows 11.

## Results

| Check | 1a wallpaper WorkerW | 1b icons host (Progman) | 2 bottom + WinEvent hook |
|---|---|---|---|
| Frame removed, page area placed exactly | pass | pass | pass |
| Page keeps rendering | pass | pass | pass |
| Visible after Win+D | yes | yes | yes |
| Behind windows again after second Win+D | yes | yes | yes |
| Stays behind after clicking it then another window | n/a | yes | yes |
| Mouse click reaches the page | **no**: desktop icon layer is on top | yes | yes |
| Mouse wheel scrolls the page | not tested | **no** | yes |
| Typing (Calendar search box) | not tested | yes | yes |
| Missing from Alt-Tab | not tested | yes | yes |
| No taskbar button | not tested | answered "no", see note | yes |
| Self-repair (frame restored / parent lost) | pass | pass | pass |
| Restore to a normal Edge window afterwards | pass | pass | pass |
| Multi-monitor | not tested (one monitor) | not tested | not tested |

Automated results: [docs/m1/selftest-results.md](docs/m1/selftest-results.md). Manual answers were
collected with `EdgeWidgets.Spike manual`.

Note on 1b taskbar: the question was "Is there NO extra button?" and the answer was "n". The window had
`WS_EX_TOOLWINDOW` and no `WS_EX_APPWINDOW`, same as strategy 2 which answered "y", so this may be a
misread double negative. Re-check if 1b is revisited.

## What we learned

1. **App mode with the real profile works.** `msedge.exe --app=<url> --profile-directory="Default"`
   opened Calendar signed in. When Edge is already running, the launched process hands off and exits,
   so the window is found by snapshotting `Chrome_WidgetWin_1` windows of `msedge` before launch and
   waiting for a new one whose title matches. PID matching is useless, as expected.
2. **Removing `WS_CAPTION` does not remove Edge's title bar.** Edge draws its app title bar (icon,
   title, minimise/maximise/close) inside the client area. Fix: measure where the page HWND
   (`Chrome_RenderWidgetHostHWND`) sits inside the window (insets about left 8, top 36, right 7,
   bottom 8 px at 120 DPI), make the window that much bigger than the widget, and clip it with
   `SetWindowRgn` to the page area. A rounded region also gives rounded corners (DWM corner rounding
   does not apply once a region is set). The page HWND is hidden while the window is occluded, so the
   measurement must not filter on visibility, and the insets should be cached.
3. **Windows 11 24H2+ desktop layout.** `SHELLDLL_DefView` (icons) and the wallpaper `WorkerW` are now
   both children of `Progman`, with the wallpaper below the icons. Anything placed in the WorkerW is
   under the full-screen icon list view (`SysListView32`), which takes every click. The spike detects
   both the old and new layouts.
4. **Parenting into `Progman` above DefView** makes the widget part of the desktop: it survives Win+D
   with no extra code and gets clicks and keyboard input. Wheel input does not reach Chromium there.
   A possible M2 fix is a low-level mouse hook that forwards wheel events over the widget.
5. **`GetParent` lies for re-parented popups.** For a window without `WS_CHILD`, `GetParent` returns the
   owner, not the new parent, so the code uses `GetAncestor(GA_PARENT)`.
6. **Strategy 2 details.** `SetWindowPos(HWND_BOTTOM, SWP_NOACTIVATE)`, re-applied from a
   `SetWinEventHook` on foreground and minimise events. When the desktop (`Progman`/`WorkerW`) becomes
   foreground (Win+D or clicking the desktop), the widget is made topmost so it shows over the desktop;
   when any other window is activated, it goes back to not-topmost and to the bottom. Minimise is undone
   immediately.
7. **Chromium stops painting fully covered top-level windows** (native occlusion tracking). This is fine
   for strategy 2 since it repaints when shown, but it means automated screenshots of a covered widget
   come back blank.
8. **DPI.** The manager runs per-monitor DPI aware (v2), like Edge, so all coordinates are physical
   pixels. At 125% everything lined up to the pixel. Mixed-DPI multi-monitor is untested.
9. **Small widgets need a compact layout.** At 525x700 px Calendar shows its side panel and squeezes the
   grid, and the ☰ button is pushed out of view. Zooming out (Ctrl+-) brings it back, and with the side
   panel closed plus Day view it looks good. Caveat for M3: Edge stores zoom per site, so zooming the
   widget also zooms normal Calendar tabs in the same profile. Options are a dedicated profile for
   widgets, a different host or URL per widget, or CSS injection later.

## Not tested yet

- Multi-monitor and mixed DPI (only one monitor available).
- Explorer restart while a widget is attached (the code re-discovers the desktop windows, untested).
- Edge restart or crash (supervisor work, M2).
- Long-running stability of the WinEvent hook.

## How to re-run

```powershell
dotnet build EdgeWidgets.slnx
src\EdgeWidgets.Spike\bin\Debug\net8.0-windows\EdgeWidgets.Spike.exe selftest
src\EdgeWidgets.Spike\bin\Debug\net8.0-windows\EdgeWidgets.Spike.exe manual --attach
src\EdgeWidgets.Spike\bin\Debug\net8.0-windows\EdgeWidgets.Spike.exe run --strategy bottom --attach
```

Output goes to `spike-out\` next to the exe unless `--out` is given.
