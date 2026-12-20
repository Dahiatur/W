using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Layering;

/// <summary>
/// The explorer windows that make up the desktop.
/// <para>
/// Classic layout (Windows 10, Windows 11 before 24H2), after Progman gets message 0x052C:
/// top-level WorkerW (holds SHELLDLL_DefView = icons) then a second top-level WorkerW
/// (wallpaper), then Progman.
/// </para>
/// <para>
/// New layout (Windows 11 24H2 and later): Progman holds SHELLDLL_DefView and a child
/// WorkerW (wallpaper) below it.
/// </para>
/// </summary>
public sealed record DesktopHost(
    IntPtr Progman,
    IntPtr IconsHost,     // parent of SHELLDLL_DefView
    IntPtr DefView,       // SHELLDLL_DefView
    IntPtr WallpaperHost, // WorkerW drawn under the icons, or Zero if none
    bool NewLayout)
{
    private const uint SpawnWorkerWMessage = 0x052C;

    public static DesktopHost Discover()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) throw new InvalidOperationException("Progman window not found (is Explorer running?).");

        // Ask Progman to create the wallpaper WorkerW. Both argument forms are used in the wild;
        // they are harmless if the WorkerW already exists.
        SendMessageTimeout(progman, SpawnWorkerWMessage, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);
        SendMessageTimeout(progman, SpawnWorkerWMessage, new IntPtr(0xD), new IntPtr(1), SMTO_NORMAL, 1000, out _);

        // New layout: DefView and WorkerW are children of Progman.
        IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
        {
            IntPtr childWorkerW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            return new DesktopHost(progman, progman, defView, childWorkerW, NewLayout: childWorkerW != IntPtr.Zero);
        }

        // Classic layout: find the top-level WorkerW holding DefView; the wallpaper WorkerW is
        // the next top-level WorkerW after it.
        IntPtr iconsHost = IntPtr.Zero, wallpaper = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            IntPtr dv = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (dv == IntPtr.Zero) return true;
            iconsHost = h;
            defView = dv;
            wallpaper = FindWindowEx(IntPtr.Zero, h, "WorkerW", null);
            return false;
        }, IntPtr.Zero);

        if (iconsHost == IntPtr.Zero) throw new InvalidOperationException("SHELLDLL_DefView not found.");
        return new DesktopHost(progman, iconsHost, defView, wallpaper, NewLayout: false);
    }

    public override string ToString() =>
        $"Progman=0x{Progman:X} IconsHost=0x{IconsHost:X} ({ClassOf(IconsHost)}) DefView=0x{DefView:X} " +
        $"WallpaperHost=0x{WallpaperHost:X} NewLayout={NewLayout}";
}
