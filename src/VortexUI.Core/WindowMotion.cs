namespace VortexUI.Core;

public enum WindowMotionStyle { TaskbarMorph, SmoothZoom, LiquidExpansion, FadeScale, MinimalMotion, VortexFlow }

/// <summary>Wo eine Bewegung beginnt oder endet.</summary>
public enum MotionOrigin { Icon, BarCenter, Mouse, WindowCenter }

public sealed class MotionExclusion
{
    /// <summary>Programmkennung aus dem App-Verzeichnis oder Pfad der EXE.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Einstellungen der Seite „Window Motion Settings“.</summary>
public sealed class WindowMotionSettings
{
    public bool Open { get; set; } = true;
    public bool Close { get; set; } = true;
    /// <summary>Minimieren und Wiederherstellen.</summary>
    public bool Minimize { get; set; } = true;
    public WindowMotionStyle Style { get; set; } = WindowMotionStyle.TaskbarMorph;
    public double Duration { get; set; } = 340;
    /// <summary>Wie stark sich das Fenster unterwegs verformt.</summary>
    public double Strength { get; set; } = 0.7;
    public MotionOrigin From { get; set; } = MotionOrigin.Icon;
    public MotionOrigin To { get; set; } = MotionOrigin.Icon;
    /// <summary>Kleinste Größe am Symbol im Verhältnis zum Fenster. 0 = so groß wie das Symbol.</summary>
    public double Scale { get; set; }
    /// <summary>Durchsicht unterwegs. Am Ziel ist das Fenster immer voll deckend.</summary>
    public double Transparency { get; set; } = 0.1;
    public List<MotionExclusion> Excluded { get; set; } = [];

    public void Normalize()
    {
        static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        Duration = C(Duration, 120, 900, 340);
        Strength = C(Strength, 0, 1, 0.7);
        Scale = C(Scale, 0, 0.6, 0);
        Transparency = C(Transparency, 0, 0.7, 0.1);
        Excluded ??= [];
        Excluded.RemoveAll(e => string.IsNullOrWhiteSpace(e?.Key));
        if (!Enum.IsDefined(Style)) Style = WindowMotionStyle.TaskbarMorph;
        if (!Enum.IsDefined(From)) From = MotionOrigin.Icon;
        if (!Enum.IsDefined(To)) To = MotionOrigin.Icon;
    }

    public WindowMotionSettings Clone()
    {
        var copy = (WindowMotionSettings)MemberwiseClone();
        copy.Excluded = [.. Excluded.Select(e => new MotionExclusion { Key = e.Key, Name = e.Name })];
        return copy;
    }

    public static string NameOf(WindowMotionStyle style) => style switch
    {
        WindowMotionStyle.TaskbarMorph => "Taskbar Morph", WindowMotionStyle.SmoothZoom => "Smooth Zoom", WindowMotionStyle.LiquidExpansion => "Liquid Expansion",
        WindowMotionStyle.FadeScale => "Fade & Scale", WindowMotionStyle.MinimalMotion => "Minimal Motion", _ => "Vortex Flow",
    };

    public static string Describe(WindowMotionStyle style) => style switch
    {
        WindowMotionStyle.TaskbarMorph => "Das Fenster entfaltet sich aus dem Symbol",
        WindowMotionStyle.SmoothZoom => "Ruhiger Zoom auf leicht gebogener Bahn",
        WindowMotionStyle.LiquidExpansion => "Fließt wie ein Tropfen aus der Leiste",
        WindowMotionStyle.FadeScale => "Einblenden mit sanftem Wachsen",
        WindowMotionStyle.MinimalMotion => "Kurz und kaum merklich",
        _ => "Schwingt in einer S-Kurve heraus",
    };
}

/// <summary>Seite des Bildschirms, zu der hin sich ein Fenster zurückzieht.</summary>
public enum MotionSide { Bottom, Top, Left, Right }

public readonly record struct MotionRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
    public double CenterX => (Left + Right) / 2;
    public double CenterY => (Top + Bottom) / 2;
}

/// <summary>Ein Streifen des Fensters: wohin er gezeichnet wird und welcher Anteil des Fensterbilds darin steht.</summary>
public readonly record struct MotionSlice(MotionRect Target, double SourceFrom, double SourceTo);

/// <summary>
/// Form eines Fensters auf dem Weg zwischen Symbol und Endlage. Hängt nur von der Öffnung ab (0 = im Symbol, 1 = Fenster),
/// deshalb laufen Öffnen und Schließen auf derselben Bahn und lassen sich jederzeit umkehren.
/// </summary>
public static class MotionShape
{
    private const int Samples = 72;
    /// <summary>So viele Pixel darf eine schräge Kante von Streifen zu Streifen höchstens springen. Bis dahin verdeckt die Leuchtkante die Stufen.</summary>
    private const double StepLimit = 7;

