namespace VortexUI.AssetGen;

/// <summary>Wiederverwendbare Bildteile: Himmel, Berge, Wasser, Bäume, Bauwerke.</summary>
public static class Motifs
{
    public static void Stars(Picture p, int count, int seed, float bottom, float strength)
    {
        var random = new Random(seed);
        var stars = Enumerable.Range(0, count).Select(_ => (X: (float)random.NextDouble() * 1920, Y: (float)Math.Pow(random.NextDouble(), 1.3) * bottom, S: (float)Math.Pow(random.NextDouble(), 9), T: (float)random.NextDouble())).ToList();
        p.Draw(dc =>
        {
            foreach (var (x, y, s, t) in stars)
            {
                var color = Vector3.Lerp(new Vector3(0.72f, 0.80f, 1), new Vector3(1, 0.86f, 0.92f), t);
                var fade = strength * (1 - N.Smooth(bottom * 0.55f, bottom, y));
                dc.DrawEllipse(N.B(color, (0.22f + 0.78f * s) * fade), null, new Point(x, y), 0.45 + s * 1.0, 0.45 + s * 1.0);
            }
        }, additive: true);
        p.Draw(dc =>
        {
            foreach (var (x, y, s, _) in stars.Where(s => s.S > 0.62f)) dc.DrawEllipse(N.B(new Vector3(0.75f, 0.75f, 1), 0.42f * s * strength), null, new Point(x, y), 1.6 + s * 1.2, 1.6 + s * 1.2);
        }, blur: 1.7f, additive: true);
    }

    public static void Moon(Picture p, float mx, float my, float radius, Vector3 light, Vector3 glow, float glowStrength)
    {
        p.Shade((x, y, c) =>
        {
            float dx = x - mx, dy = y - my, d = MathF.Sqrt(dx * dx + dy * dy);
            c += glow * glowStrength * (0.55f * N.Gauss(d, radius * 1.25f) + 0.30f * N.Gauss(d, radius * 2.7f) + 0.10f * N.Gauss(d, radius * 5.5f));
            var edge = N.Smooth(radius + 0.7f, radius - 0.7f, d);
            if (edge <= 0) return c;
            float u = dx / radius, v = dy / radius, z = MathF.Sqrt(Math.Max(0, 1 - u * u - v * v));
            // Mondmeere: große weiche Flecken, dazu feine Struktur, zur Kante hin leicht dunkler.
            var sea = N.Smooth(0.36f, 0.78f, N.Fbm(u * 1.7f + 4.1f, v * 1.7f + 1.7f, 11, 7));
            var fine = N.Fbm(u * 7 + 2, v * 7 + 9, 23, 5) - 0.5f;
            var shade = 1.0f - 0.26f * sea + 0.20f * fine;
            shade *= 0.80f + 0.20f * MathF.Sqrt(z);
            var body = Vector3.Lerp(light * new Vector3(0.74f, 0.70f, 0.84f), light, 1 - sea) * shade;
            return Vector3.Lerp(c, body, edge);
        });
    }

    /// <summary>Bergkette als Silhouette, die nach unten in Dunst übergeht.</summary>
    public static void Ridge(Picture p, float baseY, float height, float frequency, int seed, Vector3 color, Vector3 haze, float hazeDepth, float hazeAmount = 1) => p.Shade((x, y, c) =>
    {
        var line = baseY - height * N.Fbm(x * frequency, seed * 3.7f, seed, 7);
        var mask = N.Smooth(line - 0.8f, line + 0.8f, y);
        if (mask <= 0) return c;
        var t = N.Smooth(0, hazeDepth, y - line) * hazeAmount;
        var texture = (N.Fbm(x * 0.03f, y * 0.05f, seed + 5, 4) - 0.5f) * 0.14f;
        return Vector3.Lerp(c, Vector3.Lerp(color * (1 + texture), haze, t), mask);
    });

