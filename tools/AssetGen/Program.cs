using static VortexUI.AssetGen.N;

namespace VortexUI.AssetGen;

public static class Program
{
    /// <summary>Aufruf: AssetGen &lt;Asset-Ordner&gt; [Breite] [Szene]   oder   AssetGen shaders &lt;Shader-Ordner&gt;   oder   AssetGen mac &lt;src/VortexUI.Mac/Assets/Mac&gt;   oder   AssetGen testvideo &lt;Datei.mp4&gt;   oder   AssetGen testplayer [Sekunden] [Cover] [Titel]</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 0) { Console.Error.WriteLine("AssetGen <Asset-Ordner> [Breite=3840] [mondnacht|sakura|torii|aurora|icon]"); return 1; }
        if (args[0] == "shaders") return Shaders.Compile(args[1]);
        if (args[0] == "mac") { IconFile.WriteMac(args[1]); return 0; }
        if (args[0] == "testplayer") return TestPlayer.RunAsync(args).GetAwaiter().GetResult();
        if (args[0] == "testvideo") return TestVideo.WriteAsync(args[1]).GetAwaiter().GetResult();
        var width = args.Length > 1 ? int.Parse(args[1]) : 3840;
        var only = args.Length > 2 ? args[2] : null;
        var folder = Path.Combine(args[0], "Wallpapers");
        Directory.CreateDirectory(folder);
        if (only is null or "icon") IconFile.Write(Path.Combine(args[0], "vortex.ico"));
        foreach (var (name, scene) in new (string, Action<Picture>)[] { ("mondnacht", Scenes.Moonlight), ("sakura", Scenes.Dusk), ("torii", Scenes.Torii), ("aurora", Scenes.Aurora) })
        {
            if (only is not null && only != name) continue;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var picture = new Picture(width);
            scene(picture);
            picture.Save(Path.Combine(folder, name + ".jpg"));
            Console.WriteLine($"{name}: {watch.Elapsed.TotalSeconds:0.0} s");
        }
        return 0;
    }
}

