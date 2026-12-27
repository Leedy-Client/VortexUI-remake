namespace VortexUI.AssetGen;

public delegate Vector3 Shader(float x, float y, Vector3 current);

/// <summary>
/// Gleitkomma-Leinwand. Alle Koordinaten sind in virtuellen Einheiten von 1920 × 1080, damit eine Szene in jeder Größe gleich aussieht.
/// </summary>
public sealed class Picture
{
    public const float VW = 1920, VH = 1080;
    public readonly int W, H;
    public readonly float Scale;
    public Vector3[] Px;

    public Picture(int width)
    {
        W = width;
        H = width * 9 / 16;
        Scale = W / VW;
        Px = new Vector3[W * H];
    }

    public void Shade(Shader shader) => Parallel.For(0, H, y =>
    {
        var vy = (y + 0.5f) / Scale;
        for (int x = 0, i = y * W; x < W; x++, i++) Px[i] = shader((x + 0.5f) / Scale, vy, Px[i]);
    });

    public Vector3 Sample(Vector3[] source, float vx, float vy)
    {
        float x = Math.Clamp(vx * Scale - 0.5f, 0, W - 1.001f), y = Math.Clamp(vy * Scale - 0.5f, 0, H - 1.001f);
        int ix = (int)x, iy = (int)y, i = iy * W + ix;
        float fx = x - ix, fy = y - iy;
        return Vector3.Lerp(Vector3.Lerp(source[i], source[i + 1], fx), Vector3.Lerp(source[i + W], source[i + W + 1], fx), fy);
    }

    /// <summary>Zeichnet Vektorformen über das Bild, wahlweise weichgezeichnet oder als Lichtschein (additiv).</summary>
    public void Draw(Action<DrawingContext> draw, float blur = 0, bool additive = false, float opacity = 1)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(Scale, Scale));
            draw(dc);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bytes = new byte[W * H * 4];
        bitmap.CopyPixels(bytes, W * 4, 0);
        var layer = new Vector4[W * H];
        Parallel.For(0, H, y =>
        {
            for (int x = 0, i = y * W; x < W; x++, i++) layer[i] = new Vector4(bytes[i * 4 + 2], bytes[i * 4 + 1], bytes[i * 4], bytes[i * 4 + 3]) / 255f;
        });
        if (blur > 0) Blur(layer, blur * Scale);
        Parallel.For(0, Px.Length, i =>
        {
            var c = layer[i] * opacity;
            var rgb = new Vector3(c.X, c.Y, c.Z);
            Px[i] = additive ? Px[i] + rgb : Px[i] * (1 - c.W) + rgb;
        });
    }

    private void Blur(Vector4[] data, float sigma)
    {
        // Drei Mittelwertfilter hintereinander nähern eine Gaußglocke sehr gut an.
        var radius = Math.Max(1, (int)MathF.Round(sigma * 0.94f));
        var buffer = new Vector4[data.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            Box(data, buffer, W, H, 1, W, radius);
            Box(buffer, data, H, W, W, 1, radius);
        }
    }

    private static void Box(Vector4[] src, Vector4[] dst, int length, int lines, int step, int lineStep, int radius) => Parallel.For(0, lines, line =>
    {
        int start = line * lineStep, last = length - 1;
        var sum = src[start] * (radius + 1);
        for (var k = 1; k <= radius; k++) sum += src[start + Math.Min(k, last) * step];
        var norm = 1f / (2 * radius + 1);
        for (var k = 0; k < length; k++)
        {
            dst[start + k * step] = sum * norm;
            sum += src[start + Math.Min(k + radius + 1, last) * step] - src[start + Math.Max(k - radius, 0) * step];
        }
    });

    /// <summary>Lässt helle Stellen überstrahlen, so wie eine Kamera sie aufnehmen würde.</summary>
    public void Bloom(float threshold, float sigma, float strength)
    {
        var glow = new Vector4[Px.Length];
        Parallel.For(0, Px.Length, i => glow[i] = new Vector4(Vector3.Max(Px[i] - new Vector3(threshold), Vector3.Zero), 0));
        Blur(glow, sigma * Scale);
        Parallel.For(0, Px.Length, i => Px[i] += new Vector3(glow[i].X, glow[i].Y, glow[i].Z) * strength);
    }

    public void Finish(float vignette)
    {
        Shade((x, y, c) =>
        {
            float dx = (x - VW / 2) / (VW / 2), dy = (y - VH / 2) / (VH / 2);
            c *= 1 - vignette * N.Smooth(0.35f, 1.9f, dx * dx + dy * dy);
            // Sanfte Schulter statt hartem Abschneiden, dazu feines Korn gegen Streifen in Verläufen.
            c = new Vector3(Shoulder(c.X), Shoulder(c.Y), Shoulder(c.Z));
            return c + new Vector3((N.Hash((int)(x * 7.3f * 4), (int)(y * 9.1f * 4), 91) - 0.5f) * 0.012f);
        });
        static float Shoulder(float v) => v < 0.75f ? v : 0.75f + 0.25f * (1 - MathF.Exp(-(v - 0.75f) / 0.25f));
    }

    public BitmapSource ToBitmap()
    {
        var bytes = new byte[W * H * 3];
        Parallel.For(0, Px.Length, i =>
        {
            var c = Vector3.Clamp(Px[i], Vector3.Zero, Vector3.One) * 255f + new Vector3(0.5f);
            bytes[i * 3] = (byte)c.Z; bytes[i * 3 + 1] = (byte)c.Y; bytes[i * 3 + 2] = (byte)c.X;
        });
        return BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgr24, null, bytes, W * 3);
    }

    public void Save(string path)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 91 };
        encoder.Frames.Add(BitmapFrame.Create(ToBitmap()));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}

