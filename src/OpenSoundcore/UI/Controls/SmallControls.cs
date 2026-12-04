using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using OpenSoundcore.Services;

namespace OpenSoundcore.UI.Controls;

/// <summary>Row of battery "chips" shown in the window header.</summary>
public sealed class BatteryStrip : Control
{
    private List<(string Label, int Percent, bool Charging)> _items = new();

    public BatteryStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                 | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        Height = LogicalToDeviceUnits(32);
    }

    public void SetItems(List<(string Label, int Percent, bool Charging)> items)
    {
        _items = items;
        Width = items.Count == 0 ? 0 : items.Count * LogicalToDeviceUnits(118);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        float x = 0;
        float chipW = LogicalToDeviceUnits(110), chipH = Height - 2;
        foreach (var (label, percent, charging) in _items)
        {
            var rect = new RectangleF(x, 1, chipW, chipH);
            using (var bg = new SolidBrush(Theme.Surface))
            using (var border = new Pen(Theme.Border))
            using (var path = Theme.RoundedRect(rect, chipH / 2))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }

            // battery glyph
            float bw = LogicalToDeviceUnits(22), bh = LogicalToDeviceUnits(11);
            var body = new RectangleF(rect.X + LogicalToDeviceUnits(10), rect.Y + (chipH - bh) / 2, bw, bh);
            var color = charging ? Theme.Accent : Theme.BatteryColor(percent);
            using (var pen = new Pen(Theme.SubtleText, 1.2f))
            using (var bodyPath = Theme.RoundedRect(body, 2.5f))
                g.DrawPath(pen, bodyPath);
            using (var tip = new SolidBrush(Theme.SubtleText))
                g.FillRectangle(tip, body.Right, body.Y + bh * 0.3f, 2, bh * 0.4f);
            var fill = new RectangleF(body.X + 2, body.Y + 2, Math.Max(1, (bw - 4) * percent / 100f), bh - 4);
            using (var fb = new SolidBrush(color)) g.FillRectangle(fb, fill);

            using var font = new Font(Font.FontFamily, Font.Size, FontStyle.Regular);
            using var brush = new SolidBrush(Theme.Text);
            var text = $"{label} {percent}%{(charging ? " ⚡" : "")}";
            var fmt = new StringFormat { LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, brush, new RectangleF(body.Right + LogicalToDeviceUnits(8), rect.Y, chipW, chipH), fmt);
            x += LogicalToDeviceUnits(118);
        }
    }
}

/// <summary>Text box that records a key combination.</summary>
public sealed class HotkeyBox : TextBox
{
    private Hotkey? _hotkey;

    public event EventHandler? HotkeyChanged;

    public HotkeyBox()
    {
        ReadOnly = true;
        ShortcutsEnabled = false;
        Cursor = Cursors.Hand;
        UpdateText();
    }

    public Hotkey? Hotkey
    {
        get => _hotkey;
        set
        {
            _hotkey = value;
            UpdateText();
        }
    }

    private void UpdateText() => Text = _hotkey?.ToString() ?? L.T("(not set)");

    protected override bool IsInputKey(Keys keyData) => true;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;
        var code = e.KeyCode;
        if (code is Keys.Escape or Keys.Back or Keys.Delete && !e.Control && !e.Alt && !e.Shift)
        {
            _hotkey = null;
            UpdateText();
            HotkeyChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (code is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
        {
            var mods = new List<string>();
            if (e.Control) mods.Add("Ctrl");
            if (e.Alt) mods.Add("Alt");
            if (e.Shift) mods.Add("Shift");
            if (IsWinDown()) mods.Add("Win");
            Text = mods.Count > 0 ? string.Join("+", mods) + "+…" : L.T("(not set)");
            return;
        }
        var candidate = Hotkey.FromKeyEvent(e, IsWinDown());
        if (!candidate.IsValid)
        {
            Text = L.T("Use Ctrl, Alt, Shift or Win");
            return;
        }
        _hotkey = candidate;
        UpdateText();
        HotkeyChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (!e.Control && !e.Alt && !e.Shift) UpdateText();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        UpdateText();
    }

    private static bool IsWinDown() => (GetKeyState(0x5B) & 0x8000) != 0 || (GetKeyState(0x5C) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);
}

/// <summary>Button showing a color swatch; opens a color dialog.</summary>
public sealed class ColorButton : Button
{
    private Color _color = Color.White;

    public event EventHandler? ColorChanged;

    public ColorButton()
    {
        Width = LogicalToDeviceUnits(120);
        Height = LogicalToDeviceUnits(30);
        TextAlign = ContentAlignment.MiddleRight;
    }

    public Color Color
    {
        get => _color;
        set
        {
            _color = value;
            Text = IconFactory.ToHtml(value);
            Invalidate();
        }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        using var dialog = new ColorDialog { Color = _color, FullOpen = true };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        Color = dialog.Color;
        ColorChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        base.OnPaint(pevent);
        int s = Height - LogicalToDeviceUnits(12);
        var rect = new Rectangle(LogicalToDeviceUnits(8), (Height - s) / 2, s * 2, s);
        using var brush = new SolidBrush(_color);
        using var pen = new Pen(Theme.Border);
        pevent.Graphics.FillRectangle(brush, rect);
        pevent.Graphics.DrawRectangle(pen, rect);
    }
}
