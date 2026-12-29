using System.Windows.Media.Imaging;
using Avalonia.Media.Imaging;

namespace VortexUI.App;

/// <summary>Pinsel und Zeichenflächen für den Mac, mit denselben Aufrufen wie in Controls/Drawn.cs.</summary>
public static class Paint
{
    public static LinearGradientBrush Linear(Color from, Color to, double angle) => Linear([new(from, 0), new(to, 1)], angle);
    public static LinearGradientBrush Linear(Color from, Color to, Point start, Point end) => Linear([new(from, 0), new(to, 1)], start, end);
    public static LinearGradientBrush Linear(IEnumerable<GradientStop> stops, double angle) => Linear(stops, default, new Point(Math.Cos(angle * Math.PI / 180), Math.Sin(angle * Math.PI / 180)));
    public static LinearGradientBrush Linear(IEnumerable<GradientStop> stops, Point start, Point end, bool absolute = false) =>
        new() { GradientStops = List(stops), StartPoint = new(start, Unit(absolute)), EndPoint = new(end, Unit(absolute)) };

    public static RadialGradientBrush Radial(Color inner, Color outer, Point? origin = null, double radius = 0.5) => Radial([new(inner, 0), new(outer, 1)], origin, radius);
    public static RadialGradientBrush Radial(IEnumerable<GradientStop> stops, Point? origin = null, double radius = 0.5, Point? center = null, bool absolute = false) =>
        new()
        {
            GradientStops = List(stops), Center = new(center ?? new Point(0.5, 0.5), Unit(absolute)), GradientOrigin = new(origin ?? center ?? new Point(0.5, 0.5), Unit(absolute)),
            RadiusX = new(radius, Unit(absolute)), RadiusY = new(radius, Unit(absolute)),
        };

    private static RelativeUnit Unit(bool absolute) => absolute ? RelativeUnit.Absolute : RelativeUnit.Relative;
    private static GradientStops List(IEnumerable<GradientStop> stops) { var list = new GradientStops(); list.AddRange(stops); return list; }

    public static Brush Picture(ImageSource image, Stretch stretch = Stretch.UniformToFill, Rect? area = null)
    {
        TileBrush brush = image switch { BitmapSource b => new ImageBrush(b.Inner), DrawingImage d => new DrawingBrush { Drawing = d.Drawing }, _ => new ImageBrush(image as IImageBrushSource) };
        brush.Stretch = stretch;
        if (area is { } rect) brush.DestinationRect = new RelativeRect(rect, RelativeUnit.Absolute);
        return brush;
    }

    public static Brush Fade(Brush brush, double opacity) => brush switch
    {
        ISolidColorBrush b => new SolidColorBrush(b.Color, b.Opacity * opacity),
        LinearGradientBrush b => new LinearGradientBrush { GradientStops = b.GradientStops, StartPoint = b.StartPoint, EndPoint = b.EndPoint, Opacity = b.Opacity * opacity },
        RadialGradientBrush b => new RadialGradientBrush { GradientStops = b.GradientStops, Center = b.Center, GradientOrigin = b.GradientOrigin, RadiusX = b.RadiusX, RadiusY = b.RadiusY, Opacity = b.Opacity * opacity },
        _ => brush,
    };

    public static Transform Matrix(double a, double b, double c, double d, double x, double y) => new MatrixTransform(new Avalonia.Matrix(a, b, c, d, x, y));
    public static RelativeScalar Share(double value) => new(value, RelativeUnit.Relative);
    public static DrawingContext On(DrawingGroup group) => new(group.Open());
    public static RelativePoint Origin(double x, double y) => new(x, y, RelativeUnit.Relative);
    public static void Swing(RotateTransform turn, double angle, double seconds) => Anim.Swing(turn, angle, seconds);

    /// <summary>Weiches Bühnenlicht aus einem Cover. Einmal klein gerechnet, statt bei jedem Bild einen Weichzeichner laufen zu lassen.</summary>
    public static Control Backlight(ImageSource image) =>
        new Image { Source = image is BitmapSource b ? b.Soften(48, 5) : image, Stretch = Stretch.UniformToFill, Margin = new Thickness(-60) };
}
