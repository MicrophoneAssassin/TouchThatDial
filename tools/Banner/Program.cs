// Draws an intentionally crude "MS Paint" banner: classic 16-colour palette, no anti-aliasing,
// Comic Sans, airbrush dots, wobbly hand-drawn lines. Drawn at 640x200 and scaled 2x nearest-neighbour.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

const int W = 640, H = 200, Scale = 2;
string output = args.Length > 0 ? args[0] : "banner.png";

// Classic Paint palette
Color Black = C(0x000000), Gray = C(0x808080), Maroon = C(0x800000), Olive = C(0x808000),
      Green = C(0x008000), Teal = C(0x008080), Navy = C(0x000080), Purple = C(0x800080),
      White = C(0xFFFFFF), Silver = C(0xC0C0C0), Red = C(0xFF0000), Yellow = C(0xFFFF00),
      Lime = C(0x00FF00), Aqua = C(0x00FFFF), Blue = C(0x0000FF), Fuchsia = C(0xFF00FF);

var rng = new Random(1995);
using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
using var g = Graphics.FromImage(bmp);
g.SmoothingMode = SmoothingMode.None;
g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
g.PixelOffsetMode = PixelOffsetMode.None;

// Sky + lumpy grass, flat bucket-fill colours
g.Clear(Aqua);
var hills = new List<Point> { new(0, H) };
for (int x = 0; x <= W; x += 20) hills.Add(new Point(x, 168 + (int)(Math.Sin(x / 37.0) * 6) + rng.Next(-2, 3)));
hills.Add(new Point(W, H));
g.FillPolygon(new SolidBrush(Lime), hills.ToArray());
g.DrawLines(new Pen(Green, 1), hills.Skip(1).Take(hills.Count - 2).ToArray());

// A cloud made of overlapping circles, the Paint way
foreach (var (cx, cy, r) in new[] { (540, 40, 14), (556, 32, 16), (574, 40, 13), (560, 46, 12) })
    g.FillEllipse(Brushes.White, cx - r, cy - r, r * 2, r * 2);

// Smiling sun, top-left, with wobbly rays
g.FillEllipse(new SolidBrush(Yellow), 14, 10, 44, 44);
g.DrawEllipse(new Pen(Black, 1), 14, 10, 44, 44);
for (int i = 0; i < 10; i++)
{
    double a = i * Math.PI / 5;
    Wobbly(new Pen(Olive, 2), 36 + Math.Cos(a) * 27, 32 + Math.Sin(a) * 27, 36 + Math.Cos(a) * 38, 32 + Math.Sin(a) * 38);
}
g.FillRectangle(Brushes.Black, 28, 25, 3, 4);
g.FillRectangle(Brushes.Black, 41, 25, 3, 4);
g.DrawArc(new Pen(Black, 1), 27, 26, 18, 14, 20, 140);

// Airbrush splotches
Airbrush(Yellow, 110, 30, 14, 90);
Airbrush(Fuchsia, 600, 150, 12, 70);
Airbrush(White, 470, 20, 10, 50);
Airbrush(Red, 40, 150, 10, 50);

// Title: every letter a different colour, chunky black outline
using (var titleFont = new Font("Comic Sans MS", 30, FontStyle.Bold, GraphicsUnit.Pixel))
{
    string title = "TOUCH THAT DIAL";
    Color[] colours = { Red, Blue, Lime, Fuchsia, Yellow, Aqua, Red, Blue, Lime, Fuchsia, Yellow, Aqua, Red, Blue, Lime };
    var widths = title.Select(ch => ch == ' ' ? 12f : g.MeasureString(ch.ToString(), titleFont, PointF.Empty, StringFormat.GenericTypographic).Width + 1).ToArray();
    float x = (W - widths.Sum()) / 2f;
    for (int i = 0; i < title.Length; i++)
    {
        float y = 6 + rng.Next(-3, 4); // bouncy baseline
        if (title[i] != ' ') Outlined(title[i].ToString(), titleFont, colours[i], x, y, 2);
        x += widths[i];
    }
}

// The knob
const int kx = 320, ky = 112, kr = 36;
g.FillEllipse(new SolidBrush(Gray), kx - kr + 4, ky - kr + 4, kr * 2, kr * 2); // drop "shadow"
g.FillEllipse(new SolidBrush(Silver), kx - kr, ky - kr, kr * 2, kr * 2);
g.DrawEllipse(new Pen(Black, 2), kx - kr, ky - kr, kr * 2, kr * 2);
g.DrawEllipse(new Pen(White, 1), kx - kr + 6, ky - kr + 6, kr * 2 - 12, kr * 2 - 12);
for (int i = -4; i <= 4; i++)
{
    double a = (-90 + i * 33.75) * Math.PI / 180;
    g.DrawLine(new Pen(Black, 2), (float)(kx + Math.Cos(a) * (kr + 4)), (float)(ky + Math.Sin(a) * (kr + 4)),
        (float)(kx + Math.Cos(a) * (kr + 10)), (float)(ky + Math.Sin(a) * (kr + 10)));
}
double pa = (-90 - 40) * Math.PI / 180; // turned a bit toward GAME
g.DrawLine(new Pen(Red, 5), kx, ky, (float)(kx + Math.Cos(pa) * (kr - 6)), (float)(ky + Math.Sin(pa) * (kr - 6)));
g.FillEllipse(Brushes.Black, kx - 4, ky - 4, 8, 8);

