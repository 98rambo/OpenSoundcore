using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using OpenSoundcore.Services;

namespace OpenSoundcore.UI;

public enum TrayVisual { NoDevice, Disconnected, Connecting, Connected }

/// <summary>Draws the dynamic tray icons.</summary>
public static class IconFactory
{
    private static Icon? _appIcon;

    public static Icon AppIcon
    {
        get
        {
            if (_appIcon != null) return _appIcon;
            using var stream = typeof(IconFactory).Assembly.GetManifestResourceStream("app.ico");
            _appIcon = stream != null ? new Icon(stream) : SystemIcons.Application;
            return _appIcon;
        }
    }

    public static int TraySize => Math.Max(16, SystemInformation.SmallIconSize.Width);

    public static Icon TrayIcon(TrayVisual visual, int? battery, bool charging)
    {
        int size = TraySize;
        bool darkTaskbar = Config.Current.TrayIconColor switch
        {
            "light" => false,
            "dark" => true,
            _ => Theme.IsTaskbarDark(),
        };
        var fg = darkTaskbar ? Color.White : Color.FromArgb(0x1E, 0x1E, 0x1E);
        int alpha = visual switch
        {
            TrayVisual.Connected => 255,
            TrayVisual.Connecting => 200,
            _ => 110,
        };

        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            bool showBar = visual == TrayVisual.Connected && battery != null && Config.Current.TrayShowBatteryBar;
            float glyphHeight = showBar ? size * 0.80f : size;
            DrawHeadphones(g, new RectangleF(0, 0, size, glyphHeight), Color.FromArgb(alpha, fg));

            if (showBar)
            {
                float barH = Math.Max(3, size * 0.16f);
                var bar = new RectangleF(size * 0.06f, size - barH - 0.5f, size * 0.88f, barH);
                using (var back = new SolidBrush(Color.FromArgb(darkTaskbar ? 90 : 70, fg)))
                using (var path = Theme.RoundedRect(bar, barH / 2))
                    g.FillPath(back, path);
                float w = bar.Width * Math.Clamp(battery!.Value, 0, 100) / 100f;
                if (w > 0)
                {
                    var fill = new RectangleF(bar.X, bar.Y, Math.Max(w, barH), bar.Height);
                    using var brush = new SolidBrush(charging ? Theme.Accent : Theme.BatteryColor(battery.Value));
                    using var path = Theme.RoundedRect(fill, barH / 2);
                    g.FillPath(brush, path);
                }
            }

            if (visual == TrayVisual.Connecting)
            {
                float r = Math.Max(2, size * 0.09f);
                using var brush = new SolidBrush(Theme.Accent);
                for (int i = 0; i < 3; i++)
                    g.FillEllipse(brush, size * 0.28f + i * r * 2.4f, size - r * 2 - 1, r * 2, r * 2);
            }
            else if (visual == TrayVisual.NoDevice)
            {
                float r = Math.Max(3, size * 0.16f);
                using var brush = new SolidBrush(Theme.Warning);
                g.FillEllipse(brush, size - r * 2 - 0.5f, size - r * 2 - 0.5f, r * 2, r * 2);
            }
        }
        return ToIcon(bmp);
    }

    public static void DrawHeadphones(Graphics g, RectangleF r, Color color)
    {
        float s = Math.Min(r.Width, r.Height);
        float ox = r.X + (r.Width - s) / 2, oy = r.Y + (r.Height - s) / 2;
        using var pen = new Pen(color, Math.Max(1.6f, s * 0.11f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(pen, ox + s * 0.17f, oy + s * 0.12f, s * 0.66f, s * 0.70f, 180, 180);
        using var brush = new SolidBrush(color);
        using (var left = Theme.RoundedRect(new RectangleF(ox + s * 0.08f, oy + s * 0.46f, s * 0.24f, s * 0.42f), s * 0.08f))
            g.FillPath(brush, left);
        using (var right = Theme.RoundedRect(new RectangleF(ox + s * 0.68f, oy + s * 0.46f, s * 0.24f, s * 0.42f), s * 0.08f))
            g.FillPath(brush, right);
    }

    /// <summary>Numeric battery icon ("85") used by the optional per-earbud tray icons.</summary>
    public static Icon NumberIcon(int value)
    {
        var c = Config.Current;
        int size = TraySize;
        var textColor = ParseColor(c.TrayBatteryTextColor, Color.White);
        var backColor = ParseColor(c.TrayBatteryBackColor, Theme.Accent);
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            if (!c.TrayBatteryTransparent)
            {
                using var brush = new SolidBrush(backColor);
                using var path = Theme.RoundedRect(new RectangleF(0, 0, size, size), size * 0.2f);
                g.FillPath(brush, path);
            }
            var text = Math.Clamp(value, 0, 100).ToString();
            var style = c.TrayBatteryBold ? FontStyle.Bold : FontStyle.Regular;
            float fontSize = FitFont(g, text, style, size) * Math.Clamp(c.TrayBatteryTextSize, 50, 100) / 100f;
            using var font = new Font("Segoe UI", Math.Max(4, fontSize), style, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(textColor);
            using var format = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
            };
            g.DrawString(text, font, textBrush, new RectangleF(-2, 0, size + 4, size + 1), format);
        }
        return ToIcon(bmp);
    }

    private static float FitFont(Graphics g, string text, FontStyle style, int size)
    {
        float best = 4;
        for (float f = 4; f <= size * 1.2f; f += 0.5f)
        {
            using var font = new Font("Segoe UI", f, style, GraphicsUnit.Pixel);
            var measured = g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic);
            if (measured.Width > size * 1.02f || measured.Height > size * 1.05f) break;
            best = f;
        }
        return best;
    }

    public static Color ParseColor(string? text, Color fallback)
    {
        try
        {
            return string.IsNullOrWhiteSpace(text) ? fallback : ColorTranslator.FromHtml(text);
        }
        catch
        {
            return fallback;
        }
    }

    public static string ToHtml(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Icon ToIcon(Bitmap bmp)
    {
        IntPtr handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
