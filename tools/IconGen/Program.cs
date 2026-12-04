// Generates src/OpenSoundcore/Assets/app.ico: blue rounded badge with white headphones.
// Usage: dotnet run --project tools/IconGen -- <output.ico>
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

var output = args.Length > 0 ? args[0] : "app.ico";
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var pngs = sizes.Select(Render).ToList();

using var fs = File.Create(output);
using var w = new BinaryWriter(fs);
w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
int offset = 6 + 16 * sizes.Length;
for (int i = 0; i < sizes.Length; i++)
{
    int s = sizes[i];
    w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
    w.Write(pngs[i].Length); w.Write(offset);
    offset += pngs[i].Length;
}
foreach (var p in pngs) w.Write(p);
Console.WriteLine($"written {output}");

static byte[] Render(int size)
{
    using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp))
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        float s = size;
        using (var path = Rounded(new RectangleF(0, 0, s - 0.5f, s - 0.5f), s * 0.22f))
        using (var brush = new SolidBrush(Color.FromArgb(45, 127, 249)))
            g.FillPath(brush, path);
        float m = s * 0.18f, gs = s - 2 * m;
        using var pen = new Pen(Color.White, Math.Max(1.5f, gs * 0.11f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(pen, m + gs * 0.17f, m + gs * 0.12f, gs * 0.66f, gs * 0.70f, 180, 180);
        using var white = new SolidBrush(Color.White);
        using (var l = Rounded(new RectangleF(m + gs * 0.08f, m + gs * 0.46f, gs * 0.24f, gs * 0.42f), gs * 0.08f)) g.FillPath(white, l);
        using (var r = Rounded(new RectangleF(m + gs * 0.68f, m + gs * 0.46f, gs * 0.24f, gs * 0.42f), gs * 0.08f)) g.FillPath(white, r);
    }
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    return ms.ToArray();
}

static GraphicsPath Rounded(RectangleF r, float radius)
{
    var p = new GraphicsPath();
    float d = Math.Max(0.5f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
    p.AddArc(r.X, r.Y, d, d, 180, 90);
    p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
    p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
    p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
    p.CloseFigure();
    return p;
}
