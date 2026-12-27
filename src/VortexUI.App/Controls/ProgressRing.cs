namespace VortexUI.App;

/// <summary>Ring mit rundem Ende und Leuchtpunkt. Zeigt den Fortschritt eines Timers.</summary>
public sealed class ProgressRing : FrameworkElement
{
    private double _value;
    private Color _color = Colors.MediumPurple;
    public double Thickness { get; set; } = 7;

    public double Value
    {
        get => _value;
        set { value = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0; if (Math.Abs(value - _value) < 0.0008) return; _value = value; InvalidateVisual(); }
    }

    public Color Color { get => _color; set { if (_color == value) return; _color = value; InvalidateVisual(); } }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size < 20) return;
        var thick = Math.Min(Thickness, size * 0.09);
        var radius = size / 2 - thick / 2 - 3;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(this.Brush("TrackBrush"), thick), center, radius, radius);
        if (_value <= 0.0005) return;
        Point At(double share) => new(center.X + radius * Math.Sin(share * 2 * Math.PI), center.Y - radius * Math.Cos(share * 2 * Math.PI));
        var brush = new LinearGradientBrush(ThemeService.Mix(_color, Colors.White, 0.3), _color, 65);
        brush.Freeze();
        var glow = new Pen(ThemeService.Solid(ThemeService.WithAlpha(_color, 0x30)), thick + 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var pen = new Pen(brush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_value >= 0.9995) { dc.DrawEllipse(null, glow, center, radius, radius); dc.DrawEllipse(null, pen, center, radius, radius); return; }
        var arc = new StreamGeometry();
        using (var g = arc.Open()) { g.BeginFigure(At(0), false, false); g.ArcTo(At(_value), new Size(radius, radius), 0, _value > 0.5, SweepDirection.Clockwise, true, false); }
        arc.Freeze();
        dc.DrawGeometry(null, glow, arc);
        dc.DrawGeometry(null, pen, arc);
        dc.DrawEllipse(Brushes.White, null, At(_value), thick * 0.3, thick * 0.3);
    }
}
