using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

const string outputDir = "../Resources";
const string outputFile = "app.ico";

Directory.CreateDirectory(outputDir);

var sizes = new[] { 16, 32, 256 };
var bitmaps = new Bitmap[sizes.Length];

for (int i = 0; i < sizes.Length; i++)
{
    bitmaps[i] = DrawIcon(sizes[i]);
}

SaveAsIcon(bitmaps, Path.Combine(outputDir, outputFile));
Console.WriteLine($"Icon saved to {Path.GetFullPath(Path.Combine(outputDir, outputFile))}");

// ── Drawing ──────────────────────────────────────────

static Bitmap DrawIcon(int size)
{
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

    float scale = size / 256f;
    float cornerRadius = 32f * scale;

    // ── 下层浅蓝菱形 ──
    DrawDiamond(g, size, scale, cornerRadius,
        Color.FromArgb(96, 205, 255), // #60CDFF
        -15f,
        offsetRatio: 0.15f);

    // ── 上层深蓝菱形 ──
    DrawDiamond(g, size, scale, cornerRadius,
        Color.FromArgb(0, 120, 212), // #0078D4
        15f,
        offsetRatio: -0.15f);

    return bmp;
}

static void DrawDiamond(Graphics g, int size, float scale, float r,
    Color fillColor, float rotation, float offsetRatio)
{
    float margin = 40f * scale;
    float offset = size * offsetRatio;
    float rectW = size - 2 * margin;
    float rectH = size - 2 * margin;
    float rectX = margin + offset;
    float rectY = margin + offset;

    float cx = rectX + rectW / 2f;
    float cy = rectY + rectH / 2f;

    using var path = CreateRoundedRect(rectX, rectY, rectW, rectH, r);

    var state = g.Save();
    g.TranslateTransform(cx, cy);
    g.RotateTransform(rotation);
    g.TranslateTransform(-cx, -cy);

    using var brush = new SolidBrush(fillColor);
    g.FillPath(brush, path);

    // IP 文字
    float fontSize = 68f * scale;
    using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
    using var textBrush = new SolidBrush(Color.White);
    using var sf = new StringFormat
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center
    };
    var textRect = new RectangleF(rectX, rectY, rectW, rectH);
    g.DrawString("IP", font, textBrush, textRect, sf);

    g.Restore(state);
}

static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
{
    var path = new GraphicsPath();
    float d = r * 2f;
    path.AddArc(x, y, d, d, 180, 90);
    path.AddArc(x + w - d, y, d, d, 270, 90);
    path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
    path.AddArc(x, y + h - d, d, d, 90, 90);
    path.CloseFigure();
    return path;
}

// ── ICO 写入 ─────────────────────────────────────────

static void SaveAsIcon(Bitmap[] images, string filePath)
{
    using var fs = new FileStream(filePath, FileMode.Create);
    using var bw = new BinaryWriter(fs);

    // ICO header: reserved(2) + type(2) + count(2)
    bw.Write((short)0);
    bw.Write((short)1);
    bw.Write((short)images.Length);

    // 先编码 PNG
    byte[][] pngData = new byte[images.Length][];
    for (int i = 0; i < images.Length; i++)
    {
        using var ms = new MemoryStream();
        images[i].Save(ms, ImageFormat.Png);
        pngData[i] = ms.ToArray();
    }

    // 计算偏移
    int dataOffset = 6 + 16 * images.Length;

    // 写目录项
    for (int i = 0; i < images.Length; i++)
    {
        int w = images[i].Width;
        int h = images[i].Height;
        bw.Write((byte)(w >= 256 ? 0 : w));
        bw.Write((byte)(h >= 256 ? 0 : h));
        bw.Write((byte)0);      // palette count
        bw.Write((byte)0);      // reserved
        bw.Write((short)1);     // color planes
        bw.Write((short)32);    // bits per pixel
        bw.Write(pngData[i].Length);
        bw.Write(dataOffset);
        dataOffset += pngData[i].Length;
    }

    // 写 PNG 数据
    for (int i = 0; i < images.Length; i++)
        bw.Write(pngData[i]);
}
