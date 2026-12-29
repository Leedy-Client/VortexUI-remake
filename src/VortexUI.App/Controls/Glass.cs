using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace VortexUI.App;

/// <summary>
/// Fläche der Liquid-Glass-Engine. Volle Darstellung: Der Hintergrundausschnitt läuft durch <see cref="GlassEffect"/>,
/// das Ergebnis liegt in einer Textur und wird nur bei Änderungen neu berechnet. Reduzierte Darstellung: weichgezeichneter
/// Ausschnitt, Tönung und Verlaufsrahmen ohne Shader (GlassShape.cs). Beide benutzen dieselben Materialwerte.
/// </summary>
public sealed partial class GlassPanel : Decorator
{
    private readonly Layer _surface, _neon;
    private readonly Decorator _cached;
    private GlassEffect? _effect;
    private WallpaperFrame? _frame;
    private Brush? _live;
    private Rect _monitor;
    private Point _origin;
    private long _lastMove;

    public GlassPanel()
    {
        _surface = new Layer(DrawSurface);
        _neon = new Layer(DrawNeon);
        _cached = new Decorator { Child = _surface, IsHitTestVisible = false };
        AddVisualChild(_cached);
        AddVisualChild(_neon);
    }

    /// <summary>Ob das Design den Shader verlangt und die Grafikkarte ihn beherrscht.</summary>
    public static bool FullQuality
    {
        get
        {
            var quality = VortexHost.Current.Settings.Current.Theme.Glass.Quality;
            return quality != GlassQuality.Reduced && GlassEffect.Supported && !VortexHost.Current.ReduceEffects;
        }
    }

    // ---------------------------------------------------------------- Aufbau als Element

    protected override int VisualChildrenCount => base.VisualChildrenCount + 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _cached : index == VisualChildrenCount - 1 ? _neon : base.GetVisualChild(index - 1);

    protected override Size MeasureOverride(Size constraint)
    {
        _cached.Measure(new Size());
        _neon.Measure(new Size());
        return base.MeasureOverride(constraint);
    }

    protected override Size ArrangeOverride(Size size)
    {
        _cached.Arrange(new Rect(size));
        _neon.Arrange(new Rect(size));
        return base.ArrangeOverride(size);
    }

    /// <param name="monitor">Monitorfläche in DIP, relativ zum selben Ursprung wie <paramref name="origin"/>.</param>
    /// <param name="live">Laufendes Bild (Video) in Monitorgröße, das statt des Standbilds benutzt wird.</param>
    public void SetBackdrop(WallpaperFrame? frame, Rect monitor, Point origin, Brush? live = null)
    {
        (_frame, _monitor, _origin, _live) = (frame, monitor, origin, live);
        InvalidateVisual();
    }

    public void MoveTo(Point origin)
    {
        if (_origin == origin) return;
        _origin = origin;
        _surface.InvalidateVisual();
    }

    // ---------------------------------------------------------------- Zeichnen

    protected override void OnRender(DrawingContext dc)
    {
        var rect = Body;
        if (rect.Width < 2 || rect.Height < 2) return;
        var radius = CornerRadius;
        if (ShowShadow && (Backdrop || ShowBorder) && Glass.Shadow > 0.01) DrawShadow(dc, rect, radius);
        dc.DrawRoundedRectangle(Brushes.Transparent, null, rect, radius, radius); // Trefferfläche für die Maus
        _surface.InvalidateVisual();
        _neon.InvalidateVisual();
    }