    public static void Fuji(Picture p, float cx, float peak, float baseY, float spread, Vector3 rock, Vector3 snow, Vector3 haze, float lightDir) => p.Shade((x, y, c) =>
    {
        float dx = x - cx, side = MathF.Abs(dx);
        var crater = 26 + 3 * N.Value(x * 0.1f, 1, 7);
        var d = Math.Max(0, side - crater);
        var full = baseY - peak;
        // Konkave Flanken wie bei einem echten Schichtvulkan.
        var line = baseY - full * MathF.Exp(-d / spread) + (side < crater ? 3.5f * N.Fbm(x * 0.09f, 3, 31, 3) + 2.5f * (1 - side / crater) : 0) + (N.Fbm(x * 0.05f, 8, 5, 5) - 0.5f) * 5;
        var mask = N.Smooth(line - 0.8f, line + 0.8f, y);
        if (mask <= 0) return c;
        // Rinnen laufen vom Gipfel strahlenförmig nach unten.
        var depth = Math.Max(1, y - peak + 26);
        var ray = dx / depth;
        var gully = N.Fbm(ray * 13 + 40, y * 0.006f, 41, 5);
        var gullyFine = N.Fbm(ray * 42 + 7, y * 0.014f, 43, 4);
        var slope = (N.Fbm(ray * 13 + 40.12f, y * 0.006f, 41, 5) - gully) * 4.2f * lightDir;
        var light = Math.Clamp(0.66f + slope + 0.30f * lightDir * Math.Clamp(ray * 0.9f, -1, 1), 0.34f, 1.08f);
        var snowLine = peak + full * (0.33f + 0.42f * (gully - 0.5f) + 0.20f * (gullyFine - 0.5f));
        var s = N.Smooth(snowLine + 16, snowLine - 10, y);
        var body = Vector3.Lerp(rock * (0.75f + 0.5f * light), snow * light, s);
        body = Vector3.Lerp(body, haze, N.Smooth(peak + full * 0.35f, baseY, y) * 0.95f);
        return Vector3.Lerp(c, body, mask);
    });

    /// <summary>Verschneites Hochgebirge mit beleuchteten Flanken.</summary>
    public static void SnowRange(Picture p, float baseY, float height, float frequency, int seed, Vector3 lit, Vector3 shadow, Vector3 rock, Vector3 haze, float hazeStart) => p.Shade((x, y, c) =>
    {
        var line = baseY - height * MathF.Pow(N.Ridged(x * frequency, seed * 2.3f, seed, 7), 1.15f);
        var mask = N.Smooth(line - 0.8f, line + 0.8f, y);
        if (mask <= 0) return c;
        float down = y - line, wx = x + 34 * N.Fbm(x * 0.012f, y * 0.012f, seed + 2, 3);
        float Field(float ax, float ay) => N.Ridged(ax * 0.0085f, ay * 0.0055f + 2, seed + 9, 6);
        var slope = (Field(wx + 2.2f, y) - Field(wx - 2.2f, y)) * 10;
        var light = Math.Clamp(0.5f + slope, 0, 1);
        var bare = N.Smooth(0.52f, 0.72f, N.Fbm(x * 0.035f, y * 0.055f, seed + 21, 5)) * N.Smooth(10, 120, down) * 0.85f;
        var body = Vector3.Lerp(Vector3.Lerp(shadow, lit, light), rock * (0.6f + 0.6f * light), bare);
        return Vector3.Lerp(c, Vector3.Lerp(body, haze, N.Smooth(hazeStart, baseY, y) * 0.9f), mask);
    });

    public static void Mist(Picture p, float y0, float thickness, int seed, Vector3 color, float strength, float stretch = 1) => p.Shade((x, y, c) =>
    {
        var band = N.Gauss(y - y0 - 26 * (N.Fbm(x * 0.002f * stretch, 2, seed, 3) - 0.5f), thickness);
        if (band < 0.01f) return c;
        var density = N.Smooth(0.25f, 0.85f, N.Fbm(x * 0.0032f * stretch + 3, y * 0.013f, seed + 3, 5));
        return Vector3.Lerp(c, color, Math.Clamp(band * (0.35f + 0.9f * density) * strength, 0, 1));
    });

