using System.Globalization;

namespace Jotter.Core;

/// <summary>
/// How bright colors are, how they stand out and how they mix; the same as WidgetColors.kt of the Android app. Colors are
/// 0xAARRGGBB; what comes in may have any alpha (it is ignored), what goes out is opaque.
/// </summary>
public static class ColorMath
{
    public const int White = unchecked((int)0xFFFFFFFF), Black = unchecked((int)0xFF000000);

    /// <summary>How bright a color looks, 0 (black) to 1 (white): the relative luminance of WCAG 2.</summary>
    public static double Luminance(int color)
    {
        double Channel(int shift)
        {
            var value = ((color >> shift) & 0xFF) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(16) + 0.7152 * Channel(8) + 0.0722 * Channel(0);
    }

    /// <summary>The contrast of two colors, 1 (the same brightness) to 21 (black on white), as WCAG 2 counts it.</summary>
    public static double Contrast(int a, int b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary><paramref name="a"/> with a share (0 to 1) of <paramref name="b"/> mixed in.</summary>
    public static int Mix(int a, int b, double share)
    {
        int Channel(int shift)
        {
            var (from, to) = ((a >> shift) & 0xFF, (b >> shift) & 0xFF);
            return Round(from + (to - from) * Math.Clamp(share, 0, 1)) << shift;
        }
        return Opaque(Channel(16) | Channel(8) | Channel(0));
    }

    /// <summary>A color channel; halves go up, as in Kotlin.</summary>
    internal static int Round(double value) => Math.Clamp((int)Math.Floor(value + 0.5), 0, 255);

    public static int Opaque(int color) => Black | (color & 0xFFFFFF);

    /// <summary>#RRGGBB, as the settings show a color.</summary>
    public static string Hex(int color) => "#" + (color & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    /// <summary>The color of a code as <see cref="Hex"/> writes it, with or without the #, in any case; null for anything else.</summary>
    public static int? Parse(string? text)
    {
        var digits = (text ?? "").Trim();
        if (digits.StartsWith('#')) digits = digits[1..];
        return digits.Length == 6 && digits.All(char.IsAsciiHexDigit) ? Opaque(int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>Hue (0 to 6), saturation and brightness (0 to 1).</summary>
    public static (double Hue, double Saturation, double Value) Hsv(int color)
    {
        var (r, g, b) = (((color >> 16) & 0xFF) / 255.0, ((color >> 8) & 0xFF) / 255.0, (color & 0xFF) / 255.0);
        var most = Math.Max(r, Math.Max(g, b));
        var range = most - Math.Min(r, Math.Min(g, b));
        var hue = range == 0 ? 0 : most == r ? ((g - b) / range + 6) % 6 : most == g ? (b - r) / range + 2 : (r - g) / range + 4;
        return (hue, most == 0 ? 0 : range / most, most);
    }

    public static int FromHsv(double hue, double saturation, double value)
    {
        int Channel(int offset, int shift)
        {
            var k = (offset + hue) % 6;
            return Round((value - value * saturation * Math.Max(Math.Min(k, Math.Min(4 - k, 1.0)), 0.0)) * 255) << shift;
        }
        return Opaque(Channel(5, 16) | Channel(3, 8) | Channel(1, 0));
    }
}
