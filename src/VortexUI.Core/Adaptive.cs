using System.Globalization;

namespace VortexUI.Core;

/// <summary>Farbe mit Anteilen von 0 bis 1.</summary>
public readonly record struct Rgb(double R, double G, double B)
{
    public static readonly Rgb White = new(1, 1, 1);
    public static readonly Rgb Black = new(0, 0, 0);

    /// <summary>Relative Leuchtdichte nach WCAG.</summary>
    public double Luminance => 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
    private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    public Rgb Mix(Rgb other, double t) => new(R + (other.R - R) * t, G + (other.G - G) * t, B + (other.B - B) * t);

    public string ToHex() => $"#{Byte(R):X2}{Byte(G):X2}{Byte(B):X2}";
    private static int Byte(double c) => (int)Math.Round(Math.Clamp(c, 0, 1) * 255);

    public static Rgb Parse(string? hex, Rgb fallback)
    {
        var text = (hex ?? "").Trim().TrimStart('#');
        if (text.Length == 8) text = text[2..];
        return text.Length == 6 && int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)
            ? new((v >> 16 & 255) / 255.0, (v >> 8 & 255) / 255.0, (v & 255) / 255.0) : fallback;
    }

    public (double H, double S, double L) ToHsl()
    {
        double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B)), l = (max + min) / 2, d = max - min;
        if (d < 1e-6) return (0, 0, l);
        var s = d / (1 - Math.Abs(2 * l - 1) + 1e-9);
        var h = max == R ? (G - B) / d % 6 : max == G ? (B - R) / d + 2 : (R - G) / d + 4;
        return ((h * 60 + 360) % 360, Math.Min(1, s), l);
    }

    public static Rgb FromHsl(double h, double s, double l)
    {
        h = (h % 360 + 360) % 360;
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = ((int)(h / 60)) switch { 0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x) };
        return new(r + m, g + m, b + m);
    }
}

/// <param name="Color">Mittlere Farbe des Ausschnitts</param>
/// <param name="Low">Leuchtdichte, unter der die dunkelsten 10 % liegen</param>
/// <param name="High">Leuchtdichte, über der die hellsten 10 % liegen</param>
/// <param name="Busy">Unruhe 0 bis 1: mittlerer Helligkeitssprung zwischen Nachbarpunkten</param>
public readonly record struct RegionStats(Rgb Color, double Low, double High, double Busy)
{
    public double Luminance => Color.Luminance;
}

public sealed record Palette(string Accent, string Accent2, string Panel);

/// <summary>Verkleinertes Abbild des Hintergrunds (BGRA, 8 Bit), aus dem sich Farben und Kontraste ablesen lassen.</summary>
public sealed class PixelMap(int width, int height, byte[] bgra)
{
    public int Width => width;
    public int Height => height;

    public Rgb At(int x, int y)
    {
        var i = (Math.Clamp(y, 0, height - 1) * width + Math.Clamp(x, 0, width - 1)) * 4;
        return new(bgra[i + 2] / 255.0, bgra[i + 1] / 255.0, bgra[i] / 255.0);
    }

    /// <param name="part">Ausschnitt in Anteilen der Gesamtfläche (0 bis 1)</param>
    public RegionStats Analyze(Box part)
    {
        int x0 = Math.Clamp((int)(part.X * width), 0, width - 1), x1 = Math.Clamp((int)Math.Ceiling(part.Right * width), x0 + 1, width);
        int y0 = Math.Clamp((int)(part.Y * height), 0, height - 1), y1 = Math.Clamp((int)Math.Ceiling(part.Bottom * height), y0 + 1, height);
        double r = 0, g = 0, b = 0, busy = 0;
        var luma = new List<double>((x1 - x0) * (y1 - y0));
        for (var y = y0; y < y1; y++)
        {
            var previous = -1.0;
            for (var x = x0; x < x1; x++)
            {
                var c = At(x, y);
                r += c.R; g += c.G; b += c.B;
                var l = c.Luminance;
                luma.Add(l);
                if (previous >= 0) busy += Math.Abs(Math.Sqrt(l) - Math.Sqrt(previous));
                previous = l;
            }
        }
        var n = luma.Count;
        luma.Sort();
        return new(new(r / n, g / n, b / n), luma[n / 10], luma[Math.Min(n - 1, n * 9 / 10)], Math.Min(1, busy / n * 12));
    }

    /// <summary>Sucht die auffälligsten Farbtöne und bringt sie auf eine Helligkeit, die auf dunklem Glas leuchtet.</summary>
    public Palette ExtractPalette()
    {
        var score = new double[36];
        double r = 0, g = 0, b = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var c = At(x, y);
                r += c.R; g += c.G; b += c.B;
                var (h, s, l) = c.ToHsl();
                // Kräftige, mittelhelle Punkte zählen viel, fast graue oder schwarze kaum.
                score[(int)(h / 10) % 36] += s * s * Math.Sqrt(l) * (1 - Math.Abs(2 * l - 1) * 0.5);
            }
        var smooth = Enumerable.Range(0, 36).Select(i => score[i] + 0.5 * (score[(i + 1) % 36] + score[(i + 35) % 36])).ToArray();
        var first = Array.IndexOf(smooth, smooth.Max());
        var total = width * height;
        var average = new Rgb(r / total, g / total, b / total).ToHsl();
        if (smooth[first] / total < 0.002) // Praktisch farbloses Bild: Violett bleibt Akzent.
            return new("#A63BFF", "#FF4FD8", Rgb.FromHsl(255, 0.30, 0.055).ToHex());

