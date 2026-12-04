using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace OpenSoundcore.UI;

/// <summary>Colors shared by custom-drawn controls. Follows the WinForms color mode.</summary>
public static class Theme
{
    public static bool IsDark => Application.IsDarkModeEnabled;

    public static Color Accent => Color.FromArgb(0x2D, 0x7F, 0xF9);
    public static Color AccentSoft => IsDark ? Color.FromArgb(0x23, 0x3A, 0x5E) : Color.FromArgb(0xDD, 0xEA, 0xFE);
    public static Color Window => IsDark ? Color.FromArgb(0x20, 0x20, 0x20) : Color.FromArgb(0xF7, 0xF7, 0xF7);
    public static Color Surface => IsDark ? Color.FromArgb(0x2B, 0x2B, 0x2B) : Color.White;
    public static Color Sidebar => IsDark ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.FromArgb(0xEE, 0xEE, 0xEE);
    public static Color Text => IsDark ? Color.FromArgb(0xF0, 0xF0, 0xF0) : Color.FromArgb(0x1B, 0x1B, 0x1B);
    public static Color SubtleText => IsDark ? Color.FromArgb(0xA8, 0xA8, 0xA8) : Color.FromArgb(0x66, 0x66, 0x66);
    public static Color Border => IsDark ? Color.FromArgb(0x44, 0x44, 0x44) : Color.FromArgb(0xD8, 0xD8, 0xD8);
    public static Color Grid => IsDark ? Color.FromArgb(0x3A, 0x3A, 0x3A) : Color.FromArgb(0xE4, 0xE4, 0xE4);
    public static Color Good => Color.FromArgb(0x2E, 0xB8, 0x5C);
    public static Color Warning => Color.FromArgb(0xF2, 0xA9, 0x00);
    public static Color Bad => Color.FromArgb(0xE5, 0x48, 0x4D);

    public static Color BatteryColor(int percent) => percent <= 20 ? Bad : percent <= 40 ? Warning : Good;

    /// <summary>True when the Windows taskbar uses the dark theme (affects tray icon color).</summary>
    public static bool IsTaskbarDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is not int light || light == 0;
        }
        catch
        {
            return true;
        }
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
