using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VNsave.App;

// A perceptual colour: lightness 0..1, chroma, hue in degrees.
public readonly record struct Oklch(double L, double C, double H)
{
    public static Oklch From(byte red, byte green, byte blue)
    {
        double r = Linear(red), g = Linear(green), b = Linear(blue);
        double l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b), m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b),
            s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
        double a2 = 1.9779984951 * l - 2.428592205 * m + .4505937099 * s, b2 = .0259040371 * l + .7827717662 * m - .808675766 * s;
        return new(.2104542553 * l + .793617785 * m - .0040720468 * s, Math.Sqrt(a2 * a2 + b2 * b2), (Math.Atan2(b2, a2) * 180 / Math.PI + 360) % 360);
    }

    // Gives up chroma until the colour fits the screen, so the lightness, and with it the contrast of text on it, holds.
    public Color ToColor()
    {
        for (double chroma = C; ; chroma -= .004)
        {
            if (chroma < 0) chroma = 0;
            double angle = H * Math.PI / 180, a = chroma * Math.Cos(angle), b = chroma * Math.Sin(angle);
            double l = Math.Pow(L + .3963377774 * a + .2158037573 * b, 3), m = Math.Pow(L - .1055613458 * a - .0638541728 * b, 3), s = Math.Pow(L - .0894841775 * a - 1.291485548 * b, 3);
            double red = 4.0767416621 * l - 3.3077115913 * m + .2309699292 * s, green = -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s, blue = -.0041960863 * l - .7034186147 * m + 1.707614701 * s;
            if (chroma == 0 || new[] { red, green, blue }.All(v => v is >= -.0005 and <= 1.0005)) return Color.FromRgb(Gamma(red), Gamma(green), Gamma(blue));
        }
    }

    private static double Linear(byte value) { double v = value / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
    private static byte Gamma(double v) { v = Math.Clamp(v, 0, 1); return (byte)Math.Round(255 * (v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055)); }
}

// The colours one game lends to the window. Text is for lines and marks on the page; Button carries ButtonText.
public sealed record Accent(Color Text, Color Button, Color ButtonText);

public static class IconColor
{
    private static readonly Color DarkText = Color.FromRgb(0x21, 0x1E, 0x2B), LightText = Color.FromRgb(0xFB, 0xFA, 0xF7);

    // The hue that carries the most colour in the icon, settled into a range that text can sit on.
    public static Oklch Of(BitmapSource icon)
    {
        const int size = 48;
        var scaled = new FormatConvertedBitmap(new TransformedBitmap(icon, new ScaleTransform((double)size / icon.PixelWidth, (double)size / icon.PixelHeight)), PixelFormats.Bgra32, null, 0);
        int width = scaled.PixelWidth, height = scaled.PixelHeight;
        byte[] pixels = new byte[width * height * 4];
        scaled.CopyPixels(pixels, width * 4, 0);
        return Of(pixels);
    }

    public static Oklch Of(ReadOnlySpan<byte> bgra)
    {
        const int bins = 24;
        Span<double> weight = stackalloc double[bins], light = stackalloc double[bins], chroma = stackalloc double[bins], x = stackalloc double[bins], y = stackalloc double[bins];
        Span<int> count = stackalloc int[bins];
        int opaque = 0, white = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128) continue;
            opaque++;
            var c = Oklch.From(bgra[i + 2], bgra[i + 1], bgra[i]);
            if (c is { L: > .95, C: < .02 }) white++;
            if (c.C < .035 || c.L < .18) continue;
            int bin = (int)(c.H / 360 * bins) % bins;
            double w = c.C * c.C, angle = c.H * Math.PI / 180;
            weight[bin] += w; light[bin] += w * c.L; chroma[bin] += w * c.C; x[bin] += w * Math.Cos(angle); y[bin] += w * Math.Sin(angle); count[bin]++;
        }
        if (opaque == 0) return Neutral;
        if (white > opaque * .6) return new(.94, .006, 300);
        int best = 0; double bestScore = -1;
        for (int i = 0; i < bins; i++)
        {
            double score = weight[i] + .5 * (weight[(i + 1) % bins] + weight[(i + bins - 1) % bins]);
            if (score > bestScore) { bestScore = score; best = i; }
        }
        if (count[best] < opaque * .02) return Neutral;
        double l = light[best] / weight[best], ch = chroma[best] / weight[best], h = (Math.Atan2(y[best], x[best]) * 180 / Math.PI + 360) % 360;
        return l > .74 ? new(Math.Clamp(l, .8, .88), Math.Clamp(ch, .06, .13), h) : new(Math.Clamp(l, .36, .52), Math.Clamp(ch, .06, .14), h);
    }

    private static readonly Oklch Neutral = new(.42, .01, 300);

    public static Accent For(Oklch? color, bool dark, Color ink, Color page)
    {
        if (color is not { } c) return new(ink, ink, page);
        var text = dark ? c with { L = Math.Max(c.L, .78), C = Math.Min(c.C, .12) } : c with { L = Math.Min(c.L, .48), C = Math.Max(c.C, .03) };
        // A white button would vanish on the light page, a near-black one on the dark page.
        if (!dark && c.L > .9 || dark && c.C < .02 && c.L < .5) return new(text.ToColor(), ink, page);
        return new(text.ToColor(), c.ToColor(), c.L > .7 ? DarkText : LightText);
    }
}
