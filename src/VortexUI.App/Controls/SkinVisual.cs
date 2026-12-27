namespace VortexUI.App;

/// <summary>Aufgelöstes Aussehen der eigenen VortexUI-Flächen um ein fremdes Fenster. Unveränderlich, damit es zwischen Threads wandern darf.</summary>
public sealed record SkinLook(Color Accent, Color Outline, double OutlineWidth, double Radius, double Shadow, double Glow, double Gloss, Color Tint, double TintAlpha)
{
    public static SkinLook From(AppDesign design, string accent)
    {
        var own = ThemeService.Parse(design.Accent.Length > 0 ? design.Accent : accent, Colors.MediumPurple);
        return new SkinLook(own, design.Outline == AppDesign.AccentColor ? own : ThemeService.Parse(design.Outline, own), design.OutlineWidth, design.Radius, design.Shadow, design.Glow,
            design.HasGloss ? design.Gloss : 0, ThemeService.Parse(design.Background, Colors.Black), design.HasTint ? design.BackgroundStrength : 0);
    }

    /// <summary>Platz, den Umrandung, Schatten und Leuchten rund um das Fenster brauchen.</summary>
    public double Padding => Math.Ceiling(OutlineWidth + Math.Max(Shadow > 0 ? ShadowSize + ShadowDrop : 0, Glow > 0 ? GlowSize : 0) + 2);
    public double ShadowSize => 12 + 22 * Shadow;
    public double ShadowDrop => 3 + 7 * Shadow;
    public double GlowSize => 10 + 20 * Glow;
}

public enum SkinPart { Under, Over }

/// <summary>
/// Zeichnet, was VortexUI selbst zu einem App-Design beiträgt. „Under“ liegt hinter dem Fenster (Umrandung, Schatten, Leuchten, Tönung),
/// „Over“ darüber (Glanz und Lichtkante). Dieselbe Klasse zeichnet die Vorschau in den Einstellungen.
/// </summary>
public sealed class SkinVisual(SkinPart part) : FrameworkElement
{
    private SkinLook? _look;
    private double _windowRadius;
    private Thickness _inset;