    private void DrawSurface(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var body = Body;
        if (body.Width < 2 || body.Height < 2) return;
        if (!HasPicture || !FullQuality) { SetEffect(false); DrawReduced(dc); return; }

        dc.DrawRectangle(Picture(), null, new Rect(0, 0, w, h));
        SetEffect(true);
        var g = Glass;
        var theme = VortexHost.Current.Theme;
        var lens = ShowBorder ? Math.Max(1, Math.Min(6 + 30 * g.Depth, Math.Min(body.Width, body.Height) * 0.42)) : 0.01;
        var tint = TintColor;
        var accent = Look is null ? theme.Accent : ThemeService.Mix(theme.Accent, tint, 0.3);
        // Die Lichtkante nimmt etwas Farbe des Glases an, klares Glas bleibt weiß.
        var rim = ThemeService.Mix(ThemeService.Mix(accent, Colors.White, 0.55), Colors.White, g.Material is GlassMaterial.Clear or GlassMaterial.Crystal or GlassMaterial.Frosted ? 0.85 : 0.25);
        var e = _effect!;
        e.SetValue(GlassEffect.SizeProperty, new Size(w, h));
        e.SetValue(GlassEffect.ShapeProperty, new Point(CornerRadius, lens));
        e.SetValue(GlassEffect.OpticsProperty, new Point4D(ShowBorder ? g.Refraction * (8 + lens * 1.5) : 0, g.Dispersion, g.Frost, (g.Saturation - 0.35) * 1.3));
        e.SetValue(GlassEffect.TintProperty, GlassEffect.Vector(tint, Math.Clamp(Alpha, 0, 1)));
        e.SetValue(GlassEffect.AccentProperty, GlassEffect.Vector(accent, ShowGlow ? Theme.Glow * 0.20 : 0));
        e.SetValue(GlassEffect.RimProperty, GlassEffect.Vector(rim, ShowBorder ? g.Edge : 0));
        e.SetValue(GlassEffect.SurfaceProperty, new Point4D(ShowBorder ? g.Reflection : g.Reflection * 0.4, ShowBorder ? g.Gloss : g.Gloss * 0.4, 0.75 * g.Depth, VisualTreeHelper.GetDpi(this).DpiScaleX));
        if (e is not BarGlassEffect bar) return;
        bar.SetValue(BarGlassEffect.AreaProperty, new Point4D(body.X + body.Width / 2 - w / 2, body.Y + body.Height / 2 - h / 2, body.Width / 2, body.Height / 2));
        bar.SetValue(BarGlassEffect.InwardProperty, new Point(Inward.X, Inward.Y));
        ApplyShape(bar);
    }

    /// <summary>Neue Form der Leiste. In voller Darstellung ändern sich nur Shaderwerte, gezeichnet wird nichts neu.</summary>
    public void Morph(BarShape shape)
    {
        if (_shape == shape) return;
        _shape = shape;
        if (_effect is BarGlassEffect bar) ApplyShape(bar); else _surface.InvalidateVisual();
        if (Neon) _neon.InvalidateVisual();
    }

    private void ApplyShape(BarGlassEffect bar)
    {
        var (pose, tile, radius, glass, ring, glow, neon) = _shape;
        bar.SetValue(BarGlassEffect.BulgeProperty, new Point4D(pose.Center, ShowBorder || HasPicture ? pose.Bulge : 0, Math.Max(1, pose.BulgeWidth), 0));
        bar.SetValue(BarGlassEffect.TileProperty, new Point4D(tile.X + tile.Width / 2 + Room.Left - ActualWidth / 2, tile.Y + tile.Height / 2 + Room.Top - ActualHeight / 2, Math.Max(1, tile.Width / 2), Math.Max(1, tile.Height / 2)));
        bar.SetValue(BarGlassEffect.LookProperty, new Point4D(Math.Min(radius, Math.Min(tile.Width, tile.Height) / 2), glass, ring, Math.Max(1, glow)));
        bar.SetValue(BarGlassEffect.NeonProperty, GlassEffect.Vector(neon, pose.Light));
        bar.SetValue(BarGlassEffect.BeamProperty, new Point(Math.Cos(pose.LightAngle), Math.Sin(pose.LightAngle)));
    }