// Hand-drawn arrows out to each side
Arrow(Navy, 272, 118, 200, 112, left: true);
Arrow(Purple, 368, 118, 440, 112, left: false);

using var labelFont = new Font("Comic Sans MS", 26, FontStyle.Bold, GraphicsUnit.Pixel);
using var smallFont = new Font("Comic Sans MS", 13, FontStyle.Regular, GraphicsUnit.Pixel);
using var tinyFont = new Font("Comic Sans MS", 11, FontStyle.Bold, GraphicsUnit.Pixel);

// GAME side: a lumpy controller doodle
Outlined("GAME", labelFont, Blue, 88, 96, 2);
g.FillRectangle(new SolidBrush(Purple), 104, 60, 50, 24);
g.FillEllipse(new SolidBrush(Purple), 94, 60, 24, 30);
g.FillEllipse(new SolidBrush(Purple), 140, 60, 24, 30);
g.DrawRectangle(new Pen(Black, 1), 104, 60, 50, 24);
g.FillRectangle(Brushes.White, 108, 68, 12, 4);
g.FillRectangle(Brushes.White, 112, 64, 4, 12);
g.FillEllipse(new SolidBrush(Red), 140, 64, 6, 6);
g.FillEllipse(new SolidBrush(Lime), 146, 70, 6, 6);

// CHAT side: speech bubble
g.FillPolygon(Brushes.White, new Point[] { new(492, 84), new(484, 100), new(504, 86) });
g.FillEllipse(Brushes.White, 470, 46, 92, 44);
g.DrawEllipse(new Pen(Black, 2), 470, 46, 92, 44);
g.DrawLines(new Pen(Black, 2), new Point[] { new(490, 86), new(484, 100), new(502, 88) });
g.FillRectangle(Brushes.White, 489, 84, 12, 4);
g.DrawString("gg ez", smallFont, Brushes.Black, 494, 58);
Outlined("CHAT", labelFont, Fuchsia, 470, 104, 2);

// Little captions in the grass
g.DrawString("game/chat mixer 4 ur volume knob!!1", smallFont, Brushes.Black, 196, 170);
g.DrawString("no drivers lol", tinyFont, new SolidBrush(Maroon), 548, 182);
g.DrawString("<-- turn me", tinyFont, new SolidBrush(Navy), 364, 140);

// Upscale with hard pixels and save
using var big = new Bitmap(W * Scale, H * Scale, PixelFormat.Format32bppArgb);
using (var bg = Graphics.FromImage(big))
{
    bg.InterpolationMode = InterpolationMode.NearestNeighbor;
    bg.PixelOffsetMode = PixelOffsetMode.Half;
    bg.DrawImage(bmp, new Rectangle(0, 0, W * Scale, H * Scale));
}
big.Save(output, ImageFormat.Png);
Console.WriteLine($"Saved {output} ({W * Scale}x{H * Scale})");

// ---- helpers --------------------------------------------------------------------
static Color C(int rgb) => Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

void Outlined(string text, Font font, Color fill, float x, float y, int thickness)
{
    using var black = new SolidBrush(Black);
    for (int dx = -thickness; dx <= thickness; dx++)
        for (int dy = -thickness; dy <= thickness; dy++)
            if (dx != 0 || dy != 0) g.DrawString(text, font, black, x + dx, y + dy);
    using var brush = new SolidBrush(fill);
    g.DrawString(text, font, brush, x, y);
}

void Wobbly(Pen pen, double x1, double y1, double x2, double y2)
{
    var pts = new List<PointF>();
    for (int i = 0; i <= 6; i++)
    {
        double t = i / 6.0;
        pts.Add(new PointF((float)(x1 + (x2 - x1) * t + (i is 0 or 6 ? 0 : rng.Next(-1, 2))),
                           (float)(y1 + (y2 - y1) * t + (i is 0 or 6 ? 0 : rng.Next(-1, 2)))));
    }
    g.DrawLines(pen, pts.ToArray());
}

void Arrow(Color colour, int x1, int y1, int x2, int y2, bool left)
{
    using var pen = new Pen(colour, 4);
    Wobbly(pen, x1, y1, x2, y2);
    int s = left ? 1 : -1;
    Wobbly(pen, x2, y2, x2 + s * 12, y2 - 10);
    Wobbly(pen, x2, y2, x2 + s * 13, y2 + 9);
}

void Airbrush(Color colour, int cx, int cy, int radius, int dots)
{
    using var brush = new SolidBrush(colour);
    for (int i = 0; i < dots; i++)
    {
        double a = rng.NextDouble() * Math.PI * 2, r = rng.NextDouble() * radius;
        g.FillRectangle(brush, (int)(cx + Math.Cos(a) * r), (int)(cy + Math.Sin(a) * r), 1, 1);
    }
}