    /// <summary>Spiegelt alles oberhalb der Wasserlinie und verwirft es mit Wellen, die zum Betrachter hin größer werden.</summary>
    public static void Water(Picture p, float horizon, Vector3 tint, Vector3 deep, float ripple, float lightX, Vector3 glitter, float glitterStrength, float calm = 1)
    {
        var source = (Vector3[])p.Px.Clone();
        p.Shade((x, y, c) =>
        {
            if (y < horizon) return c;
            float depth = y - horizon, t = depth / (Picture.VH - horizon);
            float freq = 0.55f / (0.12f + t);
            float wave = N.Fbm(x * 0.010f * freq * 0.42f, depth * 0.085f * freq, 71, 4) - 0.5f;
            float wave2 = N.Fbm(x * 0.028f * freq * 0.42f + 9, depth * 0.21f * freq, 73, 3) - 0.5f;
            var amp = ripple * (0.12f + t);
            var mirrored = horizon - depth * 0.97f - 1 + (wave * 44 + wave2 * 16) * amp;
            var color = p.Sample(source, x + (wave * 20 + wave2 * 8) * amp, Math.Clamp(mirrored, 0, horizon - 1));
            color = Vector3.Lerp(color * tint, deep, N.Smooth(0.05f, 1.1f, t) * 0.62f);
            color *= 1 + wave2 * 0.55f * ripple;
            // Lichtstraße unter dem Mond.
            var path = N.Gauss(x - lightX + wave * 60 * t, 30 + 135 * t);
            var spark = N.Smooth(0.56f, 0.74f, N.Fbm(x * 0.018f * freq * 0.5f + 31, depth * 0.26f * freq, 77, 4));
            color += glitter * path * (0.16f * calm + 0.95f * spark) * glitterStrength * (1 - 0.92f * N.Smooth(0, 0.55f, t));
            return Vector3.Lerp(c, color, N.Smooth(horizon - 0.6f, horizon + 0.6f, y));
        });
    }

    // ------------------------------------------------------------------ Kirschblüten

    public readonly record struct BlossomTone(Vector3 Deep, Vector3 Mid, Vector3 Light, Vector3 Bark, Vector3 BarkRim);

    private static readonly Geometry Petal = Parse("M0,0 C-0.42,-0.22 -0.50,-0.78 -0.16,-1.0 L0,-0.86 L0.16,-1.0 C0.50,-0.78 0.42,-0.22 0,0 Z");

    private static Geometry Parse(string data)
    {
        var g = Geometry.Parse(data).Clone();
        g.Freeze();
        return g;
    }

    public sealed class Tree
    {
        public readonly List<(Point A, Point B, double Ta, double Tb)> Limbs = [];
        public readonly List<(Point At, double Spread)> Clusters = [];
    }

    /// <summary>Lässt einen Ast wachsen: jeder Abschnitt knickt leicht, wird dünner und verzweigt sich.</summary>
    public static Tree Grow(int seed, Point start, double angle, double length, double thickness, double gravity, int depth = 5)
    {
        var random = new Random(seed);
        var tree = new Tree();
        void Limb(Point from, double a, double len, double thick, int level)
        {
            var steps = Math.Max(3, (int)(len / 26));
            var bend = (random.NextDouble() - 0.5) * 0.10;
            for (var i = 0; i < steps; i++)
            {
                a += bend + (random.NextDouble() - 0.5) * 0.34 + gravity * Math.Cos(a) * (level + 0.4) * 0.035;
                var step = len / steps;
                var to = new Point(from.X + Math.Cos(a) * step, from.Y + Math.Sin(a) * step);
                double t0 = thick * (1 - 0.62 * i / steps), t1 = thick * (1 - 0.62 * (i + 1) / steps);
                tree.Limbs.Add((from, to, t0, t1));
                if (level >= 1 && (level >= 2 || i > steps / 3)) tree.Clusters.Add((to, 9 + len * 0.055));
                from = to;
                if (level < depth && i > 0 && random.NextDouble() < (level == 0 ? 0.62 : 0.5))
                {
                    var side = random.NextDouble() < 0.5 ? -1 : 1;
                    Limb(from, a + side * (0.38 + random.NextDouble() * 0.62), len * (0.34 + random.NextDouble() * 0.27), t1 * 0.62, level + 1);
                }
            }
            tree.Clusters.Add((from, 12 + len * 0.07));
        }
        Limb(start, angle, length, thickness, 0);
        return tree;
    }