    /// <summary>Ob der Stil das Fenster in Streifen zerlegt. Sonst genügt ein einziges Bild.</summary>
    public static bool IsSliced(WindowMotionStyle style) => style is WindowMotionStyle.TaskbarMorph or WindowMotionStyle.LiquidExpansion or WindowMotionStyle.VortexFlow;

    /// <summary>Tempo des Stils im Verhältnis zur eingestellten Dauer.</summary>
    public static double Pace(WindowMotionStyle style) => style switch
    {
        WindowMotionStyle.MinimalMotion => 0.5, WindowMotionStyle.FadeScale => 0.75, WindowMotionStyle.SmoothZoom => 0.9, WindowMotionStyle.VortexFlow => 1.2, WindowMotionStyle.LiquidExpansion => 1.15, _ => 1,
    };

    public static double Smooth(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>Öffnung zum Zeitpunkt t. Beim Öffnen landet das Fenster sanft, beim Schließen nimmt es zum Symbol hin Fahrt auf.</summary>
    public static double Openness(double t, bool opening)
    {
        t = Math.Clamp(t, 0, 1);
        if (opening) return 0.55 * (1 - Math.Pow(1 - t, 3)) + 0.45 * Smooth(t);
        return 1 - (0.55 * t * t + 0.45 * Smooth(t));
    }

    /// <summary>Deckkraft des Fensterbilds.</summary>
    public static double Opacity(WindowMotionSettings s, double openness)
    {
        // Am Symbol wird sanft ein- und ausgeblendet, sonst spränge dort ein winziges Fenster auf.
        var near = s.Style is WindowMotionStyle.FadeScale or WindowMotionStyle.MinimalMotion ? Smooth(openness) : Smooth(openness / 0.22);
        return Math.Clamp(near * (1 - s.Transparency * (1 - Math.Pow(openness, 3))), 0, 1);
    }

    /// <param name="slices">Wird vollständig gefüllt. Die Streifen schließen lückenlos aneinander an.</param>
    public static void Compute(WindowMotionSettings s, double openness, MotionRect window, MotionRect anchor, MotionSide side, Span<MotionSlice> slices)
    {
        var o = Math.Clamp(openness, 0, 1);
        if (o >= 1) { Fill(window, side, slices); return; }
        anchor = Enlarge(anchor, window, s.Scale);

        if (s.Style is WindowMotionStyle.FadeScale or WindowMotionStyle.MinimalMotion)
        {
            var minimal = s.Style == WindowMotionStyle.MinimalMotion;
            var size = 1 - (minimal ? 0.03 : 0.06 + 0.16 * s.Strength) * (1 - o);
            var way = (minimal ? 0.03 : 0.05 + 0.10 * s.Strength) * (1 - o);
            double cx = window.CenterX + (anchor.CenterX - window.CenterX) * way, cy = window.CenterY + (anchor.CenterY - window.CenterY) * way;
            Fill(new MotionRect(cx - window.Width * size / 2, cy - window.Height * size / 2, cx + window.Width * size / 2, cy + window.Height * size / 2), side, slices);
            return;
        }
        if (s.Style == WindowMotionStyle.SmoothZoom)
        {
            // Quer zur Leiste läuft die Bewegung etwas voraus, dadurch entsteht ein Bogen statt einer Geraden.
            double grow = Smooth(o) * 0.35 + o * 0.65, across = Lerp(grow, Math.Pow(o, 0.72), s.Strength);
            var vertical = side is MotionSide.Bottom or MotionSide.Top;
            double cx = Lerp(anchor.CenterX, window.CenterX, vertical ? across : grow), cy = Lerp(anchor.CenterY, window.CenterY, vertical ? grow : across);
            double w = Lerp(anchor.Width, window.Width, grow), h = Lerp(anchor.Height, window.Height, grow);
            Fill(new MotionRect(cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2), side, slices);
            return;
        }

        // Eigene Richtungen: a läuft vom fernen Rand des Fensters zur Leiste hin, c quer dazu.
        var (wf, wn, wc, wh) = Split(window, side);
        var (af, an, ac, ah) = Split(anchor, side);
        var delay = s.Style switch { WindowMotionStyle.LiquidExpansion => 0.25 + 0.55 * s.Strength, WindowMotionStyle.VortexFlow => 0.35 + 0.65 * s.Strength, _ => 0.25 + 0.75 * s.Strength };
        var n = slices.Length;
        // Je weiter der Weg quer zur Leiste, desto schräger würden die Kanten und desto gröber ihre Stufen. Große Wege laufen deshalb geschlossener.
        var bend = n * StepLimit / (1.85 * Math.Max(1, Math.Abs(wc - ac) + Math.Abs(wh - ah)));
        delay = 1 / Math.Sqrt(1 / (delay * delay) + 1 / (bend * bend));

        // Wo die Kanten schräg sind, liegen die Streifen dicht, im geraden Teil genügen wenige.
        Span<double> effort = stackalloc double[Samples + 1];
        var last = At(0);
        effort[0] = 0;
        for (var i = 1; i <= Samples; i++)
        {
            var next = At((double)i / Samples);
            double low = next.Center - next.Half - last.Center + last.Half, high = next.Center + next.Half - last.Center - last.Half;
            effort[i] = effort[i - 1] + Math.Max(Math.Abs(low), Math.Abs(high));
            last = next;
        }
        var even = effort[Samples] * 0.25 + 1;
        for (var i = 1; i <= Samples; i++) effort[i] += even * i / Samples;

        var from = At(0);
        double begin = 0;
        for (int i = 0, k = 1; i < n; i++)
        {
            var goal = effort[Samples] * (i + 1) / n;
            while (k < Samples && effort[k] < goal) k++;
            var end = i == n - 1 ? 1 : Math.Clamp((k - 1 + (goal - effort[k - 1]) / (effort[k] - effort[k - 1])) / Samples, begin, 1);
            var to = At(end);
            slices[i] = new MotionSlice(Join(from.Along, to.Along, (from.Center + to.Center) / 2, (from.Half + to.Half) / 2, side), begin, end);
            (from, begin) = (to, end);
        }
        return;

        (double Along, double Center, double Half) At(double x)
        {
            // Der ferne Rand eilt voraus, der Rand an der Leiste folgt zuletzt.
            var q = Math.Clamp(o * (1 + delay) - delay * x, 0, 1);
            var move = Smooth(q);
            var along = Lerp(Lerp(af, an, x), Lerp(wf, wn, x), move);
            var middle = 4 * q * (1 - q);
            switch (s.Style)
            {
                case WindowMotionStyle.LiquidExpansion:
                {
                    // Tropfen: schmaler Hals an der Leiste, Bauch in der Mitte.
                    var wide = Math.Pow(q, 1.9);
                    var belly = 1 + 0.16 * s.Strength * middle * Math.Sin(Math.PI * Math.Clamp(1.15 - x, 0, 1));
                    return (along, Lerp(ac, wc, Math.Pow(q, 1.3)), Lerp(ah, wh, wide) * belly);
                }
                case WindowMotionStyle.VortexFlow:
                {
                    var swing = Math.Sin(Math.PI * (x * 1.1 + (1 - o) * 1.7)) * middle * s.Strength;
                    var turn = 1 - 0.30 * s.Strength * middle * Math.Pow(Math.Sin(Math.PI * (x * 0.8 + o)), 2);
                    return (along, Lerp(ac, wc, move) + swing * wh * 0.30, Lerp(ah, wh, Math.Pow(q, 1.6)) * turn);
                }
                default: return (along, Lerp(ac, wc, Math.Pow(q, 1.5)), Lerp(ah, wh, Math.Pow(q, 1.5 + 0.5 * s.Strength)));
            }
        }
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    /// <summary>Vergrößert den Anfang der Bahn auf den gewünschten Anteil des Fensters.</summary>
    private static MotionRect Enlarge(MotionRect anchor, MotionRect window, double scale)
    {
        double w = Math.Max(anchor.Width, window.Width * scale) / 2, h = Math.Max(anchor.Height, window.Height * scale) / 2;
        return new MotionRect(anchor.CenterX - w, anchor.CenterY - h, anchor.CenterX + w, anchor.CenterY + h);
    }

    private static (double Far, double Near, double Center, double Half) Split(MotionRect r, MotionSide side) => side switch
    {
        MotionSide.Top => (r.Bottom, r.Top, r.CenterX, r.Width / 2),
        MotionSide.Left => (r.Right, r.Left, r.CenterY, r.Height / 2),
        MotionSide.Right => (r.Left, r.Right, r.CenterY, r.Height / 2),
        _ => (r.Top, r.Bottom, r.CenterX, r.Width / 2),
    };

    private static MotionRect Join(double from, double to, double center, double half, MotionSide side)
    {
        double low = Math.Min(from, to), high = Math.Max(from, to);
        return side is MotionSide.Bottom or MotionSide.Top ? new(center - half, low, center + half, high) : new(low, center - half, high, center + half);
    }

    private static void Fill(MotionRect rect, MotionSide side, Span<MotionSlice> slices)
    {
        var (far, near, center, half) = Split(rect, side);
        var n = slices.Length;
        for (var i = 0; i < n; i++) slices[i] = new MotionSlice(Join(Lerp(far, near, (double)i / n), Lerp(far, near, (i + 1.0) / n), center, half, side), (double)i / n, (i + 1.0) / n);
    }

    /// <summary>Quellbereich eines Streifens im Fensterbild, 0 bis 1 von links oben. Bei Leisten oben und links läuft die Zählung rückwärts.</summary>
    public static MotionRect Source(MotionSlice slice, MotionSide side) => side switch
    {
        MotionSide.Top => new(0, 1 - slice.SourceTo, 1, 1 - slice.SourceFrom),
        MotionSide.Left => new(1 - slice.SourceTo, 0, 1 - slice.SourceFrom, 1),
        MotionSide.Right => new(slice.SourceFrom, 0, slice.SourceTo, 1),
        _ => new(0, slice.SourceFrom, 1, slice.SourceTo),
    };
}
