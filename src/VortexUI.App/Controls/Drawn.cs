using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace VortexUI.App;

/// <summary>Grundlage aller selbst gezeichneten Elemente. Der Mac hat dafür eine eigene Fassung.</summary>
public abstract class Drawn : FrameworkElement;

/// <summary>Pinsel und Zeichenflächen, die WPF und Avalonia verschieden anlegen. Der Mac hat dafür eine eigene Fassung.</summary>
public static class Paint
{
    public static LinearGradientBrush Linear(Color from, Color to, double angle) => new(from, to, angle);
    public static LinearGradientBrush Linear(Color from, Color to, Point start, Point end) => new(from, to, start, end);
    public static LinearGradientBrush Linear(IEnumerable<GradientStop> stops, double angle) => new(new GradientStopCollection(stops), angle);
    /// <param name="absolute">Punkte in den Koordinaten der Zeichenfläche statt als Anteil der gefüllten Form.</param>
    public static LinearGradientBrush Linear(IEnumerable<GradientStop> stops, Point start, Point end, bool absolute = false) =>
        new(new GradientStopCollection(stops), start, end) { MappingMode = absolute ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox };

    public static RadialGradientBrush Radial(Color inner, Color outer, Point? origin = null, double radius = 0.5) => Radial([new(inner, 0), new(outer, 1)], origin, radius);
    public static RadialGradientBrush Radial(IEnumerable<GradientStop> stops, Point? origin = null, double radius = 0.5, Point? center = null, bool absolute = false) =>
        new(new GradientStopCollection(stops))
        {
            Center = center ?? new Point(0.5, 0.5), GradientOrigin = origin ?? center ?? new Point(0.5, 0.5), RadiusX = radius, RadiusY = radius,
            MappingMode = absolute ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox,
        };

    /// <param name="area">Fester Ausschnitt in den Koordinaten des Elements statt der ganzen Fläche.</param>
    public static Brush Picture(ImageSource image, Stretch stretch = Stretch.UniformToFill, Rect? area = null)
    {
        var brush = new ImageBrush(image) { Stretch = stretch };
        if (area is { } rect) (brush.ViewportUnits, brush.Viewport) = (BrushMappingMode.Absolute, rect);
        return brush;
    }

    public static Brush Fade(Brush brush, double opacity)
    {
        brush = brush.Clone();
        brush.Opacity *= opacity;
        return brush;
    }

    /// <summary>Anteil der gefüllten Fläche.</summary>
    public static Transform Matrix(double a, double b, double c, double d, double x, double y) => new MatrixTransform(a, b, c, d, x, y);
    public static double Share(double value) => value;
    public static DrawingContext On(DrawingGroup group) => group.Open();

    /// <summary>Drehpunkt als Anteil des Elements.</summary>
    public static Point Origin(double x, double y) => new(x, y);

    /// <summary>Weiches Bühnenlicht aus einem Cover. Der Zwischenspeicher sorgt dafür, dass es nur einmal gerechnet wird.</summary>
    public static FrameworkElement Backlight(ImageSource image) =>
        new Image { Source = image, Stretch = Stretch.UniformToFill, Margin = new Thickness(-60), Effect = new BlurEffect { Radius = 70, RenderingBias = RenderingBias.Performance }, CacheMode = new BitmapCache(0.3) };

    /// <summary>Pendelt endlos zwischen zwei Winkeln. 24 Bilder je Sekunde genügen und schonen die Grafikkarte.</summary>
    public static void Swing(RotateTransform turn, double angle, double seconds)
    {
        var swing = new DoubleAnimation(-angle, angle, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(swing, 24);
        turn.BeginAnimation(RotateTransform.AngleProperty, swing);
    }
}
