/// <summary>Prüfungen für die Bewegungen von Leiste und Fenstern. Beides rechnet ohne Oberfläche und lässt sich deshalb vollständig nachrechnen.</summary>
internal static class MotionTests
{
    private static void Is<T>(T expected, T actual, string what = "Wert")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: erwartet {expected}, war {actual}");
    }

    private static void True(bool condition, string what) { if (!condition) throw new Exception(what); }
    private static void Near(double expected, double actual, double tolerance, string what) { if (!(Math.Abs(expected - actual) <= tolerance)) throw new Exception($"{what}: erwartet {expected:0.###}, war {actual:0.###}"); }

    public static void Run(Action<string, Action> test, string folder)
    {
        Console.WriteLine("Bewegung der Taskleiste");
        test("Federn kommen bei jeder Bildrate am selben Ort an", () =>
        {
            foreach (var damping in new[] { 1, 0.86, 0.66 })
            {
                var ends = new List<double>();
                foreach (var rate in new[] { 30.0, 60, 164 })
                {
                    var spring = new Spring();
                    for (var t = 0.0; t < 0.2 - 1e-9; t += 1 / rate) spring.Step(100, Math.Min(1 / rate, 0.2 - t), 3, damping);
                    ends.Add(spring.Value);
                }
                Near(ends[0], ends[1], 1e-6, "30 und 60 Hz"); Near(ends[0], ends[2], 1e-6, "30 und 164 Hz");
            }
        });
        test("Jeder Hover-Stil kommt zur Ruhe, bleibt in Grenzen und bildet sich ganz zurück", () =>
        {
            foreach (var style in Enum.GetValues<HoverStyle>())
            {
                var settings = new TaskbarMotionSettings { Style = style, Strength = 2, Speed = 0.5 };
                settings.Normalize();
                var motion = new BarMotion();
                motion.Enter(200, 46, 46);
                int frames = Settle(motion, settings);
                True(frames is > 5 and < 600, $"{style} braucht {frames} Bilder");
                Near(200, motion.Pose.Center, 0.01, style + " Mitte"); Near(1, motion.Pose.Presence, 1e-6, style + " Stärke"); Is(0.0, motion.Pose.Light, style + " Licht");
                True(motion.Influence(200, 52, settings) > motion.Influence(252, 52, settings), style + ": Nachbar ist stärker");
                motion.Enter(400, 46, 46);
                Settle(motion, settings);
                Near(400, motion.Pose.Center, 0.01, style + " nächste Mitte");
                motion.Leave();
                frames = Settle(motion, settings);
                True(frames < 600 && motion.Pose is { Presence: 0, Bulge: 0, TileLength: 0, Lift: 0 }, $"{style}: Rest nach {frames} Bildern: {motion.Pose}");
                Is(0.0, motion.Influence(400, 52, settings), style + " Einfluss in Ruhe");
            }

            static int Settle(BarMotion motion, TaskbarMotionSettings settings)
            {
                var frames = 0;
                for (; motion.IsMoving && frames < 2000; frames++)
                {
                    motion.Step(1 / 60.0, settings);
                    var p = motion.Pose;
                    True(double.IsFinite(p.Center + p.Bulge + p.BulgeWidth + p.TileLength + p.TileThickness + p.Lift + p.Light) && p.Bulge is >= 0 and <= BarMotion.MaxBulge && p.Presence is >= 0 and <= 1, "außerhalb der Grenzen: " + p);
                }
                return frames;
            }
        });
        test("Ohne Animation steht der Endzustand sofort", () =>
        {
            var motion = new BarMotion();
            var settings = new TaskbarMotionSettings();
            motion.Enter(120, 46, 46);
            motion.Settle(settings);
            True(!motion.IsMoving, "bewegt sich"); Near(120, motion.Pose.Center, 1e-9, "Mitte"); Is(1.0, motion.Pose.Presence);
            motion.Leave();
            motion.Settle(settings);
            Is(0.0, motion.Pose.Presence);
        });

        Console.WriteLine("Bewegung der Fenster");
        var window = new MotionRect(500, 200, 1300, 700);
        test("Am Ziel deckt sich das Bild genau mit dem Fenster, am Anfang mit dem Symbol", () => Each((s, side, anchor, what) =>
        {
            var slices = new MotionSlice[60];
            MotionShape.Compute(s, 1, window, anchor, side, slices);
            var all = Bounds(slices);
            Near(window.Left, all.Left, 1e-6, what); Near(window.Top, all.Top, 1e-6, what); Near(window.Right, all.Right, 1e-6, what); Near(window.Bottom, all.Bottom, 1e-6, what);
            Is(1.0, MotionShape.Opacity(s, 1), what + " Deckkraft");
            if (s.Style is WindowMotionStyle.FadeScale or WindowMotionStyle.MinimalMotion) return;
            MotionShape.Compute(s, 0, window, anchor, side, slices);
            all = Bounds(slices);
            True(all.Left >= anchor.Left - 1 && all.Right <= anchor.Right + 1 && all.Top >= anchor.Top - 1 && all.Bottom <= anchor.Bottom + 1, $"{what}: beginnt bei {all}");
        }));
        test("Streifen schließen lückenlos an und überdecken das ganze Fensterbild", () => Each((s, side, anchor, what) =>
        {
            var slices = new MotionSlice[60];
            for (var o = 0.0; o <= 1; o += 0.05)
            {
                MotionShape.Compute(s, o, window, anchor, side, slices);
                Near(0, slices[0].SourceFrom, 1e-9, what); Near(1, slices[^1].SourceTo, 1e-9, what);
                for (var i = 1; i < slices.Length; i++)
                {
                    Near(slices[i - 1].SourceTo, slices[i].SourceFrom, 1e-9, what + " Bildanteil");
                    var (a, b) = (slices[i - 1].Target, slices[i].Target);
                    var gap = side switch { MotionSide.Bottom => b.Top - a.Bottom, MotionSide.Top => a.Top - b.Bottom, MotionSide.Right => b.Left - a.Right, _ => a.Left - b.Right };
                    Near(0, gap, 1e-6, $"{what} Lücke bei Öffnung {o:0.00}");
                    True(double.IsFinite(b.Width + b.Height) && b.Width >= 0 && b.Height >= 0, what + ": Streifen kehrt sich um");
                }
            }
        }));
        test("Schräge Kanten bleiben auch bei großen Fenstern und weitem Weg fein gestuft", () =>
        {
            var wide = new MotionRect(400, 60, 2500, 1300);
            foreach (var style in new[] { WindowMotionStyle.TaskbarMorph, WindowMotionStyle.LiquidExpansion, WindowMotionStyle.VortexFlow })
                foreach (var strength in new[] { 0, 0.7, 1.0 })
                {
                    var slices = new MotionSlice[52];
                    double worst = 0;
                    for (var o = 0.0; o <= 1; o += 0.02)
                    {
                        MotionShape.Compute(new WindowMotionSettings { Style = style, Strength = strength }, o, wide, new MotionRect(280, 1390, 320, 1430), MotionSide.Bottom, slices);
                        for (var i = 1; i < slices.Length; i++) worst = Math.Max(worst, Math.Max(Math.Abs(slices[i].Target.Left - slices[i - 1].Target.Left), Math.Abs(slices[i].Target.Right - slices[i - 1].Target.Right)));
                    }
                    True(worst < (style == WindowMotionStyle.VortexFlow ? 26 : 11), $"{style}/{strength}: Stufe von {worst:0.0} px");
                }
        });
        test("Kein Bild springt, auch nicht bei der Landung", () => Each((s, side, anchor, what) =>
        {
            var slices = new MotionSlice[60];
            MotionRect? before = null;
            // Mehr als ein Zehntel des ganzen Wegs darf auch im schnellsten Moment nicht auf ein einzelnes von 60 Bildern fallen.
            var way = Math.Max(Math.Abs(anchor.Left - window.Left) + Math.Abs(anchor.Right - window.Right), Math.Abs(anchor.Top - window.Top) + Math.Abs(anchor.Bottom - window.Bottom));
            for (var i = 0; i <= 60; i++)
            {
                MotionShape.Compute(s, MotionShape.Openness(i / 60.0, true), window, anchor, side, slices);
                var now = Bounds(slices);
                if (before is { } b) True(Math.Max(Math.Abs(now.Left - b.Left) + Math.Abs(now.Right - b.Right), Math.Abs(now.Top - b.Top) + Math.Abs(now.Bottom - b.Bottom)) < way * 0.1, $"{what}: Sprung bei Bild {i}");
                before = now;
            }
        }));
        test("Öffnen und Schließen beginnen und enden genau und laufen nie zurück", () =>
        {
            foreach (var opening in new[] { true, false })
            {
                Near(opening ? 0 : 1, MotionShape.Openness(0, opening), 1e-12, "Anfang"); Near(opening ? 1 : 0, MotionShape.Openness(1, opening), 1e-12, "Ende");
                for (var i = 1; i <= 100; i++) True((MotionShape.Openness(i / 100.0, opening) - MotionShape.Openness((i - 1) / 100.0, opening)) * (opening ? 1 : -1) > 0, "läuft zurück");
            }
        });
        test("Bildanteile passen zur Seite der Leiste", () =>
        {
            var slice = new MotionSlice(window, 0.2, 0.3);
            Is(new MotionRect(0, 0.2, 1, 0.3), MotionShape.Source(slice, MotionSide.Bottom)); Is(new MotionRect(0.2, 0, 0.3, 1), MotionShape.Source(slice, MotionSide.Right));
            Near(0.7, MotionShape.Source(slice, MotionSide.Top).Top, 1e-9, "oben"); Near(0.8, MotionShape.Source(slice, MotionSide.Left).Right, 1e-9, "links");
        });
        test("Unsinnige Bewegungswerte werden bereinigt", () =>
        {
            var settings = new VortexSettings();
            settings.Animations.Windows = new WindowMotionSettings { Duration = 1e9, Strength = double.NaN, Scale = -4, Transparency = 9, Style = (WindowMotionStyle)99, From = (MotionOrigin)(-1), Excluded = [null!, new() { Key = " " }, new() { Key = "a.exe" }] };
            settings.Normalize();
            var w = settings.Animations.Windows;
            Is(900.0, w.Duration); Is(0.7, w.Strength); Is(0.0, w.Scale); Is(0.7, w.Transparency); Is(WindowMotionStyle.TaskbarMorph, w.Style); Is(MotionOrigin.Icon, w.From); Is(1, w.Excluded.Count);
            var copy = w.Clone();
            copy.Excluded[0].Key = "b.exe"; Is("a.exe", w.Excluded[0].Key, "Kopie hängt am Original");
            settings.Animations.Windows = null!;
            settings.Normalize();
            True(settings.Animations.Windows is not null, "fehlende Werte");
        });

        void Each(Action<WindowMotionSettings, MotionSide, MotionRect, string> check)
        {
            foreach (var style in Enum.GetValues<WindowMotionStyle>())
                foreach (var side in Enum.GetValues<MotionSide>())
                    foreach (var strength in new[] { 0, 0.7, 1 })
                    {
                        var (x, y) = side switch { MotionSide.Bottom => (880, 1400), MotionSide.Top => (880, 20), MotionSide.Left => (20, 600), _ => (2520, 600) };
                        check(new WindowMotionSettings { Style = style, Strength = strength }, side, new MotionRect(x - 20, y - 20, x + 20, y + 20), $"{style}/{side}/{strength}");
                    }
        }
    }

    private static MotionRect Bounds(MotionSlice[] slices) => new(slices.Min(s => s.Target.Left), slices.Min(s => s.Target.Top), slices.Max(s => s.Target.Right), slices.Max(s => s.Target.Bottom));
}