        static int Distance(int a, int b) { var d = Math.Abs(a - b); return Math.Min(d, 36 - d); }
        var second = Enumerable.Range(0, 36).Where(i => Distance(i, first) >= 4).OrderByDescending(i => smooth[i]).First();
        double h1 = first * 10 + 5, h2 = smooth[second] > smooth[first] * 0.12 ? second * 10 + 5 : h1 + 40;
        return new(Bright(h1).ToHex(), Bright(h2).ToHex(), Rgb.FromHsl(average.S > 0.05 ? average.H : h1, 0.45, 0.055).ToHex());
    }

    /// <summary>Gelb und Grün wirken bei gleicher HSL-Helligkeit viel heller als Blau, daher Zielwert nach Leuchtdichte.</summary>
    private static Rgb Bright(double hue)
    {
        for (var l = 0.72; l > 0.40; l -= 0.02)
        {
            var c = Rgb.FromHsl(hue, 0.92, l);
            if (c.Luminance <= 0.34) return c;
        }
        return Rgb.FromHsl(hue, 0.92, 0.42);
    }
}

public sealed record AdaptiveLook(Rgb Tint, double Alpha, bool DarkText, GlassMaterial? Material);

/// <summary>Entscheidet, wie eine Glasfläche über einem bestimmten Bildausschnitt aussehen muss.</summary>
public static class AdaptiveEngine
{
    public const double Readable = 4.5; // WCAG AA für normalen Text
    public static readonly Rgb LightText = Rgb.Parse("#F5F2FF", Rgb.White);
    public static readonly Rgb DarkText = Rgb.Parse("#150F24", Rgb.Black);

    public static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    /// <summary>Kontrast des Textes auf der ungünstigsten Stelle: hellste Stelle für hellen, dunkelste für dunklen Text.</summary>
    public static double WorstContrast(RegionStats s, Rgb tint, double alpha, bool darkText)
    {
        var spot = Grey(darkText ? s.Low : s.High);
        var surface = s.Color.Mix(spot, 0.6).Mix(tint, alpha);
        return Contrast(surface.Luminance, (darkText ? DarkText : LightText).Luminance);
    }

    private static Rgb Grey(double luminance)
    {
        var c = luminance <= 0.0031308 ? luminance * 12.92 : 1.055 * Math.Pow(luminance, 1 / 2.4) - 0.055;
        return new(c, c, c);
    }

    public static AdaptiveLook Decide(RegionStats s, GlassSettings glass, Rgb panel, double alpha, AdaptiveSettings options)
    {
        GlassMaterial? material = null;
        if (options.Material)
        {
            // Unruhige Flächen brauchen Streuung, ruhige dürfen klar bleiben.
            material = s.Busy > 0.42 ? s.Luminance > 0.35 ? GlassMaterial.Frosted : GlassMaterial.Dark
                : s.Luminance > 0.35 ? GlassMaterial.Clear : s.Busy < 0.12 ? GlassMaterial.Crystal : GlassMaterial.Purple;
            glass = GlassMaterials.Create(material.Value);
            alpha = glass.Tint;
        }
        var tint = Rgb.Parse(glass.Color, panel);
        if (options.Tint)
        {
            // Helligkeit des Materials behalten, Farbton zum Hintergrund ziehen.
            var (h, sat, _) = s.Color.ToHsl();
            var (_, ownSat, ownL) = tint.ToHsl();
            if (sat > 0.06) tint = tint.Mix(Rgb.FromHsl(h, Math.Clamp(Math.Max(sat, ownSat) * 0.9, 0, 0.75), ownL), 0.55);
        }

        var dark = false;
        if (options.Text)
        {
            // Dunkler Text nur, wenn er klar besser lesbar ist: Hell auf dunklem Glas bleibt der Grundstil.
            double light = WorstContrast(s, tint, alpha, false), inverse = WorstContrast(s, tint, alpha, true);
            dark = light < Readable && inverse > light * 1.25;
        }
        if (options.Opacity)
        {
            // Passt die Tönung nicht zur Textfarbe, hilft mehr davon nicht. Dann wird sie in die richtige Richtung verschoben.
            var target = dark ? tint.Mix(Rgb.White, 0.75) : tint.Mix(Rgb.Black, 0.70);
            for (var step = 0; step < 24 && WorstContrast(s, tint, alpha, dark) < Readable; step++)
            {
                tint = tint.Mix(target, 0.18);
                alpha = Math.Min(0.88, alpha + 0.035);
            }
        }
        return new(tint, alpha, dark, material);
    }
}
