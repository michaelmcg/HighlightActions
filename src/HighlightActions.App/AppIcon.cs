using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HighlightActions.App;

/// <summary>The program and tray icon, drawn separately at each size instead of scaled from one image.</summary>
internal static class AppIcon
{
    private static readonly int[] Sizes = [16, 20, 24, 28, 32, 40, 48, 64, 128, 256];

    public static System.Drawing.Icon Load(bool on, System.Drawing.Size size)
    {
        using var stream = new MemoryStream(Create(on));
        return new System.Drawing.Icon(stream, size);
    }

    /// <summary>An .ico file with a PNG for every size.</summary>
    public static byte[] Create(bool on)
    {
        var images = Sizes.Select(s => Draw(on, s)).ToList();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)Sizes.Length);
        var offset = 6 + 16 * Sizes.Length;
        for (var i = 0; i < Sizes.Length; i++)
        {
            // 256 is stored as 0.
            writer.Write((byte)Sizes[i]); writer.Write((byte)Sizes[i]);
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)32);
            writer.Write(images[i].Length); writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images) writer.Write(image);
        return stream.ToArray();
    }

    private static byte[] Draw(bool on, int size)
    {
        var shape = Geometry.Parse(Glyphs.Sparkle).Clone();
        var bounds = shape.Bounds;
        var room = size * 0.94;
        var scale = room / Math.Max(bounds.Width, bounds.Height);
        shape.Transform = new MatrixTransform(scale, 0, 0, scale,
            size / 2.0 - (bounds.X + bounds.Width / 2) * scale, size / 2.0 - (bounds.Y + bounds.Height / 2) * scale);
        Brush fill = on
            ? new LinearGradientBrush(Color.FromRgb(0x5A, 0xB0, 0xFF), Color.FromRgb(0x2B, 0x78, 0xE4), 45)
            : new SolidColorBrush(Color.FromRgb(0x8C, 0x8C, 0x8C));

        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            if (on) d.DrawGeometry(fill, null, shape);
            else
            {
                // The slash gets a gap around it, so it stays readable at 16 pixels.
                var slash = new LineGeometry(new Point(size * 0.1, size * 0.9), new Point(size * 0.9, size * 0.1));
                var gap = slash.GetWidenedPathGeometry(new Pen(Brushes.Black, size * 0.26));
                d.DrawGeometry(fill, null, Geometry.Combine(shape, gap, GeometryCombineMode.Exclude, null));
                d.DrawGeometry(null, new Pen(fill, size * 0.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, slash);
            }
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
