using System.Runtime.InteropServices;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Windows;

/// <summary>
/// Sets page zoom in an Edge window by sending Ctrl+0 then Ctrl+- / Ctrl+= presses, the same as
/// the user would. There is no API for another process's zoom. Edge stores zoom per site in the
/// profile, so it also applies to normal tabs of that site in the same profile.
/// <para>Must be called while this process is in the foreground (e.g. right after the user
/// clicked OK in a dialog), otherwise Windows will not let us focus the widget.</para>
/// </summary>
public static class ZoomController
{
    /// <summary>Chromium's zoom steps.</summary>
    public static readonly double[] Steps =
        { 0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0 };

    public static double Snap(double zoom) => Steps.OrderBy(s => Math.Abs(s - zoom)).First();

    /// <summary>Number of presses from 100%: negative = zoom out.</summary>
    public static int PressesFor(double zoom) => Array.IndexOf(Steps, Snap(zoom)) - Array.IndexOf(Steps, 1.0);

    public static bool Apply(IntPtr hwnd, double zoom)
    {
        IntPtr previous = GetForegroundWindow();
        if (previous != hwnd && !SetForegroundWindow(hwnd)) return false;
        Thread.Sleep(120);
        if (GetForegroundWindow() != hwnd) return false;

        int presses = PressesFor(zoom);
        CtrlKey(VK_0);
        ushort key = presses < 0 ? VK_OEM_MINUS : VK_OEM_PLUS;
        for (int i = 0; i < Math.Abs(presses); i++)
        {
            Thread.Sleep(60);
            CtrlKey(key);
        }
        Thread.Sleep(120);
        if (previous != IntPtr.Zero && previous != hwnd && IsWindow(previous)) SetForegroundWindow(previous);
        return true;
    }

    /// <summary>Reloads the page by briefly focusing the widget, sending F5, and restoring focus.</summary>
    public static bool Reload(IntPtr hwnd)
    {
        IntPtr previous = GetForegroundWindow();
        if (!SetForegroundWindow(hwnd)) return false;
        Thread.Sleep(80);
        if (GetForegroundWindow() != hwnd) return false;

        var seq = new[] { Key(VK_F5, false), Key(VK_F5, true) };
        SendInput((uint)seq.Length, seq, Marshal.SizeOf<INPUT>());
        Thread.Sleep(80);
        if (previous != IntPtr.Zero && previous != hwnd && IsWindow(previous)) SetForegroundWindow(previous);
        return true;
    }

    private const ushort VK_CONTROL = 0x11, VK_0 = 0x30, VK_F5 = 0x74, VK_OEM_PLUS = 0xBB, VK_OEM_MINUS = 0xBD;
    private const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint n, INPUT[] inputs, int size);

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 },
    };

    private static void CtrlKey(ushort vk)
    {
        var seq = new[] { Key(VK_CONTROL, false), Key(vk, false), Key(vk, true), Key(VK_CONTROL, true) };
        SendInput((uint)seq.Length, seq, Marshal.SizeOf<INPUT>());
    }
}