/// <summary>Rauschen und kleine Rechenhelfer.</summary>
public static class N
{
    public static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }

    public static float Value(float x, float y, int seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * fx * (fx * (fx * 6 - 15) + 10);
        fy = fy * fy * fy * (fy * (fy * 6 - 15) + 10);
        float a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed), c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>Mehrere Oktaven, Ergebnis ungefähr 0..1.</summary>
    public static float Fbm(float x, float y, int seed, int octaves = 5)
    {
        float sum = 0, amp = 0.5f, total = 0;
        for (var o = 0; o < octaves; o++)
        {
            sum += Value(x, y, seed + o * 17) * amp;
            total += amp;
            amp *= 0.5f;
            (x, y) = (x * 1.62f + y * 1.18f + 5.2f, y * 1.62f - x * 1.18f + 1.3f);
        }
        return sum / total;
    }

    /// <summary>Wie Fbm, aber mit scharfen Graten.</summary>
    public static float Ridged(float x, float y, int seed, int octaves = 6)
    {
        float sum = 0, amp = 0.5f, total = 0;
        for (var o = 0; o < octaves; o++)
        {
            var v = 1 - MathF.Abs(Value(x, y, seed + o * 13) * 2 - 1);
            sum += v * v * amp;
            total += amp;
            amp *= 0.52f;
            (x, y) = (x * 1.62f + y * 1.18f + 3.7f, y * 1.62f - x * 1.18f + 9.1f);
        }
        return sum / total;
    }

    public static float Smooth(float a, float b, float v)
    {
        var t = Math.Clamp((v - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    public static float Gauss(float d, float sigma) => MathF.Exp(-d * d / (2 * sigma * sigma));

    public static Vector3 C(int hex) => new Vector3((hex >> 16) & 255, (hex >> 8) & 255, hex & 255) / 255f;

    public static Vector3 Ramp(float t, params ReadOnlySpan<(float At, Vector3 Color)> stops)
    {
        if (t <= stops[0].At) return stops[0].Color;
        for (var i = 1; i < stops.Length; i++)
            if (t <= stops[i].At) return Vector3.Lerp(stops[i - 1].Color, stops[i].Color, Smooth(stops[i - 1].At, stops[i].At, t));
        return stops[^1].Color;
    }

    public static Color ToColor(Vector3 c, float a = 1) => Color.FromArgb((byte)(Math.Clamp(a, 0, 1) * 255), (byte)(Math.Clamp(c.X, 0, 1) * 255), (byte)(Math.Clamp(c.Y, 0, 1) * 255), (byte)(Math.Clamp(c.Z, 0, 1) * 255));

    public static Brush B(Vector3 c, float a = 1)
    {
        var brush = new SolidColorBrush(ToColor(c, a));
        brush.Freeze();
        return brush;
    }
}