    public static void DrawTree(Picture p, Tree tree, BlossomTone tone, int seed, double blossom, double density, Point light, float blur = 0, float dim = 1)
    {
        var random = new Random(seed);
        double Bell() => (random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) / 1.5;
        var flowers = new List<(Point At, double Size, double Depth, double Lit)>();
        foreach (var (at, spread) in tree.Clusters)
        {
            var n = (int)Math.Round(density * (3 + spread * 0.42) * (0.55 + random.NextDouble() * 0.9));
            for (var i = 0; i < n; i++)
            {
                double ox = Bell() * spread * 1.5, oy = Bell() * spread * 1.15;
                var toLight = new System.Windows.Vector(light.X - at.X, light.Y - at.Y);
                toLight.Normalize();
                var lit = 0.5 + 0.5 * Math.Clamp((ox * toLight.X + oy * toLight.Y) / spread, -1, 1);
                flowers.Add((new Point(at.X + ox, at.Y + oy), blossom * (0.62 + random.NextDouble() * 0.6), random.NextDouble() * 0.7 + lit * 0.5, lit));
            }
        }
        flowers.Sort((a, b) => a.Depth.CompareTo(b.Depth));

        p.Draw(dc =>
        {
            // Weiche dunkle Blütenmasse dahinter gibt den Büscheln Volumen.
            foreach (var (at, spread) in tree.Clusters) dc.DrawEllipse(N.B(tone.Deep * 0.55f * dim, 0.10f), null, at, spread * 1.25, spread * 0.95);
            var bark = N.B(tone.Bark * dim);
            foreach (var (a, b, ta, tb) in tree.Limbs) Taper(dc, bark, a, b, ta, tb);
            foreach (var (a, b, ta, _) in tree.Limbs)
            {
                if (ta < 2.2) continue;
                var side = light.Y < a.Y ? -1 : 1;
                dc.DrawLine(new Pen(N.B(tone.BarkRim * dim, 0.55f), ta * 0.16), new Point(a.X, a.Y + side * ta * 0.36), new Point(b.X, b.Y + side * ta * 0.36));
            }
            foreach (var (at, size, depth, lit) in flowers) Flower(dc, random, at, size, tone, (float)Math.Clamp(lit * 0.75 + (depth - 0.4) * 0.35, 0, 1), dim);
        }, blur);
    }