    /// <param name="inset">Abstand der Fensterkanten zu den Kanten dieses Elements.</param>
    /// <param name="windowRadius">Rundung, die Windows dem Fenster selbst gibt.</param>
    public void Set(SkinLook look, double windowRadius, Thickness inset)
    {
        if (_look == look && _windowRadius == windowRadius && _inset == inset) return;
        (_look, _windowRadius, _inset) = (look, windowRadius, inset);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_look is not { } look || ActualWidth < 8 || ActualHeight < 8) return;
        var window = new Rect(_inset.Left, _inset.Top, Math.Max(1, ActualWidth - _inset.Left - _inset.Right), Math.Max(1, ActualHeight - _inset.Top - _inset.Bottom));
        if (part == SkinPart.Over) DrawGloss(dc, look, window);
        else DrawUnder(dc, look, window);
    }

    private static Geometry Rounded(Rect rect, double radius)
    {
        radius = Math.Max(0, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2));
        return new RectangleGeometry(rect, radius, radius);
    }

    private void DrawUnder(DrawingContext dc, SkinLook look, Rect window)
    {
        var width = look.OutlineWidth;
        var outer = Rect.Inflate(window, width, width);
        var radius = width > 0 ? Math.Clamp(look.Radius, 0, AppDesign.MaxRadius(width, _windowRadius)) : _windowRadius;
        var shape = Rounded(outer, radius);

        if (look.Shadow > 0 || look.Glow > 0)
        {
            var around = Geometry.Combine(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)), shape, GeometryCombineMode.Exclude, null);
            around.Freeze();
            dc.PushClip(around);
            if (look.Shadow > 0)
            {
                var drop = outer;
                drop.Offset(0, look.ShadowDrop);
                Halo(dc, drop, radius, look.ShadowSize, Colors.Black, 0.62 * look.Shadow);
            }
            if (look.Glow > 0) Halo(dc, outer, radius, look.GlowSize, look.Accent, 0.75 * look.Glow);
            dc.Pop();
        }
        if (look.TintAlpha > 0) dc.DrawGeometry(ThemeService.Solid(ThemeService.WithAlpha(look.Tint, (byte)(look.TintAlpha * 255))), null, Rounded(window, _windowRadius));
        if (width <= 0) return;

        // Der Ring reicht einen halben Punkt unter das Fenster, sonst blitzt an dessen Kante der Hintergrund durch.
        var ring = Geometry.Combine(shape, Rounded(Rect.Inflate(window, -0.5, -0.5), Math.Max(0, _windowRadius - 0.5)), GeometryCombineMode.Exclude, null);
        ring.Freeze();
        var brush = new LinearGradientBrush(
        [
            new(ThemeService.Mix(look.Outline, Colors.White, 0.38), 0), new(look.Outline, 0.3), new(ThemeService.Mix(look.Outline, Colors.Black, 0.22), 0.72), new(ThemeService.Mix(look.Outline, Colors.White, 0.16), 1),
        ], new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        dc.DrawGeometry(brush, null, ring);
    }

    /// <summary>Weicher Saum aus vier Kanten und vier Ecken. Kommt ohne Effekt aus und bleibt auch bei großen Fenstern billig.</summary>
    private static void Halo(DrawingContext dc, Rect rect, double radius, double size, Color color, double strength)
    {
        var reach = radius + size;
        GradientStopCollection Stops(double from)
        {
            var stops = new GradientStopCollection();
            for (var i = 0; i <= 6; i++)
            {
                var t = i / 6.0;
                stops.Add(new GradientStop(ThemeService.WithAlpha(color, (byte)(255 * strength * Math.Pow(1 - t, 2.2))), from + (1 - from) * t));
            }
            return stops;
        }
        void Corner(double cx, double cy, double x, double y)
        {
            var brush = new RadialGradientBrush(Stops(radius / reach)) { MappingMode = BrushMappingMode.Absolute, Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = reach, RadiusY = reach };
            brush.Freeze();
            dc.DrawRectangle(brush, null, new Rect(x, y, reach, reach));
        }
        void Edge(Rect area, Point from, Point to)
        {
            if (area.Width <= 0 || area.Height <= 0) return;
            var brush = new LinearGradientBrush(Stops(0), from, to) { MappingMode = BrushMappingMode.Absolute };
            brush.Freeze();
            dc.DrawRectangle(brush, null, area);
        }
        double l = rect.Left + radius, t = rect.Top + radius, r = rect.Right - radius, b = rect.Bottom - radius;
        // Der Schatten ist nach unten versetzt. Ohne gefüllte Mitte bliebe zwischen Fenster und Saum ein heller Streifen.
        var full = ThemeService.Solid(ThemeService.WithAlpha(color, (byte)(255 * strength)));
        dc.DrawRectangle(full, null, new Rect(l, rect.Top, Math.Max(0, r - l), rect.Height));
        dc.DrawRectangle(full, null, new Rect(rect.Left, t, radius, Math.Max(0, b - t)));
        dc.DrawRectangle(full, null, new Rect(r, t, radius, Math.Max(0, b - t)));
        Corner(l, t, l - reach, t - reach); Corner(r, t, r, t - reach); Corner(l, b, l - reach, b); Corner(r, b, r, b);
        Edge(new Rect(l, rect.Top - size, Math.Max(0, r - l), size), new Point(0, rect.Top), new Point(0, rect.Top - size));
        Edge(new Rect(l, rect.Bottom, Math.Max(0, r - l), size), new Point(0, rect.Bottom), new Point(0, rect.Bottom + size));
        Edge(new Rect(rect.Left - size, t, size, Math.Max(0, b - t)), new Point(rect.Left, 0), new Point(rect.Left - size, 0));
        Edge(new Rect(rect.Right, t, size, Math.Max(0, b - t)), new Point(rect.Right, 0), new Point(rect.Right + size, 0));
    }

    /// <summary>Glanz über dem Fenster. Bewusst zart: Text darunter muss lesbar bleiben.</summary>
    private void DrawGloss(DrawingContext dc, SkinLook look, Rect window)
    {
        var g = look.Gloss;
        if (g <= 0) return;
        byte A(double a) => (byte)Math.Clamp(255 * a, 0, 255);
        var shape = Rounded(window, _windowRadius);
        shape.Freeze();
        dc.PushClip(shape);
        var sheen = new LinearGradientBrush([new(Color.FromArgb(A(0.13 * g), 255, 255, 255), 0), new(Color.FromArgb(A(0.035 * g), 255, 255, 255), 0.42), new(Color.FromArgb(0, 255, 255, 255), 0.46)], new Point(0, 0), new Point(0.72, 1));
        sheen.Freeze();
        dc.DrawRectangle(sheen, null, window);
        var foot = Math.Min(140, window.Height * 0.3);
        var glow = new LinearGradientBrush(ThemeService.WithAlpha(look.Accent, 0), ThemeService.WithAlpha(look.Accent, A(0.12 * g)), 90);
        glow.Freeze();
        dc.DrawRectangle(glow, null, new Rect(window.Left, window.Bottom - foot, window.Width, foot));
        dc.Pop();
        var edge = new LinearGradientBrush([new(Color.FromArgb(A(0.75 * g), 255, 255, 255), 0), new(Color.FromArgb(A(0.18 * g), 255, 255, 255), 0.35), new(ThemeService.WithAlpha(look.Accent, A(0.2 * g)), 0.7), new(ThemeService.WithAlpha(ThemeService.Mix(look.Accent, Colors.White, 0.4), A(0.55 * g)), 1)], new Point(0, 0), new Point(1, 1));
        edge.Freeze();
        var pen = new Pen(edge, 1.2);
        pen.Freeze();
        dc.DrawGeometry(null, pen, Rounded(Rect.Inflate(window, -0.6, -0.6), Math.Max(0, _windowRadius - 0.6)));
    }
}
