using System.Runtime.CompilerServices;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

namespace System.Windows
{
    public static class FontWeights
    {
        public static FontWeight Thin => FontWeight.Thin;
        public static FontWeight Light => FontWeight.Light;
        public static FontWeight SemiLight => FontWeight.SemiLight;
        public static FontWeight Normal => FontWeight.Normal;
        public static FontWeight Medium => FontWeight.Medium;
        public static FontWeight SemiBold => FontWeight.SemiBold;
        public static FontWeight Bold => FontWeight.Bold;
        public static FontWeight Black => FontWeight.Black;
    }

    public static class FontStyles
    {
        public static FontStyle Normal => FontStyle.Normal;
        public static FontStyle Italic => FontStyle.Italic;
    }
}

namespace System.Windows.Media
{
    public enum BitmapScalingMode { Unspecified, LowQuality, HighQuality, NearestNeighbor }

    public static class RenderOptions
    {
        public static void SetBitmapScalingMode(object target, BitmapScalingMode mode)
        {
            if (target is Visual v) Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(v, mode == BitmapScalingMode.HighQuality ? Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality : Avalonia.Media.Imaging.BitmapInterpolationMode.LowQuality);
        }
    }

    /// <summary>Zeichenbefehle unter den WPF-Namen.</summary>
    public sealed class DrawingContext(Avalonia.Media.DrawingContext inner) : IDisposable
    {
        private readonly Stack<IDisposable> _states = new();
        public Avalonia.Media.DrawingContext Inner => inner;

        public void DrawRectangle(IBrush? brush, IPen? pen, Rect rect) => inner.DrawRectangle(brush, pen, rect);
        public void DrawRoundedRectangle(IBrush? brush, IPen? pen, Rect rect, double rx, double ry) => inner.DrawRectangle(brush, pen, rect, rx, ry);
        public void DrawEllipse(IBrush? brush, IPen? pen, Point center, double rx, double ry) => inner.DrawEllipse(brush, pen, center, rx, ry);
        public void DrawLine(IPen pen, Point a, Point b) => inner.DrawLine(pen, a, b);
        public void DrawGeometry(IBrush? brush, IPen? pen, Geometry geometry) => inner.DrawGeometry(brush, pen, geometry);
        public void DrawImage(IImage image, Rect rect) => inner.DrawImage(image, rect);
        public void DrawText(FormattedText text, Point origin) => inner.DrawText(text, origin);

        public void PushOpacity(double opacity) => _states.Push(inner.PushOpacity(opacity));
        /// <summary>Avalonia will die Fläche der Maske wissen, ein übergroßes Rechteck deckt jede Zeichnung ab.</summary>
        public void PushOpacityMask(IBrush mask, Rect? bounds = null) => _states.Push(inner.PushOpacityMask(mask, bounds ?? new Rect(-4000, -4000, 8000, 8000)));
        public void PushClip(Geometry clip) => _states.Push(inner.PushGeometryClip(clip));
        public void PushTransform(Transform transform) => _states.Push(inner.PushTransform(transform.Value));
        public void Pop() => _states.Pop().Dispose();
        public void Dispose() => inner.Dispose();
    }

    /// <summary>In WPF steht beim Anfang einer Figur, ob sie geschlossen ist, in Avalonia am Ende.</summary>
    public sealed class StreamGeometry : Avalonia.Media.StreamGeometry { public new FigureWriter Open() => new(base.Open()); }

    public sealed class FigureWriter(StreamGeometryContext inner) : IDisposable
    {
        private bool _open, _closed;

        public void BeginFigure(Point start, bool isFilled, bool isClosed)
        {
            End();
            inner.BeginFigure(start, isFilled);
            (_open, _closed) = (true, isClosed);
        }

        public void LineTo(Point p, bool isStroked = true, bool isSmoothJoin = false) => inner.LineTo(p);
        public void PolyLineTo(IEnumerable<Point> points, bool isStroked, bool isSmoothJoin) { foreach (var p in points) inner.LineTo(p); }
        public void BezierTo(Point a, Point b, Point end, bool isStroked = true, bool isSmoothJoin = false) => inner.CubicBezierTo(a, b, end);
        public void QuadraticBezierTo(Point a, Point end, bool isStroked = true, bool isSmoothJoin = false) => inner.QuadraticBezierTo(a, end);
        public void ArcTo(Point end, Size size, double angle, bool large, SweepDirection sweep, bool isStroked = true, bool isSmoothJoin = false) => inner.ArcTo(end, size, angle, large, sweep);

        private void End() { if (_open) inner.EndFigure(_closed); _open = false; }
        public void Dispose() { End(); inner.Dispose(); }
    }

    public static class DrawingExtensions
    {
        /// <summary>Einfrieren gibt es in Avalonia nicht. Die Aufrufe bleiben im gemeinsamen Quelltext stehen.</summary>
        public static void Freeze(this IBrush brush) { }
        public static void Freeze(this Pen pen) { }
        public static void Freeze(this Geometry geometry) { }
        public static void Freeze(this Transform transform) { }
        public static void Freeze(this Avalonia.Media.Drawing drawing) { }
        public static void Freeze(this IImage image) { }

