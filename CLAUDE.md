# EdgeWidgets

Windows desktop widgets made from Edge app-mode windows, run by a C# .NET 10 WinForms tray manager.
Read [HANDOFF.md](HANDOFF.md) first: it has the milestone status, what's next, and findings about
Edge/Win32 behaviour that the code depends on. [FINDINGS.md](FINDINGS.md) has the M1 spike results,
[README.md](README.md) the user-facing behaviour and config format.

## Working rules

- Work milestone by milestone and **stop for the owner's review after each one**.
- Ask before installing anything (SDKs, tools, packages beyond NuGet restore).
- Widgets stay locked outside edit mode. Don't add dragging or resizing on the normal desktop.
- Pushing to GitHub needs the owner's OK.
- Keep the browser launcher behind `IBrowserLauncher`.

## Commands

```powershell
dotnet build EdgeWidgets.slnx
dotnet test EdgeWidgets.slnx
src\EdgeWidgets.App\bin\Debug\net10.0-windows\EdgeWidgets.exe
```

Quit the running EdgeWidgets manager (tray > Quit) before building, or the DLLs are locked. Test
with `--config <path>` to keep the owner's real `%APPDATA%\EdgeWidgets\config.json` untouched.

## Gotchas

- Don't remove `WidgetHost.EnsureClip()` or its 100 ms timer: Chromium drops the window region on
  resize and the black frame comes back.
- Never identify Edge windows by PID; launch widgets one at a time (snapshot diff).
- Coordinates are physical pixels; the app is per-monitor DPI aware v2.
- Don't use `string.GetHashCode()` for anything that must match across processes.
