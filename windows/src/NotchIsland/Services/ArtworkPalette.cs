using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotchIsland.Services;

/// <summary>Picks a vivid accent color from album art, for the glow and the glossy tint.</summary>
public static class ArtworkPalette
{
    public static Color? Accent(BitmapSource source)
    {
        try
        {
            // Sample a small copy: 24×24 is plenty for an average.
            var scaled = new TransformedBitmap(source, new ScaleTransform(24.0 / source.PixelWidth, 24.0 / source.PixelHeight));
            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            var width = bgra.PixelWidth;
            var height = bgra.PixelHeight;
            var pixels = new byte[width * height * 4];
            bgra.CopyPixels(pixels, width * 4, 0);

            double r = 0, g = 0, b = 0, weight = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var (pb, pg, pr) = (pixels[i] / 255.0, pixels[i + 1] / 255.0, pixels[i + 2] / 255.0);
                var max = Math.Max(pr, Math.Max(pg, pb));
                var min = Math.Min(pr, Math.Min(pg, pb));
                var saturation = max <= 0 ? 0 : (max - min) / max;
                // Favor colorful, not-too-dark pixels.
                var w = 0.05 + saturation * saturation * max;
                r += pr * w; g += pg * w; b += pb * w; weight += w;
            }
            if (weight <= 0) return null;
            return Vivid(r / weight, g / weight, b / weight);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Raises brightness and saturation so the color reads on black.</summary>
    private static Color Vivid(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        if (max <= 0.001) return Color.FromRgb(0xFF, 0xFF, 0xFF);
        var hue = Hue(r, g, b, max, min);
        var saturation = Math.Clamp((max - min) / max * 1.25, 0.35, 1);
        var value = Math.Clamp(max * 1.35, 0.75, 1);
        return FromHsv(hue, saturation, value);
    }

    private static double Hue(double r, double g, double b, double max, double min)
    {
        var d = max - min;
        if (d <= 0) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    private static Color FromHsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