    private static void Taper(DrawingContext dc, Brush brush, Point a, Point b, double ta, double tb)
    {
        var d = b - a;
        if (d.Length < 0.01) return;
        d.Normalize();
        var n = new System.Windows.Vector(-d.Y, d.X);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(a + n * ta / 2, true, true);
            c.LineTo(b + n * tb / 2, true, false);
            c.LineTo(b - n * tb / 2, true, false);
            c.LineTo(a - n * ta / 2, true, false);
        }
        dc.DrawGeometry(brush, null, g);
        dc.DrawEllipse(brush, null, b, tb / 2, tb / 2);
    }

    private static void Flower(DrawingContext dc, Random random, Point at, double size, BlossomTone tone, float lit, float dim)
    {
        var body = lit < 0.5f ? Vector3.Lerp(tone.Deep, tone.Mid, lit * 2) : Vector3.Lerp(tone.Mid, tone.Light, lit * 2 - 1);
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.PushTransform(new RotateTransform(random.NextDouble() * 360));
        dc.PushTransform(new ScaleTransform(size, size * (0.5 + random.NextDouble() * 0.5)));
        for (var i = 0; i < 5; i++)
        {
            dc.PushTransform(new RotateTransform(i * 72));
            dc.DrawGeometry(N.B(body * (0.88f + 0.05f * i) * dim, 0.95f), null, Petal);
            dc.Pop();
        }
        dc.DrawEllipse(N.B(Vector3.Lerp(tone.Deep, new Vector3(0.95f, 0.45f, 0.55f), 0.35f) * dim, 0.75f), null, new Point(), 0.24, 0.24);
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    public static void Petals(Picture p, int count, int seed, Vector3 a, Vector3 b, double min, double max, float blur, float alpha, Func<Random, Point>? place = null) => p.Draw(dc =>
    {
        var random = new Random(seed);
        for (var i = 0; i < count; i++)
        {
            var at = place?.Invoke(random) ?? new Point(random.NextDouble() * 1920, random.NextDouble() * 1080);
            var size = min + (max - min) * Math.Pow(random.NextDouble(), 2);
            dc.PushTransform(new TranslateTransform(at.X, at.Y));
            dc.PushTransform(new RotateTransform(random.NextDouble() * 360));
            dc.PushTransform(new ScaleTransform(size, size * (0.35 + random.NextDouble() * 0.65)));
            dc.DrawGeometry(N.B(Vector3.Lerp(a, b, (float)random.NextDouble()), alpha * (0.55f + 0.45f * (float)random.NextDouble())), null, Petal);
            dc.Pop(); dc.Pop(); dc.Pop();
        }
    }, blur);

    // ------------------------------------------------------------------ Bauwerke und Ufer

    /// <summary>Fünfstöckige Pagode. (x, y) ist die Mitte der Grundlinie.</summary>
    public static void Pagoda(Picture p, double x, double y, double height, Vector3 dark, Vector3 rim, Vector3 window)
    {
        const int tiers = 5;
        double u = height / 100;
        var roofs = new List<Geometry>();
        var walls = new List<Rect>();
        var windows = new List<Rect>();
        double level = y - 3.2 * u;
        for (var i = 0; i < tiers; i++)
        {
            double half = (13.2 - i * 1.55) * u, wall = (8.6 - i * 0.55) * u, eave = half + (8.6 - i * 0.7) * u, rise = 5.6 * u;
            walls.Add(new Rect(x - half, level - wall, half * 2, wall));
            var bays = 5 - i / 2;
            var bay = half * 2 / bays;
            for (var k = 0; k < bays; k++) windows.Add(new Rect(x - half + k * bay + bay * 0.17, level - wall * 0.80, bay * 0.66, wall * 0.62));
            var top = level - wall;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                var next = half - 1.7 * u;
                c.BeginFigure(new Point(x - next, top - rise), true, true);
                c.LineTo(new Point(x + next, top - rise), true, false);
                c.BezierTo(new Point(x + next + 2.4 * u, top - 1.6 * u), new Point(x + eave - 3 * u, top + 0.3 * u), new Point(x + eave, top - 1.9 * u), true, false);
                c.LineTo(new Point(x + eave - 0.7 * u, top + 0.5 * u), true, false);
                c.BezierTo(new Point(x + half, top + 1.7 * u), new Point(x - half, top + 1.7 * u), new Point(x - eave + 0.7 * u, top + 0.5 * u), true, false);
                c.LineTo(new Point(x - eave, top - 1.9 * u), true, false);
                c.BezierTo(new Point(x - eave + 3 * u, top + 0.3 * u), new Point(x - next - 2.4 * u, top - 1.6 * u), new Point(x - next, top - rise), true, false);
            }
            g.Freeze();
            roofs.Add(g);
            level = top - rise + 0.6 * u;
        }

        p.Draw(dc =>
        {
            var body = N.B(dark);
            dc.DrawRectangle(body, null, new Rect(x - 18 * u, y - 3.4 * u, 36 * u, 5 * u));
            dc.DrawRectangle(N.B(rim, 0.35f), null, new Rect(x - 18 * u, y - 3.4 * u, 36 * u, 0.35 * u));
            foreach (var w in walls) dc.DrawRectangle(N.B(dark * 1.5f), null, w);
            foreach (var w in windows)
            {
                var glass = new LinearGradientBrush(N.ToColor(window * 1.0f), N.ToColor(window * 0.55f), 90);
                dc.DrawRectangle(glass, null, w);
                var bar = N.B(dark);
                for (var k = 1; k < 4; k++) dc.DrawRectangle(bar, null, new Rect(w.X + w.Width * k / 4 - 0.12 * u, w.Y, 0.24 * u, w.Height));
                dc.DrawRectangle(bar, null, new Rect(w.X, w.Y + w.Height * 0.36, w.Width, 0.24 * u));
            }
            for (var i = 0; i < roofs.Count; i++)
            {
                dc.DrawGeometry(new LinearGradientBrush(N.ToColor(Vector3.Lerp(dark, rim, 0.30f)), N.ToColor(dark), 90), null, roofs[i]);
                dc.PushClip(roofs[i]);
                var b = roofs[i].Bounds;
                for (var k = -26; k <= 26; k++) dc.DrawLine(new Pen(N.B(dark * 0.7f, 0.55f), 0.22 * u), new Point(x + k * 0.62 * u, b.Top), new Point(x + k * 0.95 * u, b.Bottom));
                dc.Pop();
                var w = walls[i];
                dc.DrawLine(new Pen(N.B(rim, 0.55f), 0.22 * u), new Point(b.Left + 1.2 * u, b.Bottom - 1.4 * u), new Point(b.Right - 1.2 * u, b.Bottom - 1.4 * u));
                // Geländer vor jedem Stockwerk
                if (i > 0) dc.DrawRectangle(body, null, new Rect(w.X - 1.6 * u, w.Bottom - 1.5 * u, w.Width + 3.2 * u, 0.5 * u));
            }
            var tip = level;
            dc.DrawRectangle(body, null, new Rect(x - 0.42 * u, tip - 25 * u, 0.84 * u, 26 * u));
            dc.DrawRectangle(body, null, new Rect(x - 2.4 * u, tip - 1.6 * u, 4.8 * u, 2 * u));
            for (var k = 0; k < 9; k++) dc.DrawEllipse(body, new Pen(N.B(rim, 0.5f), 0.12 * u), new Point(x, tip - (4.4 + k * 1.75) * u), (2.5 - k * 0.14) * u, 0.55 * u);
            dc.DrawEllipse(body, null, new Point(x, tip - 21.5 * u), 0.9 * u, 1.7 * u);
            dc.DrawEllipse(N.B(rim), null, new Point(x, tip - 25 * u), 0.6 * u, 0.9 * u);
        });
        p.Draw(dc => { foreach (var w in windows) dc.DrawRectangle(N.B(window, 0.55f), null, w); }, blur: (float)(1.6 * u), additive: true);
        p.Draw(dc => { foreach (var w in windows) dc.DrawRectangle(N.B(window, 0.55f), null, w); }, blur: (float)(8 * u), additive: true, opacity: 0.8f);
    }

    public static void Torii(Picture p, double x, double ground, double height, Vector3 red, Vector3 dark, Vector3 rim)
    {
        double u = height / 100;
        p.Draw(dc =>
        {
            var wood = new LinearGradientBrush(N.ToColor(red * 0.55f), N.ToColor(red), 0);
            var shade = N.B(dark);
            void Column(double cx, double lean)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(cx - 4.3 * u, ground), true, true);
                    c.LineTo(new Point(cx - 3.5 * u + lean, ground - 86 * u), true, false);
                    c.LineTo(new Point(cx + 3.5 * u + lean, ground - 86 * u), true, false);
                    c.LineTo(new Point(cx + 4.3 * u, ground), true, false);
                }
                dc.DrawGeometry(wood, null, g);
                dc.DrawRectangle(shade, null, new Rect(cx - 5.2 * u, ground - 9 * u, 10.4 * u, 12 * u));
                dc.DrawLine(new Pen(N.B(rim, 0.55f), 0.7 * u), new Point(cx + 3.6 * u, ground - 9 * u), new Point(cx + 3.0 * u + lean, ground - 84 * u));
            }
            // Stützpfeiler vorn und hinten (Ryōbu-Bauweise), dann die Hauptsäulen
            foreach (var s in new[] { -1, 1 })
                foreach (var o in new[] { -13.5, 13.5 })
                {
                    dc.DrawRectangle(N.B(red * 0.42f), null, new Rect(x + s * 37 * u + o * u - 1.9 * u, ground - 40 * u, 3.8 * u, 42 * u));
                    dc.DrawRectangle(shade, null, new Rect(x + s * 37 * u + o * u - 3.2 * u, ground - 42.5 * u, 6.4 * u, 2.8 * u));
                    dc.DrawRectangle(shade, null, new Rect(x + s * 37 * u + o * u - 2.6 * u, ground - 6 * u, 5.2 * u, 8 * u));
                }
            foreach (var s in new[] { -1, 1 })
            {
                dc.DrawRectangle(N.B(red * 0.5f), null, new Rect(x + s * 37 * u - 17 * u, ground - 33 * u, 34 * u, 2.8 * u));
                Column(x + s * 37 * u, -s * 2.6 * u);
            }
            dc.DrawRectangle(wood, null, new Rect(x - 47 * u, ground - 71 * u, 94 * u, 6.6 * u));
            dc.DrawRectangle(N.B(rim, 0.35f), null, new Rect(x - 47 * u, ground - 71 * u, 94 * u, 0.7 * u));
            dc.DrawRectangle(shade, null, new Rect(x - 4.4 * u, ground - 86 * u, 8.8 * u, 15.4 * u));
            dc.DrawRectangle(N.B(new Vector3(0.75f, 0.62f, 0.35f), 0.75f), new Pen(shade, 0.4 * u), new Rect(x - 3.1 * u, ground - 84.4 * u, 6.2 * u, 12 * u));
            StreamGeometry Beam(double half, double y0, double thick, double lift)
            {
                var g = new StreamGeometry();
                using var c = g.Open();
                c.BeginFigure(new Point(x - half, y0 - lift), true, true);
                c.QuadraticBezierTo(new Point(x - half * 0.45, y0), new Point(x, y0), true, false);
                c.QuadraticBezierTo(new Point(x + half * 0.45, y0), new Point(x + half, y0 - lift), true, false);
                c.LineTo(new Point(x + half - 3 * u, y0 + thick - lift * 0.86), true, false);
                c.QuadraticBezierTo(new Point(x + half * 0.42, y0 + thick), new Point(x, y0 + thick), true, false);
                c.QuadraticBezierTo(new Point(x - half * 0.42, y0 + thick), new Point(x - half + 3 * u, y0 + thick - lift * 0.86), true, false);
                return g;
            }
            dc.DrawGeometry(wood, null, Beam(58 * u, ground - 91.5 * u, 6 * u, 5.4 * u));
            dc.DrawGeometry(shade, null, Beam(64 * u, ground - 98 * u, 6.8 * u, 7.4 * u));
            dc.DrawGeometry(null, new Pen(N.B(rim, 0.7f), 0.6 * u), Beam(64 * u, ground - 98 * u, 0.1 * u, 7.4 * u));
        });
    }

    public static void Lantern(Picture p, double x, double y, double height, Vector3 stone, Vector3 light)
    {
        double u = height / 100;
        p.Draw(dc =>
        {
            var b = N.B(stone);
            dc.DrawRectangle(b, null, new Rect(x - 20 * u, y - 8 * u, 40 * u, 10 * u));
            dc.DrawRectangle(b, null, new Rect(x - 7 * u, y - 50 * u, 14 * u, 44 * u));
            dc.DrawRectangle(b, null, new Rect(x - 18 * u, y - 56 * u, 36 * u, 7 * u));
            dc.DrawRectangle(b, null, new Rect(x - 13 * u, y - 78 * u, 26 * u, 23 * u));
            dc.DrawRectangle(N.B(light), null, new Rect(x - 8 * u, y - 74 * u, 16 * u, 15 * u));
            dc.DrawGeometry(b, null, Geometry.Parse(FormattableString.Invariant($"M{x - 27 * u},{y - 76 * u} Q{x - 12 * u},{y - 84 * u} {x - 5 * u},{y - 93 * u} L{x + 5 * u},{y - 93 * u} Q{x + 12 * u},{y - 84 * u} {x + 27 * u},{y - 76 * u} Z")));
            dc.DrawEllipse(b, null, new Point(x, y - 96 * u), 4.5 * u, 5.5 * u);
        });
        p.Draw(dc => dc.DrawEllipse(N.B(light, 0.8f), null, new Point(x, y - 67 * u), 14 * u, 14 * u), blur: (float)(12 * u), additive: true);
        p.Draw(dc => dc.DrawEllipse(N.B(light, 0.45f), null, new Point(x, y - 67 * u), 34 * u, 30 * u), blur: (float)(42 * u), additive: true);
    }

    /// <summary>Unregelmäßiges Ufer mit Büschen, von x0 bis x1, das zu den Enden ausläuft.</summary>
    public static void Shore(Picture p, float x0, float x1, float waterline, float height, int seed, Vector3 dark, Vector3 rim) => p.Shade((x, y, c) =>
    {
        if (x < x0 || x > x1 || y > waterline + 6) return c;
        var span = N.Smooth(x0, x0 + 220, x) * N.Smooth(x1, x1 - 220, x);
        var line = waterline + 2 - span * height * (0.45f + 0.55f * N.Fbm(x * 0.006f, 4, seed, 3)) - span * 9 * N.Fbm(x * 0.09f, 9, seed + 1, 4);
        var bottom = waterline + span * 5 * (N.Fbm(x * 0.03f, 1, seed + 6, 3) - 0.3f);
        var mask = N.Smooth(line - 0.8f, line + 0.8f, y) * N.Smooth(bottom + 0.8f, bottom - 0.8f, y);
        var edge = N.Gauss(y - line, 2.4f) * 0.5f;
        return Vector3.Lerp(c, Vector3.Lerp(dark, rim, edge), mask);
    });

    /// <summary>Dichter Nadelwald: viele einzelne Tannen, hinten kleiner und heller.</summary>
    public static void Pines(Picture p, int count, int seed, Func<Random, Point> place, double min, double max, Vector3 dark, Vector3 frost, float frostAmount) => p.Draw(dc =>
    {
        var random = new Random(seed);
        var trees = Enumerable.Range(0, count).Select(_ => (At: place(random), H: min + (max - min) * Math.Pow(random.NextDouble(), 1.4))).OrderBy(t => t.At.Y);
        foreach (var (at, h) in trees)
        {
            var layers = 9 + random.Next(4);
            var tone = 0.85f + 0.3f * (float)random.NextDouble();
            var body = N.B(dark * tone);
            var snow = N.B(Vector3.Lerp(dark, frost, 0.75f), frostAmount);
            dc.DrawRectangle(body, null, new Rect(at.X - h * 0.012, at.Y - h * 0.12, h * 0.024, h * 0.13));
            for (var i = layers - 1; i >= 0; i--)
            {
                double t = (i + 1.0) / layers, y = at.Y - h * (1 - t * 0.92), half = h * 0.19 * Math.Pow(t, 0.85) * (0.85 + random.NextDouble() * 0.3), up = h * 0.17;
                double sagL = h * 0.02 * random.NextDouble(), sagR = h * 0.02 * random.NextDouble();
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(at.X, y - up), true, true);
                    c.QuadraticBezierTo(new Point(at.X + half * 0.35, y - up * 0.35), new Point(at.X + half, y + sagR), true, false);
                    c.QuadraticBezierTo(new Point(at.X + half * 0.5, y - h * 0.008), new Point(at.X, y + h * 0.006), true, false);
                    c.QuadraticBezierTo(new Point(at.X - half * 0.5, y - h * 0.008), new Point(at.X - half, y + sagL), true, false);
                    c.QuadraticBezierTo(new Point(at.X - half * 0.35, y - up * 0.35), new Point(at.X, y - up), true, false);
                }
                dc.DrawGeometry(body, null, g);
                if (frostAmount > 0)
                {
                    dc.DrawLine(new Pen(snow, h * 0.011), new Point(at.X + half * 0.22, y - up * 0.42), new Point(at.X + half * 0.93, y + sagR - h * 0.004));
                    dc.DrawLine(new Pen(snow, h * 0.008), new Point(at.X - half * 0.25, y - up * 0.40), new Point(at.X - half * 0.90, y + sagL - h * 0.004));
                }
            }
        }
    });
}
