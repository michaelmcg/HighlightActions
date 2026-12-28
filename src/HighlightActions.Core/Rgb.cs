using System.Globalization;

namespace HighlightActions.Core;

/// <summary>A colour, written as "#RRGGBB".</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb? Parse(string? text)
    {
        var hex = (text ?? "").Trim();
        if (hex.StartsWith('#')) hex = hex[1..];
        return hex.Length == 6 && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)
            ? new((byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <param name="hue">0 to 360.</param>
    /// <param name="saturation">0 to 1.</param>
    /// <param name="value">Brightness, 0 to 1.</param>
    public static Rgb FromHsv(double hue, double saturation, double value)
    {
        hue = (hue % 360 + 360) % 360;
        byte Channel(int n)
        {
            var k = (n + hue / 60) % 6;
            return (byte)Math.Round(255 * (value - value * saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return new(Channel(5), Channel(3), Channel(1));
    }

    public (double Hue, double Saturation, double Value) ToHsv()
    {
        double max = Math.Max(R, Math.Max(G, B)), range = max - Math.Min(R, Math.Min(G, B));
        var hue = range == 0 ? 0 : max == R ? (G - B) / range : max == G ? 2 + (B - R) / range : 4 + (R - G) / range;
        return ((hue * 60 + 360) % 360, max == 0 ? 0 : range / max, max / 255);
    }
}
