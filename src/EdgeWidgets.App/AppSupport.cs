using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace EdgeWidgets.App;

/// <summary>"Start with Windows" via the HKCU Run key.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "EdgeWidgets";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string s && s.Equals(Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(ValueName, Command);
        else k.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

/// <summary>The tray/window icon: a rounded tile with two small widget tiles, drawn at runtime.</summary>
internal static class AppIcon
{
    public static Icon Create(int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float s = size / 32f;
            using var bg = new SolidBrush(Color.FromArgb(0, 120, 212));
            g.FillPath(bg, Rounded(new RectangleF(1 * s, 1 * s, 30 * s, 30 * s), 7 * s));
            using var tile = new SolidBrush(Color.White);
            g.FillPath(tile, Rounded(new RectangleF(6 * s, 6 * s, 9 * s, 20 * s), 2.5f * s));
            g.FillPath(tile, Rounded(new RectangleF(17 * s, 6 * s, 9 * s, 9 * s), 2.5f * s));
            using var tile2 = new SolidBrush(Color.FromArgb(200, 255, 255, 255));
            g.FillPath(tile2, Rounded(new RectangleF(17 * s, 17 * s, 9 * s, 9 * s), 2.5f * s));
        }
        IntPtr h = bmp.GetHicon();
        return Icon.FromHandle(h);
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
