using System.Drawing.Drawing2D;
using OpenSoundcore.Protocol;
using OpenSoundcore.Services;

namespace OpenSoundcore.UI.Controls;

/// <summary>Interactive 8-band equalizer curve (values in tenths of dB).</summary>
public sealed class EqualizerGraph : Control
{
    private short[] _values = new short[8];
    private int _drag = -1;
    private int _hover = -1;

    public short Minimum { get; set; } = VSeries.UiMinVolume;
    public short Maximum { get; set; } = VSeries.UiMaxVolume;
    public bool Muted { get; set; }

    /// <summary>Raised while the user edits the curve.</summary>
    public event EventHandler? ValuesChanged;

    public EqualizerGraph()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                 | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Height = LogicalToDeviceUnits(240);
        Cursor = Cursors.Hand;
    }

    public short[] Values
    {
        get => (short[])_values.Clone();
        set
        {
            var v = new short[8];
            for (int i = 0; i < 8 && i < value.Length; i++) v[i] = value[i];
            _values = v;
            Invalidate();
        }
    }

    private RectangleF PlotArea
    {
        get
        {
            float left = LogicalToDeviceUnits(44), right = LogicalToDeviceUnits(16);
            float top = LogicalToDeviceUnits(28), bottom = LogicalToDeviceUnits(28);
            return new RectangleF(left, top, Math.Max(10, Width - left - right), Math.Max(10, Height - top - bottom));
        }
    }

    /// <summary>Horizontal gap between the plot edges and the outer bands, so points don't touch the axis labels.</summary>
    private float BandInset => LogicalToDeviceUnits(22);

    private float X(int band)
    {
        var p = PlotArea;
        return p.X + BandInset + (p.Width - 2 * BandInset) * band / 7f;
    }

    private float Y(float value)
    {
        var p = PlotArea;
        return p.Y + p.Height * (Maximum - value) / (Maximum - Minimum);
    }

    private short ValueAt(float y)
    {
        var p = PlotArea;
        float v = Maximum - (y - p.Y) / p.Height * (Maximum - Minimum);
        return (short)Math.Clamp(Math.Round(v), Minimum, Maximum);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Window);

        using (var bg = new SolidBrush(Theme.Surface))
        using (var border = new Pen(Theme.Border))
        using (var path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), LogicalToDeviceUnits(8)))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        var plot = PlotArea;
        using var small = new Font(Font.FontFamily, Font.Size * 0.85f);
        using var gridPen = new Pen(Theme.Grid);
        using var zeroPen = new Pen(Theme.Border, 1.5f);
        using var textBrush = new SolidBrush(Theme.SubtleText);
        var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        float half = LogicalToDeviceUnits(10), wide = LogicalToDeviceUnits(30), gap = LogicalToDeviceUnits(6);
        int step = Maximum - Minimum >= 100 ? 30 : 20;
        for (int v = (Minimum / step) * step; v <= Maximum; v += step)
        {
            float y = Y(v);
            g.DrawLine(v == 0 ? zeroPen : gridPen, plot.Left, y, plot.Right, y);
            g.DrawString($"{v / 10.0:+0;-0;0}", small, textBrush, new RectangleF(0, y - half, plot.Left - gap, 2 * half), right);
        }

        for (int i = 0; i < 8; i++)
        {
            float x = X(i);
            g.DrawLine(gridPen, x, plot.Top, x, plot.Bottom);
            var hz = VSeries.BandHz[i];
            var label = hz >= 1000 ? $"{hz / 1000.0:0.#}k" : hz.ToString();
            g.DrawString(label, small, textBrush, new RectangleF(x - wide, plot.Bottom + gap / 2, 2 * wide, 2 * half), center);
        }

        var points = Enumerable.Range(0, 8).Select(i => new PointF(X(i), Y(_values[i]))).ToArray();
        var accent = Muted ? Theme.SubtleText : Theme.Accent;

        using (var fillPath = new GraphicsPath())
        {
            fillPath.AddLine(points[0].X, Y(0), points[0].X, points[0].Y);
            fillPath.AddCurve(points, 0.4f);
            fillPath.AddLine(points[^1].X, points[^1].Y, points[^1].X, Y(0));
            fillPath.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(Muted ? 25 : 45, accent));
            g.FillPath(fill, fillPath);
        }
        using (var pen = new Pen(accent, LogicalToDeviceUnits(3)) { LineJoin = LineJoin.Round })
            g.DrawCurve(pen, points, 0.4f);

        using var valueFont = new Font(Font.FontFamily, Font.Size * 0.85f, FontStyle.Bold);
        for (int i = 0; i < 8; i++)
        {
            float r = LogicalToDeviceUnits(i == _drag || i == _hover ? 7 : 5);
            using var dot = new SolidBrush(i == _drag ? Theme.Accent : Theme.Surface);
            using var ring = new Pen(accent, LogicalToDeviceUnits(2));
            g.FillEllipse(dot, points[i].X - r, points[i].Y - r, r * 2, r * 2);
            g.DrawEllipse(ring, points[i].X - r, points[i].Y - r, r * 2, r * 2);
            using var vb = new SolidBrush(i == _drag || i == _hover ? Theme.Text : Theme.SubtleText);
            g.DrawString($"{_values[i] / 10.0:+0.0;-0.0;0.0}", valueFont, vb, new RectangleF(points[i].X - wide, gap / 2, 2 * wide, 2 * half), center);
        }
    }

    private int BandAt(Point location)
    {
        int best = -1;
        float bestDistance = LogicalToDeviceUnits(28);
        for (int i = 0; i < 8; i++)
        {
            float d = Math.Abs(location.X - X(i));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }
        return best;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left) return;
        _drag = BandAt(e.Location);
        if (_drag >= 0) SetBand(_drag, ValueAt(e.Y));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag >= 0)
        {
            SetBand(_drag, ValueAt(e.Y));
            return;
        }
        int hover = BandAt(e.Location);
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = -1;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        int band = BandAt(e.Location);
        if (band >= 0) SetBand(band, 0);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int band = _hover >= 0 ? _hover : BandAt(e.Location);
        if (band < 0) return;
        int step = ModifierKeys.HasFlag(Keys.Shift) ? 1 : 5;
        SetBand(band, (short)Math.Clamp(_values[band] + Math.Sign(e.Delta) * step, Minimum, Maximum));
    }

    private void SetBand(int band, short value)
    {
        if (_values[band] == value) return;
        _values[band] = value;
        Invalidate();
        ValuesChanged?.Invoke(this, EventArgs.Empty);
    }

    public string Describe() => string.Join(", ", _values.Select((v, i) => $"{VSeries.BandHz[i]} Hz {v / 10.0:+0.0;-0.0;0}"))
                                + " " + L.T("dB");
}
