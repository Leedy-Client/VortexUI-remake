namespace VortexUI.App;

/// <summary>
/// Glasfläche auf dem Mac: weichgezeichneter Hintergrundausschnitt, Tönung und Verlaufsrahmen. Die Zeichnung steht in Controls/GlassShape.cs,
/// der Shader für die Lichtbrechung gehört zu WPF und fehlt hier.
/// </summary>
public sealed partial class GlassPanel : Decorator
{
    private readonly Layer _neon;
    private WallpaperFrame? _frame;
    private Brush? _live;
    private Rect _monitor;
    private Point _origin;
    private bool _lit;

    private double ActualWidth => Bounds.Width;
    private double ActualHeight => Bounds.Height;
    public static bool FullQuality => false;

    public GlassPanel()
    {
        _neon = new Layer(this) { IsHitTestVisible = false, ZIndex = 1 };
        VisualChildren.Add(_neon);
    }

    protected override Size ArrangeOverride(Size size)
    {
        _neon.Arrange(new Rect(size));
        return base.ArrangeOverride(size);
    }

    /// <param name="monitor">Monitorfläche in Punkten, relativ zum selben Ursprung wie <paramref name="origin"/>.</param>
    public void SetBackdrop(WallpaperFrame? frame, Rect monitor, Point origin, Brush? live = null)
    {
        (_frame, _monitor, _origin, _live) = (frame, monitor, origin, live);
        InvalidateVisual();
    }

    public void MoveTo(Point origin)
    {
        if (_origin == origin) return;
        _origin = origin;
        InvalidateVisual();
    }

    public void Morph(BarShape shape)
    {
        if (_shape == shape) return;
        _shape = shape;
        InvalidateVisual();
    }

    public override void Render(Avalonia.Media.DrawingContext context)
    {
        var rect = Body;
        if (rect.Width < 2 || rect.Height < 2) return;
        var dc = new DrawingContext(context);
        var radius = CornerRadius;
        if (ShowShadow && (Backdrop || ShowBorder) && Glass.Shadow > 0.01) DrawShadow(dc, rect, radius);
        dc.DrawRoundedRectangle(Brushes.Transparent, null, rect, radius, radius); // Trefferfläche für die Maus
        DrawReduced(dc);
        if (!Neon && !_lit) return;
        _lit = Neon; // Beim Abschalten muss der Rahmen noch einmal gezeichnet werden, sonst bleibt der alte stehen.
        Dispatcher.UIThread.Post(_neon.InvalidateVisual); // Während des Zeichnens verbietet Avalonia, etwas als veraltet zu melden.
    }

    /// <summary>Hintergrund in Monitorgröße, so verschoben, dass genau der Teil hinter dieser Fläche sichtbar wird.</summary>
    private Brush Picture() => _live ?? Paint.Picture(_frame!.Blur(Glass.Blur, InvalidateVisual), Stretch.Fill, new Rect(_monitor.X - _origin.X, _monitor.Y - _origin.Y, _monitor.Width, _monitor.Height));

    private sealed class Layer(GlassPanel owner) : Drawn { protected override void OnRender(DrawingContext dc) => owner.DrawNeon(dc); }
}

/// <summary>Der Shader der Windows-Version. Die Einstellungen fragen danach.</summary>
public static class GlassEffect { public static bool Supported => false; }
