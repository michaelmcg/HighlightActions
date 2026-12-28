using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HighlightActions.App;

/// <summary>Draws the pictures of the installer, separately at each size so that they stay sharp.</summary>
internal static class InstallerArt
{
    // The sizes that Inno Setup shows at 100, 125, 150, 175, 200, 225 and 250 percent.
    private static readonly int[] Heights = [386, 515, 643, 772, 824, 953, 1055], Squares = [58, 77, 97, 116, 124, 143, 159];
    private const double W = 164, H = 314;
    private static readonly Color Light = Color.FromRgb(0x5A, 0xB0, 0xFF), Blue = Color.FromRgb(0x2B, 0x78, 0xE4);

    public static void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var height in Heights)
            foreach (var dark in new[] { false, true })
                Write(Path.Combine(folder, $"{(dark ? "side-dark" : "side")}-{height}.png"), (int)Math.Round(height * W / H), height, height / H, d => Side(d, dark));
        foreach (var size in Squares)
            Write(Path.Combine(folder, $"corner-{size}.png"), size, size, size / 58.0, d => Sparkle(d, new(29, 29), 42, Gradient(Light, Blue)));
    }

    // Some text is highlighted, the icon is next to it, and the action list is open.
    private static void Side(DrawingContext d, bool dark)
    {
        d.DrawRectangle(dark ? Gradient(Color.FromRgb(0x24, 0x5C, 0xA8), Color.FromRgb(0x10, 0x2A, 0x56)) : Gradient(Light, Color.FromRgb(0x1F, 0x5F, 0xD0)), null, new(0, 0, W, H));
        Sparkle(d, new(132, 40), 150, new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)));
        Sparkle(d, new(44, 50), 50, Brushes.White);

        var page = new Rect(18, 104, 128, 106);
        Card(d, page);
        double[] ends = [128, 134, 120, 88, 130, 104];
        for (var i = 0; i < ends.Length; i++)
        {
            var y = 118 + i * 15;
            var chosen = i is 1 or 2 or 3;
            if (chosen) d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xBF, 0xDD, 0xFF)), null, new(27, y - 5, ends[i] - 24, 15));
            Bar(d, 30, y, ends[i] - 30, chosen ? Color.FromRgb(0x2F, 0x5E, 0x9E) : Color.FromRgb(0xC3, 0xCB, 0xD6));
        }

        var icon = new Point(107, 169);
        for (var i = 4.0; i > 0; i -= 0.5) d.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x0A, 0, 0x20, 0x50)), null, new(icon.X, icon.Y + 1), 12 + i, 12 + i);
        d.DrawEllipse(Brushes.White, null, icon, 12, 12);
        Sparkle(d, icon, 15, Gradient(Light, Blue));

        Card(d, new(58, 190, 92, 86));
        d.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xE3, 0xF0, 0xFF)), null, new(63, 195, 82, 19), 4, 4);
        double[] names = [48, 38, 54, 32];
        for (var i = 0; i < names.Length; i++)
        {
            var y = 202 + i * 19.5;
            Sparkle(d, new(73, y + 2.5), 9, new SolidColorBrush(i == 0 ? Blue : Color.FromRgb(0x8F, 0x9B, 0xAB)));
            Bar(d, 83, y, names[i], i == 0 ? Color.FromRgb(0x2F, 0x5E, 0x9E) : Color.FromRgb(0xB4, 0xBE, 0xCB));
        }

        var pointer = Geometry.Parse("M0,0 L0,17 L4,13.2 L6.7,19.4 L9.4,18.2 L6.8,12.2 L12.2,12 Z").Clone();
        pointer.Transform = new TranslateTransform(126, 206);
        d.DrawGeometry(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0x1B, 0x24, 0x33)), 1.2) { LineJoin = PenLineJoin.Round }, pointer);
    }

    private static void Card(DrawingContext d, Rect at)
    {
        for (var i = 7.0; i > 0; i -= 0.5)
        {
            var shadow = Rect.Inflate(at, i, i);
            shadow.Offset(0, 2);
            d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x05, 0, 0x18, 0x40)), null, shadow, 7 + i, 7 + i);
        }
        d.DrawRoundedRectangle(Brushes.White, null, at, 7, 7);
    }

    private static void Bar(DrawingContext d, double x, double y, double width, Color color) =>
        d.DrawRoundedRectangle(new SolidColorBrush(color), null, new(x, y, width, 5), 2.5, 2.5);

    private static void Sparkle(DrawingContext d, Point middle, double size, Brush fill)
    {
        var shape = Geometry.Parse(Glyphs.Sparkle).Clone();
        var b = shape.Bounds;
        var scale = size / Math.Max(b.Width, b.Height);
        shape.Transform = new MatrixTransform(scale, 0, 0, scale, middle.X - (b.X + b.Width / 2) * scale, middle.Y - (b.Y + b.Height / 2) * scale);
        d.DrawGeometry(fill, null, shape);
    }

    private static LinearGradientBrush Gradient(Color from, Color to) => new(from, to, 45);

    private static void Write(string file, int width, int height, double scale, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.PushTransform(new ScaleTransform(scale, scale));
            draw(d);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