public static class Scenes
{
    /// <summary>Vollmond über dem Fuji, Pagode am See, Kirschzweige im Vordergrund.</summary>
    public static void Moonlight(Picture p)
    {
        const float mx = 1185, my = 300;
        p.Shade((x, y, _) =>
        {
            var c = Ramp(y / 780, (0, C(0x05030F)), (0.30f, C(0x120A33)), (0.58f, C(0x2E1560)), (0.80f, C(0x5E2A86)), (1, C(0x8E3F94)));
            var cloud = Smooth(0.46f, 0.82f, Fbm(x * 0.0021f + 1.3f * Fbm(x * 0.002f, y * 0.004f, 4, 4), y * 0.0062f, 3, 6));
            var near = Gauss(x - mx, 620) * Gauss(y - my - 90, 330);
            c = Vector3.Lerp(c, Vector3.Lerp(C(0x2A1458), C(0xA05CC4), near), cloud * (0.30f + 0.45f * near));
            return c;
        });
        Motifs.Stars(p, 1500, 5, 620, 0.85f);
        Motifs.Moon(p, mx, my, 138, C(0xF3E6FF), C(0x9A4BE8), 0.85f);
        // Dünne Wolkenschleier vor dem Mond
        p.Shade((x, y, c) => Vector3.Lerp(c, C(0x6A3A9C), 0.55f * Gauss(y - my - 74, 34) * Smooth(0.44f, 0.80f, Fbm(x * 0.0036f, y * 0.022f, 57, 5)) * Gauss(x - mx, 480)));
        Motifs.Fuji(p, 1010, 372, 802, 262, C(0x2A1650), C(0xC9B2F4), C(0x8A469C), 1);
        Motifs.Ridge(p, 812, 150, 0.0040f, 12, C(0x3A1C66), C(0x7A3C94), 120, 0.85f);
        Motifs.Mist(p, 742, 34, 22, C(0xA45AB4), 0.60f);
        Motifs.Ridge(p, 822, 116, 0.0062f, 27, C(0x210E44), C(0x582C7C), 95, 0.75f);
        Motifs.Mist(p, 786, 20, 31, C(0x9A54B0), 0.62f);
        Motifs.Shore(p, 1240, 2200, 806, 58, 8, C(0x0D0620), C(0x6A3A9C));
        Motifs.Shore(p, -300, 520, 806, 42, 19, C(0x0D0620), C(0x5A3090));
        Motifs.Pines(p, 46, 6, r => { var x = r.NextDouble() < 0.6 ? 1390 + r.NextDouble() * 560 : r.NextDouble() * 330; return new Point(x, 790 - r.NextDouble() * 16); }, 34, 92, C(0x0E0722), C(0x7A4AB0), 0.12f);
        Motifs.Pagoda(p, 1622, 778, 392, C(0x0C0620), C(0xA66AE0), C(0xFF8A5C));
        // Kleine Kirschbäume am Ufer, von den Fenstern beschienen
        var far = new Motifs.BlossomTone(C(0x5A2466), C(0xB0509E), C(0xF29AD0), C(0x140A24), C(0x5A3A78));
        foreach (var (x, y, a, l, s) in new (double, double, double, double, int)[] { (1452, 786, -1.75, 74, 3), (1772, 784, -1.38, 84, 9), (1874, 790, -1.8, 92, 14), (1350, 796, -1.5, 52, 21), (118, 796, -1.35, 70, 33), (262, 798, -1.7, 50, 37) })
            Motifs.DrawTree(p, Motifs.Grow(s, new Point(x, y), a, l, 6.5, 0.2, 3), far, s, 2.5, 1.15, new Point(1622, 640));
        Motifs.Lantern(p, 1296, 806, 34, C(0x140A28), C(0xFFB070));
        Motifs.Lantern(p, 1518, 802, 30, C(0x140A28), C(0xFFB070));
        Motifs.Water(p, 806, new Vector3(0.62f, 0.56f, 0.78f), C(0x0B0522), 1, mx, C(0xE2B8FF), 0.72f);
        Motifs.Mist(p, 812, 9, 44, C(0xB06CC4), 0.36f);
        Motifs.Petals(p, 130, 8, C(0xE08AD0), C(0xFFC8EC), 1.6, 3.6, 0, 0.8f, r => { var y = 850 + Math.Pow(r.NextDouble(), 0.8) * 230; return new Point(r.NextDouble() * 1920, y); });
        p.Bloom(0.72f, 24, 0.40f);

        var light = new Point(mx, my);
        var back = new Motifs.BlossomTone(C(0x3E1650), C(0x8A3C88), C(0xD67CC4), C(0x120820), C(0x6A3E90));
        Motifs.DrawTree(p, Motifs.Grow(77, new Point(2010, -20), 2.95, 400, 14, 0.4), back, 5, 5.4, 0.55, light, blur: 1.5f, dim: 0.85f);
        Motifs.DrawTree(p, Motifs.Grow(58, new Point(-70, 190), -0.05, 300, 12, 0.4), back, 6, 5.4, 0.55, light, blur: 1.6f, dim: 0.8f);
        var front = new Motifs.BlossomTone(C(0x5C1E62), C(0xC2559F), C(0xFFB4E2), C(0x160A22), C(0x9A62C4));
        Motifs.DrawTree(p, Motifs.Grow(24, new Point(-70, -20), 0.30, 470, 21, 0.25), front, 11, 7.2, 0.62, light);
        Motifs.DrawTree(p, Motifs.Grow(91, new Point(1995, -50), 2.72, 360, 18, 0.3), front, 12, 7.2, 0.62, light);
        Motifs.Petals(p, 70, 3, C(0xE27CC6), C(0xFFD2F0), 4, 9, 0.6f, 0.85f);
        Motifs.Petals(p, 15, 13, C(0xC25AA8), C(0xF0A0DC), 15, 34, 9, 0.50f);
        p.Bloom(0.80f, 14, 0.25f);
        p.Finish(0.42f);
    }