    /// <summary>Hintergrund in Monitorgröße, so verschoben, dass genau der Teil hinter dieser Fläche sichtbar wird.</summary>
    private Brush Picture()
    {
        var viewport = new Rect(_monitor.X - _origin.X, _monitor.Y - _origin.Y, _monitor.Width, _monitor.Height);
        if (_live is VisualBrush live)
        {
            var copy = live.Clone();
            copy.ViewportUnits = BrushMappingMode.Absolute;
            copy.Viewport = viewport;
            copy.Stretch = Stretch.Fill;
            return copy;
        }
        var image = _frame!.Blur(Glass.Blur, () => _surface.InvalidateVisual());
        var brush = new ImageBrush(image) { ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, Viewport = viewport };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    private void SetEffect(bool on)
    {
        if (on)
        {
            _effect ??= IsBar ? new BarGlassEffect() : new GlassEffect();
            if (_surface.Effect is null) _surface.Effect = _effect;
            // Hinter einem Video ändert sich jedes Bild, dort würde der Zwischenspeicher nur zusätzlich kosten.
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (_live is not null) _cached.CacheMode = null;
            else if (_cached.CacheMode is not BitmapCache cache || cache.RenderAtScale != scale) _cached.CacheMode = new BitmapCache(scale) { SnapsToDevicePixels = true };
        }
        else if (_surface.Effect is not null || _cached.CacheMode is not null) { _surface.Effect = null; _cached.CacheMode = null; _effect = null; }
    }

    // ---------------------------------------------------------------- Bewegung

    private bool Moves => Interactive && _effect is not null && Anim.Enabled && Glass.Animated;

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (!Moves) return;
        _effect!.BeginAnimation(GlassEffect.SweepProperty, new DoubleAnimation(-0.35, 1.45, Anim.Time(1100)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop });
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Moves || Environment.TickCount64 - _lastMove < 45) return;
        _lastMove = Environment.TickCount64;
        var p = e.GetPosition(this);
        LightTo(new Point(p.X / Math.Max(1, ActualWidth), p.Y / Math.Max(1, ActualHeight)), 260);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_effect is not null && Interactive) LightTo(GlassEffect.RestingLight, 700);
    }

    private void LightTo(Point target, double ms)
    {
        if (Anim.Enabled) _effect!.BeginAnimation(GlassEffect.LightProperty, new PointAnimation(target, Anim.Time(ms)) { EasingFunction = Anim.Out });
        else { _effect!.BeginAnimation(GlassEffect.LightProperty, null); _effect.SetValue(GlassEffect.LightProperty, target); }
    }

    private sealed class Layer(Action<DrawingContext> draw) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => draw(dc);
        protected override HitTestResult? HitTestCore(PointHitTestParameters p) => null;
    }
}
public static class Anim
{
    private static AnimationSettings Config => VortexHost.Current.Settings.Current.Animations;
    public static bool Enabled => Config.Enabled && SystemParameters.ClientAreaAnimation;
    public static readonly IEasingFunction Out = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    public static readonly IEasingFunction Spring = Freeze(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 });

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static Duration Time(double ms) => TimeSpan.FromMilliseconds(ms / Config.Speed);

    /// <summary>Animiert zum Zielwert. Sind Animationen aus, wird der Wert sofort gesetzt.</summary>
    public static void To(DependencyObject target, DependencyProperty property, double value, double ms, IEasingFunction? ease = null, Action? done = null, double? from = null)
    {
        var animatable = (IAnimatable)target;
        if (!Enabled)
        {
            animatable.BeginAnimation(property, null);
            target.SetValue(property, value);
            done?.Invoke();
            return;
        }
        var animation = new DoubleAnimation(value, Time(ms)) { EasingFunction = ease ?? Out, From = from };
        if (done is not null) animation.Completed += (_, _) => done();
        animatable.BeginAnimation(property, animation);
    }

    public static void FadeIn(UIElement element, double ms = 180, double slideY = 10)
    {
        if (!Enabled) { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1; return; }
        To(element, UIElement.OpacityProperty, 1, ms, from: 0);
        if (slideY == 0) return;
        var move = new TranslateTransform();
        element.RenderTransform = move;
        To(move, TranslateTransform.YProperty, 0, ms * 1.4, from: slideY);
    }
}