        extension(SweepDirection) { public static SweepDirection Counterclockwise => SweepDirection.CounterClockwise; }
        extension(FillRule) { public static FillRule Nonzero => FillRule.NonZero; }
        extension(IImage image) { public double Width => image.Size.Width; public double Height => image.Size.Height; }
        extension(Dispatcher) { public static Dispatcher CurrentDispatcher => Dispatcher.UIThread; }

        extension(Rect r)
        {
            public static Rect Empty => default;
            public bool IsEmpty => r.Width <= 0 && r.Height <= 0;
            public bool IntersectsWith(Rect other) => r.Intersects(other);
            public static Rect Inflate(Rect rect, double x, double y) => rect.Inflate(new Thickness(x, y));
        }

        /// <summary>Der Abstand zweier Punkte ist in Avalonia wieder ein Punkt.</summary>
        extension(Point p) { public double Length => Math.Sqrt(p.X * p.X + p.Y * p.Y); }
        extension(Transform) { public static Transform Identity => new MatrixTransform(Matrix.Identity); }

        extension(Pen pen)
        {
            public PenLineCap StartLineCap { get => pen.LineCap; set => pen.LineCap = value; }
            public PenLineCap EndLineCap { get => pen.LineCap; set => pen.LineCap = value; }
            public PenLineCap DashCap { get => pen.LineCap; set => pen.LineCap = value; }
        }

        extension(Avalonia.Controls.Shapes.Shape shape)
        {
            public PenLineCap StrokeStartLineCap { get => shape.StrokeLineCap; set => shape.StrokeLineCap = value; }
            public PenLineCap StrokeEndLineCap { get => shape.StrokeLineCap; set => shape.StrokeLineCap = value; }
            public PenLineJoin StrokeLineJoin { get => shape.StrokeJoin; set => shape.StrokeJoin = value; }
        }
    }

    public readonly record struct DpiScale(double DpiScaleX, double DpiScaleY);

    public static class VisualTreeHelper
    {
        public static DpiScale GetDpi(Visual visual) { var s = TopLevel.GetTopLevel(visual)?.RenderScaling ?? 1; return new(s, s); }
        public static Visual? GetParent(Visual visual) => visual.GetVisualParent();
        public static int GetChildrenCount(Visual visual) => visual.GetVisualChildren().Count();
        public static Vector GetOffset(Visual visual) => visual.Bounds.Position;
        public static Visual GetChild(Visual visual, int index) => visual.GetVisualChildren().ElementAt(index);
    }

    public static class Fonts { public static IEnumerable<FontFamily> SystemFontFamilies => FontManager.Current.SystemFonts; }

    public static class FontExtensions
    {
        extension(FontFamily family) { public string Source => family.Name; }
        /// <summary>Der Zeilenabstand gilt in Avalonia immer genau.</summary>
        extension(TextBlock text)
        {
            /// <summary>WPF verteilt eine knappe Zeilenhöhe nach oben und unten. Avalonia zieht alles unten ab und schneidet die Buchstaben dort durch.</summary>
            public LineStackingStrategy LineStackingStrategy
            {
                get => LineStackingStrategy.BlockLineHeight;
                set
                {
                    text.ClipToBounds = false;
                    void Centre()
                    {
                        var m = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight).GlyphTypeface.Metrics;
                        double up = -m.Ascent, all = up + m.Descent, natural = all / m.DesignEmHeight * text.FontSize;
                        text.RenderTransform = new TranslateTransform(0, Math.Min(0, (text.LineHeight - natural) * up / all));
                    }
                    text.PropertyChanged += (_, e) => { if (e.Property == TextBlock.FontFamilyProperty || e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.LineHeightProperty) Centre(); };
                    Centre();
                }
            }
        }
    }

    public static class ColorConverter { public static object ConvertFromString(string text) => Color.Parse(text); }
}

namespace System.Windows.Media
{
    public sealed class RenderingEventArgs(TimeSpan time) : EventArgs { public TimeSpan RenderingTime => time; }

    /// <summary>Meldet jedes gezeichnete Bild, solange jemand zuhört.</summary>
    public static class CompositionTarget
    {
        private static readonly Diagnostics.Stopwatch Clock = Diagnostics.Stopwatch.StartNew();
        private static EventHandler? _handlers;
        private static bool _waiting;

        public static event EventHandler? Rendering { add { _handlers += value; Wait(); } remove => _handlers -= value; }

        private static void Wait()
        {
            if (_waiting || _handlers is null) return;
            _waiting = true;
            if (Window.All.Find(w => w.IsVisible) is { } window) window.RequestAnimationFrame(_ => Frame());
            else Avalonia.Threading.DispatcherTimer.RunOnce(Frame, TimeSpan.FromMilliseconds(16));
        }

        private static void Frame()
        {
            _waiting = false;
            try { _handlers?.Invoke(null, new RenderingEventArgs(Clock.Elapsed)); }
            finally { Wait(); }
        }
    }
}

namespace System.Windows.Media.Effects
{
    public enum RenderingBias { Performance, Quality }
    public static class EffectExtensions { extension(DropShadowDirectionEffect effect) { public RenderingBias RenderingBias { get => RenderingBias.Quality; set { } } } }
}
namespace System.Windows.Media.Imaging { internal static class Leer; }
namespace System.Windows.Media.Animation { internal static class Leer; }