    /// <summary>Abendrot über gestaffelten Hügeln, eingerahmt von Kirschbäumen.</summary>
    public static void Dusk(Picture p)
    {
        const float sx = 1130, sy = 610;
        p.Shade((x, y, _) =>
        {
            var c = Ramp(y / 780, (0, C(0x1E0B2E)), (0.28f, C(0x4B1A4E)), (0.55f, C(0x9C3764)), (0.78f, C(0xE36A6E)), (1, C(0xFFB083)));
            var d = MathF.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy) * 1.7f);
            c += C(0xFF8A5A) * (0.34f * Gauss(d, 260) + 0.18f * Gauss(d, 620));
            var streak = Smooth(0.47f, 0.76f, Fbm(x * 0.0017f + 1.1f * Fbm(x * 0.0016f, y * 0.006f, 14, 4), y * 0.0115f, 13, 6));
            var under = Smooth(120, 620, y);
            return Vector3.Lerp(c, Vector3.Lerp(C(0x5A2458), C(0xFF9E86), under), streak * 0.55f);
        });
        Motifs.Stars(p, 420, 15, 300, 0.45f);
        p.Shade((x, y, c) =>
        {
            var d = MathF.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy));
            var disc = Smooth(74.8f, 73.2f, d);
            return Vector3.Lerp(c, Ramp((y - sy + 74) / 148, (0, C(0xFFE9C4)), (1, C(0xFFA57A))), disc * 0.96f);
        });
        Motifs.Ridge(p, 770, 190, 0.0030f, 41, C(0xB2527A), C(0xF08C84), 150);
        Motifs.Mist(p, 690, 30, 61, C(0xFFB39A), 0.55f);
        Motifs.Ridge(p, 800, 180, 0.0042f, 46, C(0x853866), C(0xD8707E), 140);
        Motifs.Mist(p, 742, 26, 63, C(0xF79A92), 0.60f);
        Motifs.Ridge(p, 830, 150, 0.0056f, 53, C(0x5C2454), C(0xAE5070), 130);
        Motifs.Pines(p, 90, 16, r => new Point(r.NextDouble() * 1920, 800 + r.NextDouble() * 18), 20, 48, C(0x54204C), C(0xD07080), 0.10f);
        Motifs.Mist(p, 806, 20, 67, C(0xDF7C88), 0.62f);
        Motifs.Water(p, 822, new Vector3(0.80f, 0.68f, 0.76f), C(0x2A0E30), 0.9f, sx, C(0xFFC49A), 0.75f);
        Motifs.Mist(p, 828, 8, 69, C(0xF6A296), 0.42f);
        // Dunkler Hang vorn mit zwei Laternen
        p.Shade((x, y, c) =>
        {
            var line = 1012 - 92 * Smooth(760, -80, x) - 66 * Smooth(1240, 1980, x) + 16 * (Fbm(x * 0.012f, 2, 75, 4) - 0.5f);
            var grass = 9 * MathF.Pow(Value(x * 0.55f, 3, 76), 3) + 5 * Value(x * 0.21f, 5, 78);
            var mask = Smooth(line - grass - 0.8f, line - grass + 0.8f, y);
            var rim = Gauss(y - line + grass, 3.2f) * 0.55f;
            return Vector3.Lerp(c, Vector3.Lerp(C(0x1C0A20) * (1 - 0.35f * Smooth(0, 90, y - line)), C(0xC8607A), rim), mask);
        });
        Motifs.Lantern(p, 640, 1006, 74, C(0x24102A), C(0xFFC07A));
        Motifs.Lantern(p, 1580, 984, 62, C(0x24102A), C(0xFFC07A));
        p.Bloom(0.78f, 30, 0.32f);

        var light = new Point(sx, sy);
        var back = new Motifs.BlossomTone(C(0x5E1F4C), C(0xB84A76), C(0xF08A98), C(0x1E0A20), C(0xA04A64));
        Motifs.DrawTree(p, Motifs.Grow(108, new Point(1980, 300), 3.2, 300, 12, 0.4), back, 25, 5.6, 0.55, light, blur: 1.7f, dim: 0.86f);
        Motifs.DrawTree(p, Motifs.Grow(133, new Point(-60, 380), -0.2, 260, 11, 0.4), back, 26, 5.6, 0.5, light, blur: 1.7f, dim: 0.82f);
        var front = new Motifs.BlossomTone(C(0x7E2958), C(0xE06A92), C(0xFFD0D2), C(0x1C0A1C), C(0xD87A80));
        Motifs.DrawTree(p, Motifs.Grow(12, new Point(96, 985), -1.42, 560, 40, -0.2), front, 31, 7.0, 0.55, light);
        Motifs.DrawTree(p, Motifs.Grow(64, new Point(1990, -40), 2.62, 420, 20, 0.3), front, 32, 7.2, 0.62, light);
        Motifs.Petals(p, 100, 23, C(0xF08AA6), C(0xFFE0DC), 4, 9, 0.6f, 0.85f);
        Motifs.Petals(p, 16, 29, C(0xD8607E), C(0xFFB0B0), 16, 36, 9, 0.48f);
        p.Finish(0.46f);
    }

    /// <summary>Torii im flachen Wasser, Nebelbänke und Mondsichel.</summary>
    public static void Torii(Picture p)
    {
        const float mx = 1420, my = 235;
        p.Shade((x, y, _) =>
        {
            var c = Ramp(y / 760, (0, C(0x030817)), (0.35f, C(0x081B3C)), (0.68f, C(0x17406E)), (1, C(0x3F7F9E)));
            var cloud = Smooth(0.45f, 0.80f, Fbm(x * 0.0019f + Fbm(x * 0.002f, y * 0.004f, 84, 4), y * 0.0058f, 83, 6));
            return Vector3.Lerp(c, C(0x2B5E8C), cloud * 0.40f * Smooth(0, 420, y));
        });
        Motifs.Stars(p, 1100, 45, 560, 0.75f);
        // Mondsichel: beleuchteter Rand plus schwaches Erdlicht
        p.Shade((x, y, c) =>
        {
            float dx = x - mx, dy = y - my, d = MathF.Sqrt(dx * dx + dy * dy);
            c += C(0x6FB6E8) * (0.42f * Gauss(d, 70) + 0.20f * Gauss(d, 210));
            var disc = Smooth(50.8f, 49.2f, d);
            if (disc <= 0) return c;
            var inner = MathF.Sqrt((dx - 21) * (dx - 21) + (dy + 12) * (dy + 12));
            var crescent = Smooth(47, 54, inner);
            var texture = 0.88f + 0.24f * Fbm(dx * 0.05f, dy * 0.05f, 88, 5);
            return Vector3.Lerp(c, Vector3.Lerp(Vector3.Lerp(c, C(0x122C4C), 0.55f), C(0xF2FBFF) * texture, crescent), disc);
        });
        Motifs.Ridge(p, 742, 250, 0.0026f, 91, C(0x1D4A74), C(0x4A8AA8), 210);
        Motifs.Mist(p, 640, 36, 92, C(0x6FAEC4), 0.50f);
        Motifs.Ridge(p, 756, 190, 0.0040f, 95, C(0x123555), C(0x3F7C9A), 150);
        Motifs.Mist(p, 706, 26, 96, C(0x74B4C8), 0.58f);
        Motifs.Ridge(p, 770, 108, 0.0066f, 99, C(0x0A2138), C(0x2D627E), 90, 0.8f);
        Motifs.Pines(p, 130, 36, r => new Point(r.NextDouble() * 1920, 756 + r.NextDouble() * 10), 16, 46, C(0x0B2438), C(0x7FC0D4), 0.10f);
        Motifs.Mist(p, 748, 17, 98, C(0x86C2D2), 0.72f);
        Motifs.Torii(p, 1130, 800, 372, C(0xC8432F), C(0x101A28), C(0xBFE6F6));
        Motifs.Water(p, 766, new Vector3(0.66f, 0.80f, 0.92f), C(0x04101F), 0.72f, mx, C(0xCDEFFF), 0.55f);
        // Der Sockel steht im Wasser: Tor nach der Spiegelung erneut zeichnen, darunter die Spiegelung selbst
        var mirror = (Vector3[])p.Px.Clone();
        Motifs.Torii(p, 1130, 800, 372, C(0xC8432F), C(0x101A28), C(0xBFE6F6));
        var source = (Vector3[])p.Px.Clone();
        p.Shade((x, y, c) =>
        {
            if (y < 800) return c;
            float depth = y - 800, t = depth / 280;
            var wave = Fbm(x * 0.012f, depth * 0.11f / (0.3f + t), 71, 4) - 0.5f;
            var wx = x + wave * 34 * (0.12f + t);
            var wy = 800 - depth + wave * 26 * t;
            if (wx is < 860 or > 1400) return p.Sample(mirror, x, y);
            var above = p.Sample(source, wx, wy);
            var under = p.Sample(mirror, wx, wy);
            var gate = Math.Clamp((above - under).Length() * 5, 0, 1);
            return Vector3.Lerp(p.Sample(mirror, x, y), above * new Vector3(0.52f, 0.50f, 0.62f), gate * (1 - 0.65f * Smooth(0.1f, 1, t)));
        });
        p.Draw(dc =>
        {
            for (var i = 0; i < 4; i++)
                foreach (var side in new[] { -1, 1 })
                    dc.DrawEllipse(null, new Pen(B(C(0xCBEFFF), 0.24f - i * 0.05f), 1.1), new Point(1130 + side * 138, 805), 32 + i * 21, 4.5 + i * 3);
        }, blur: 0.5f);
        Motifs.Mist(p, 792, 13, 102, C(0x9AD0DC), 0.34f);
        // Kraniche
        p.Draw(dc =>
        {
            var ink = B(C(0xD8F0FA), 0.85f);
            foreach (var (x, y, s, f) in new[] { (742.0, 402.0, 1.0, 1.0), (806, 372, 0.8, 0.55), (690, 446, 0.86, 0.3), (872, 424, 0.68, 0.9), (640, 392, 0.6, 0.6) })
                dc.DrawGeometry(ink, null, Geometry.Parse(FormattableString.Invariant($"M{x - 15 * s},{y + 2 * s} L{x},{y} Q{x - 9 * s},{y - 15 * s * f} {x - 27 * s},{y - 17 * s * f} Q{x - 6 * s},{y - 19 * s * f} {x + 5 * s},{y - 1 * s} Q{x + 9 * s},{y - 14 * s * f} {x + 1 * s},{y - 24 * s * f} Q{x + 17 * s},{y - 13 * s * f} {x + 10 * s},{y + 0.5 * s} L{x + 24 * s},{y - 1.5 * s} L{x + 30 * s},{y + 0.5 * s} L{x + 9 * s},{y + 3 * s} L{x - 15 * s},{y + 4 * s} L{x - 26 * s},{y + 5 * s} Z")));
        });
        p.Bloom(0.72f, 24, 0.35f);
        var blossoms = new Motifs.BlossomTone(C(0x1C3A64), C(0x6A8AC0), C(0xD6E6FF), C(0x060C18), C(0x4E7CA4));
        Motifs.DrawTree(p, Motifs.Grow(141, new Point(-60, -10), 0.36, 400, 18, 0.3), blossoms, 41, 6.4, 0.55, new Point(mx, my), dim: 0.92f);
        Motifs.Petals(p, 34, 43, C(0x9AB8E4), C(0xE6F2FF), 3.5, 8, 0.6f, 0.75f);
        p.Finish(0.42f);
    }

    /// <summary>Polarlicht über Schneebergen, Hütte am zugefrorenen See.</summary>
    public static void Aurora(Picture p)
    {
        p.Shade((x, y, _) => Ramp(y / 760, (0, C(0x02060F)), (0.45f, C(0x061A2C)), (0.80f, C(0x0D3444)), (1, C(0x1E5560))));
        Motifs.Stars(p, 2000, 65, 660, 0.95f);
        // Jeder Vorhang: Unterkante als Kurve, darüber Strahlen, die nach oben ausbleichen.
        foreach (var (baseY, sway, length, seed, low, high, strength) in new[]
        {
            (520f, 190f, 430f, 121, C(0x2BFFA0), C(0x6A5CFF), 0.62f),
            (400f, 230f, 360f, 137, C(0x38F5B8), C(0xA05CFF), 0.42f),
            (590f, 120f, 260f, 151, C(0x1FE0A8), C(0x3F8CFF), 0.34f),
        })
            p.Shade((x, y, c) =>
            {
                var fold = (Fbm(x * 0.0015f, seed, seed, 4) - 0.5f) * 2 * sway + (Fbm(x * 0.0062f, seed + 2, seed + 3, 3) - 0.5f) * 62;
                var above = baseY + fold - y + x * 0.05f - 48;
                if (above is < -40 or > 700) return c;
                var rays = 0.42f + 0.95f * MathF.Pow(Fbm(x * 0.021f + above * 0.0012f, above * 0.0012f, seed + 7, 4), 1.5f) + 0.30f * (Value(x * 0.16f, above * 0.003f, seed + 11) - 0.5f);
                var presence = Smooth(0.30f, 0.62f, Fbm(x * 0.0021f, seed + 5, seed + 13, 3));
                var body = Smooth(-16, 26, above) * MathF.Exp(-above / (length * 0.42f));
                var color = Vector3.Lerp(low, high, Smooth(length * 0.12f, length * 0.85f, above));
                return c + color * body * rays * presence * strength + C(0xC8FFE6) * Gauss(above - 14, 13) * rays * presence * strength * 0.34f;
            });
        Motifs.SnowRange(p, 770, 420, 0.0021f, 163, C(0xBFEFE6), C(0x1B4456), C(0x0E2632), C(0x2A6A70), 560);
        Motifs.Mist(p, 706, 26, 171, C(0x4E9C98), 0.45f);
        Motifs.SnowRange(p, 800, 250, 0.0034f, 179, C(0x8FD2CC), C(0x123442), C(0x0A1E28), C(0x1E545C), 700);
        Motifs.Mist(p, 772, 18, 173, C(0x5AAAA4), 0.50f);
        Motifs.Pines(p, 240, 56, r => new Point(r.NextDouble() * 1920, 800 + r.NextDouble() * 12), 24, 74, C(0x071820), C(0xA8E4DC), 0.22f);
        Motifs.Shore(p, 1160, 2300, 822, 34, 61, C(0x6FAFB0) * 0.62f, C(0xD6FFF6));
        // Hütte
        p.Draw(dc =>
        {
            const double x = 1470, y = 806;
            var wood = B(C(0x1C1512));
            dc.DrawRectangle(wood, null, new Rect(x - 36, y - 32, 72, 34));
            for (var i = 0; i < 6; i++) dc.DrawLine(new Pen(B(C(0x3A2A20)), 0.8), new Point(x - 36, y - 28 + i * 5.4), new Point(x + 36, y - 28 + i * 5.4));
            dc.DrawRectangle(B(C(0x1A1614)), null, new Rect(x + 13, y - 72, 9, 24));
            dc.DrawGeometry(B(C(0xCDEFEA)), null, Geometry.Parse("M1422,777 L1470,740 L1518,777 L1511,779 L1470,749 L1429,779 Z"));
            dc.DrawGeometry(wood, null, Geometry.Parse("M1429,779 L1470,748 L1511,779 Z"));
            foreach (var wx in new[] { -26.0, 10.0 })
            {
                dc.DrawRectangle(B(C(0xFFC46A)), null, new Rect(x + wx, y - 24, 15, 13));
                dc.DrawLine(new Pen(wood, 1), new Point(x + wx + 7.5, y - 24), new Point(x + wx + 7.5, y - 11));
            }
            dc.DrawRectangle(B(C(0x0E0A08)), null, new Rect(x - 6, y - 23, 11, 25));
        });
        p.Draw(dc => { dc.DrawRectangle(B(C(0xFFB050), 0.7f), null, new Rect(1444, 780, 15, 13)); dc.DrawRectangle(B(C(0xFFB050), 0.7f), null, new Rect(1480, 780, 15, 13)); }, blur: 9, additive: true);
        p.Draw(dc => dc.DrawEllipse(B(C(0xFF9A40), 0.30f), null, new Point(1470, 790), 66, 24), blur: 30, additive: true);
        // Rauch aus dem Schornstein
        p.Shade((x, y, c) =>
        {
            if (y > 736 || y < 520) return c;
            var rise = 736 - y;
            var drift = 1487 + rise * 0.24f + 30 * (Fbm(rise * 0.013f, 4, 201, 3) - 0.5f) * (rise / 90);
            return Vector3.Lerp(c, C(0xA8D8D4), 0.42f * Gauss(x - drift, 4 + rise * 0.10f) * Smooth(210, 10, rise) * (0.5f + Fbm(x * 0.03f, y * 0.03f, 203, 4)));
        });
        Motifs.Water(p, 822, new Vector3(0.70f, 0.86f, 0.88f), C(0x04141C), 0.42f, 760, C(0x8FFFD8), 0.22f, 1.6f);
        // Schneeverwehungen vorn
        p.Shade((x, y, c) =>
        {
            var line = 1004 - 84 * Smooth(900, -160, x) - 60 * Smooth(1180, 2060, x) + 22 * (Fbm(x * 0.0045f, 2, 211, 4) - 0.5f);
            var mask = Smooth(line - 0.9f, line + 0.9f, y);
            if (mask <= 0) return c;
            var drift = Fbm(x * 0.006f + y * 0.004f, y * 0.022f, 213, 5);
            var snow = Vector3.Lerp(C(0x0E3440), C(0x5FA8A4), Smooth(0.25f, 0.8f, drift) * (1 - 0.6f * Smooth(0, 120, y - line)));
            return Vector3.Lerp(c, snow + C(0x9FE8DA) * 0.42f * Gauss(y - line, 3.5f), mask);
        });
        Motifs.Pines(p, 22, 88, r => { var left = r.NextDouble() < 0.55; var x = left ? -20 + Math.Pow(r.NextDouble(), 1.3) * 380 : 1930 - Math.Pow(r.NextDouble(), 1.3) * 300; return new Point(x, 965 + r.NextDouble() * 90); }, 170, 430, C(0x04101A), C(0xB8F0E6), 0.34f);
        p.Draw(dc =>
        {
            var random = new Random(91);
            for (var i = 0; i < 260; i++) { var s = 0.7 + Math.Pow(random.NextDouble(), 4) * 2.6; dc.DrawEllipse(B(C(0xE6FFFA), 0.20f + 0.5f * (float)random.NextDouble()), null, new Point(random.NextDouble() * 1920, random.NextDouble() * 1080), s, s); }
        }, blur: 0.6f);
        p.Bloom(0.70f, 30, 0.35f);
        p.Finish(0.44f);
    }
}

