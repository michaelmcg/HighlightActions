using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace HighlightActions.App;

/// <summary>The chosen style, and the picture when a new one was picked.</summary>
internal sealed record IconChange(string Style, BitmapSource? NewPicture);

/// <summary>What the highlight icon looks like.</summary>
internal sealed record IconLook(string Style, BitmapSource? Picture, Rgb? Color = null)
{
    public static readonly IconLook Default = new("Sparkle", null);
}

/// <summary>The user's own picture for the highlight icon, kept as a small PNG next to the settings file.</summary>
internal static class IconPicture
{
    public const double BadgeSize = 28;
    public const string FileName = "icon.png";
    public const string PictureStyle = "Picture";

    /// <summary>The built-in icons. The first one is the default.</summary>
    public static readonly IReadOnlyList<(string Style, string Name, string Shape)> BuiltIn =
    [
        ("Sparkle", "Sparkle", Glyphs.Sparkle),
        ("Wand", "Magic wand", Glyphs.Wand),
        ("Pencil", "Pencil", Glyphs.Pencil),
        ("Bolt", "Lightning bolt", Glyphs.Bolt),
    ];

    public static IconLook Look(string settingsPath, AppSettings settings)
    {
        var picture = TryLoad(settingsPath, settings.IconImage);
        var known = BuiltIn.FirstOrDefault(b => string.Equals(b.Style, settings.IconStyle, StringComparison.OrdinalIgnoreCase)).Style;
        return new(known ?? (picture is null ? IconLook.Default.Style : PictureStyle), picture, Rgb.Parse(settings.IconColor));
    }

    /// <summary>The Windows accent color as the icon uses it in the current theme.</summary>
    public static Rgb AccentColor =>
        Application.Current?.TryFindResource("AccentTextFillColorPrimaryBrush") is SolidColorBrush { Color: var c } ? new(c.R, c.G, c.B) : new(0, 0x5F, 0xB8);

    private const int MaxPixels = 256;
    private const long MaxFileBytes = 20 * 1024 * 1024;
    // About 256 MB once unpacked. Enough for a 60-megapixel photo.
    private const long MaxSourcePixels = 64_000_000;

    /// <summary>Reads a picture and shrinks it. Throws when the file is not a picture Windows can read.</summary>
    public static BitmapSource Load(string path)
    {
        if (new FileInfo(path).Length > MaxFileBytes) throw new InvalidDataException("The picture is larger than 20 MB.");
        using var stream = File.OpenRead(path);
        // A small file can unpack to an enormous picture, so look at the sizes before decoding.
        var sizes = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (sizes.Frames.Sum(f => (long)f.PixelWidth * f.PixelHeight) > MaxSourcePixels) throw new InvalidDataException("The picture has too many pixels. Choose a smaller one.");
        stream.Position = 0;
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        // An .ico file holds several sizes.
        BitmapSource picture = decoder.Frames.MaxBy(f => (long)f.PixelWidth * f.PixelHeight)
            ?? throw new InvalidDataException("The picture has no image frames.");
        var scale = (double)MaxPixels / Math.Max(picture.PixelWidth, picture.PixelHeight);
        if (scale < 1)
        {
            // TransformedBitmap skips pixels when it shrinks a lot. This averages them.
            int width = Math.Max(1, (int)Math.Round(picture.PixelWidth * scale)), height = Math.Max(1, (int)Math.Round(picture.PixelHeight * scale));
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var d = visual.RenderOpen()) d.DrawImage(picture, new Rect(0, 0, width, height));
            var small = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            small.Render(visual);
            picture = small;
        }
        // A copy of the pixels, so nothing still depends on the file.
        var copy = new WriteableBitmap(new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0));
        copy.Freeze();
        return copy;
    }

    public static BitmapSource? TryLoad(string settingsPath, string iconImage)
    {
        if (string.IsNullOrWhiteSpace(iconImage)) return null;
        try { return Load(Path.Combine(Path.GetDirectoryName(settingsPath)!, Environment.ExpandEnvironmentVariables(iconImage))); }
        catch (Exception e) { Log.Error("Load icon picture", e); return null; }
    }

    public static void Save(string settingsPath, BitmapSource picture)
    {
        var dir = Path.GetDirectoryName(settingsPath)!;
        var path = Path.Combine(dir, FileName);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(temp)) encoder.Save(file);
            File.Move(temp, path, true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    /// <summary>The round badge with the chosen icon. The circle keeps any picture visible on any page.</summary>
    public static Grid Badge(IconLook look)
    {
        // Ellipses have cleaner edges than a Border with rounded corners.
        var fill = new Ellipse();
        fill.SetResourceReference(Shape.FillProperty, "SolidBackgroundFillColorQuarternaryBrush");
        // Only a hint of an edge, for pages of the same colour. The shadow does the rest.
        var rim = new Ellipse { StrokeThickness = 1 };
        rim.SetResourceReference(Shape.StrokeProperty, "ControlStrokeColorDefaultBrush");
        var badge = new Grid { Width = BadgeSize, Height = BadgeSize };
        badge.Children.Add(fill);
        badge.Children.Add(rim);
        badge.Children.Add(Face(look));
        return badge;
    }

    public static void SetLook(Grid badge, IconLook look)
    {
        badge.Children.RemoveAt(badge.Children.Count - 1);
        badge.Children.Add(Face(look));
    }

    /// <summary>Draws the badge exactly as it appears on screen, for dialogs that are not WPF.</summary>
    public static System.Drawing.Bitmap RenderBadge(IconLook look, double scale)
    {
        var badge = Badge(look);
        badge.Measure(new Size(BadgeSize, BadgeSize));
        badge.Arrange(new Rect(0, 0, BadgeSize, BadgeSize));
        badge.UpdateLayout();
        var pixels = (int)Math.Round(BadgeSize * scale);
        var target = new RenderTargetBitmap(pixels, pixels, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(badge);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        using var decoded = new System.Drawing.Bitmap(stream);
        // The copy does not depend on the stream. Its resolution is reset so it is drawn pixel for pixel.
        return new System.Drawing.Bitmap(decoded);
    }

    public static FrameworkElement Face(IconLook look)
    {
        if (look.Style != PictureStyle || look.Picture is null)
        {
            var shape = BuiltIn.FirstOrDefault(b => b.Style == look.Style).Shape ?? BuiltIn[0].Shape;
            return FloatingWindow.Glyph(shape, look.Color);
        }
        var image = new Image { Source = look.Picture, Width = 18, Height = 18, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}