public static class IconFile
{
    public static void Write(string path)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        var images = sizes.Select(s => s == 256 ? Png(Render(s)) : Dib(Render(s))).ToList();
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (var i = 0; i < sizes.Length; i++)
        {
            var b = (byte)(sizes[i] == 256 ? 0 : sizes[i]);
            writer.Write(b); writer.Write(b); writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)32);
            writer.Write(images[i].Length); writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images) writer.Write(image);
    }

    /// <summary>Programmsymbol und Menüleistensymbol der Mac-Fassung.</summary>
    public static void WriteMac(string folder)
    {
        (string Type, int Size)[] entries = [("ic07", 128), ("ic08", 256), ("ic09", 512), ("ic10", 1024), ("ic11", 32), ("ic12", 64), ("ic13", 256), ("ic14", 512)];
        // macOS lässt um die Kachel einen Rand von 100 auf 1024 Punkten.
        var images = entries.Select(e => (e.Type, Data: Png(Render(e.Size, 824 / 1024.0 / 0.96)))).ToList();
        using var writer = new BinaryWriter(File.Create(Path.Combine(folder, "VortexUI.icns")));
        void Number(int value) => writer.Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value));
        writer.Write("icns"u8); Number(8 + images.Sum(i => 8 + i.Data.Length));
        foreach (var (type, data) in images) { writer.Write(System.Text.Encoding.ASCII.GetBytes(type)); Number(8 + data.Length); writer.Write(data); }

        // macOS färbt das Menüleistensymbol selbst ein, deshalb zählt nur die Deckkraft.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(0.64, 0.64));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)), null, Geometry.Parse(LeftArm));
            dc.DrawGeometry(Brushes.Black, null, Geometry.Parse(RightArm));
        }
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        File.WriteAllBytes(Path.Combine(folder, "menueleiste.png"), Png(bitmap));
    }

    private const string LeftArm = "M4,12 L30,12 L50,62 L50,90 L42,90 Z", RightArm = "M96,12 L70,12 L50,62 L50,90 L58,90 Z";

    /// <param name="fill">Anteil der Fläche, den die Kachel nutzt.</param>
    private static BitmapSource Render(int size, double fill = 1)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 100.0, size / 100.0));
            dc.PushTransform(new ScaleTransform(fill, fill, 50, 50));
            var tile = new RectangleGeometry(new Rect(2, 2, 96, 96), 23, 23);
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0x24, 0x10, 0x4A), Color.FromRgb(0x0A, 0x05, 0x1C), 90), null, tile);
            dc.PushClip(tile);
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xC0, 0xA6, 0x3B, 0xFF), Color.FromArgb(0, 0xA6, 0x3B, 0xFF)), null, new Point(50, 58), 58, 52);
            dc.Pop();
            if (size >= 32) dc.DrawGeometry(null, new Pen(new LinearGradientBrush(Color.FromArgb(0xD0, 0xD0, 0x9A, 0xFF), Color.FromArgb(0x40, 0xA6, 0x3B, 0xFF), 90), 2), new RectangleGeometry(new Rect(3, 3, 94, 94), 22, 22));
            // Kleine Größen brauchen ein größeres Zeichen, damit es lesbar bleibt.
            var scale = size < 32 ? 0.84 : 0.70;
            dc.PushTransform(new TranslateTransform(50 - 50 * scale, 51 - 51 * scale));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0xB4, 0x56, 0xFF), Color.FromRgb(0xF0, 0x5C, 0xE0), 60), null, Geometry.Parse(LeftArm));
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0xF1, 0xDC, 0xFF), Color.FromRgb(0xC8, 0x86, 0xFF), 90), null, Geometry.Parse(RightArm));
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
    }

    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static byte[] Dib(BitmapSource image)
    {
        int n = image.PixelWidth, stride = n * 4, maskStride = (n + 31) / 32 * 4;
        var pixels = new byte[stride * n];
        image.CopyPixels(pixels, stride, 0);
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(40); w.Write(n); w.Write(n * 2); w.Write((ushort)1); w.Write((ushort)32); w.Write(0); w.Write(stride * n + maskStride * n);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (var y = n - 1; y >= 0; y--) w.Write(pixels, y * stride, stride);
        w.Write(new byte[maskStride * n]);
        w.Flush();
        return stream.ToArray();
    }
}
