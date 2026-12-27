using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace VortexUI.App;

/// <summary>Formänderung einer Leiste in einem Augenblick. Längen in DIP, <see cref="Tile"/> gemessen in der Leiste.</summary>
public readonly record struct BarShape(BarPose Pose, Rect Tile, double Radius, double Glass, double Ring, double Glow, Color Neon);

/// <summary>
/// Fläche der Liquid-Glass-Engine. Volle Darstellung: Der Hintergrundausschnitt läuft durch <see cref="GlassEffect"/>,
/// das Ergebnis liegt in einer Textur und wird nur bei Änderungen neu berechnet. Reduzierte Darstellung: weichgezeichneter
/// Ausschnitt, Tönung und Verlaufsrahmen ohne Shader. Beide benutzen dieselben Materialwerte.
/// </summary>
public sealed class GlassPanel : Decorator
{
    private readonly Layer _surface, _neon;
    private readonly Decorator _cached;
    private GlassEffect? _effect;
    private WallpaperFrame? _frame;
    private Brush? _live;
    private Rect _monitor;
    private Point _origin;
    private long _lastMove;

    public double Radius { get; set; } = double.NaN;
    /// <summary>Deckkraft der Tönung. NaN = Wert aus Material und Design.</summary>
    public double Tint { get; set; } = double.NaN;
    public bool ShowBorder { get; set; } = true;
    public bool ShowGlow { get; set; } = true;
    public bool ShowShadow { get; set; }
    /// <summary>Kräftiger Akzentrahmen (Taskleisten-Design "Neon").</summary>
    public bool Neon { get; set; }
    public bool Backdrop { get; set; } = true;
    /// <summary>Abweichendes Material. Null = Material aus dem Design.</summary>
    public GlassSettings? Material { get; set; }
    /// <summary>Anpassung an den Hintergrund. Null = keine.</summary>
    public AdaptiveLook? Look { get; set; }
    /// <summary>Licht folgt der Maus, beim Betreten läuft ein Glanz über die Fläche.</summary>
    public bool Interactive { get; set; }
    /// <summary>Unsichtbarer Platz um die eigentliche Fläche, in den hinein sich eine Leiste wölben darf.</summary>
    public Thickness Room { get; set; }
    /// <summary>Richtung der Wölbung.</summary>
    public Vector Inward { get; set; } = new(0, -1);
    /// <summary>Die Fläche ist eine Leiste mit eigener Bewegung.</summary>
    public bool IsBar { get; init; }
    private BarShape _shape = new(BarPose.Rest, default, 0, 0, 0, 1, Colors.White);
    private Rect Body => new(Room.Left, Room.Top, Math.Max(0, ActualWidth - Room.Left - Room.Right), Math.Max(0, ActualHeight - Room.Top - Room.Bottom));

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

    private static ThemeSettings Theme => VortexHost.Current.Settings.Current.Theme;
    private GlassSettings Glass => Look?.Material is { } m ? GlassMaterials.Create(m) : Material ?? Theme.Glass;
    private double CornerRadius => Math.Min(double.IsNaN(Radius) ? Theme.CornerRadius : Radius, Math.Min(Body.Width, Body.Height) / 2);
    private bool HasPicture => Backdrop && Theme.Blur && (_live ?? (object?)_frame) is not null;

    private double Alpha => !double.IsNaN(Tint) ? Tint : Look?.Alpha ?? Material?.Tint ?? Theme.GlassOpacity;

    private Color TintColor
    {
        get
        {
            var panel = VortexHost.Current.Theme.Panel;
            if (Look is { } look) return look.Tint.ToColor();
            // Große Flächen mit eigener Deckkraft (Menüs, Einstellungen) bleiben beim Grundton, sonst wären helle Materialien dort unlesbar.
            var color = Glass.Color.Length > 0 ? ThemeService.Parse(Glass.Color, panel) : panel;
            return double.IsNaN(Tint) ? color : ThemeService.Mix(panel, color, 0.22);
        }
    }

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

    /// <summary>Weicher Schatten aus gestapelten, fast durchsichtigen Flächen. Kommt ohne Effekt aus und wird nur einmal gezeichnet.</summary>
    private void DrawShadow(DrawingContext dc, Rect rect, double radius)
    {
        const int steps = 16;
        double spread = 10 + 26 * Glass.Depth, drop = 3 + 9 * Glass.Depth;
        var brush = ThemeService.Solid(ThemeService.WithAlpha(ThemeService.Mix(VortexHost.Current.Theme.Panel, Colors.Black, 0.6), (byte)(Glass.Shadow * 190 / steps)));
        for (var i = 1; i <= steps; i++)
        {
            var grow = spread * Math.Pow((double)i / steps, 1.7);
            var r = Rect.Inflate(rect, grow, grow);
            r.Offset(0, drop);
            dc.DrawRoundedRectangle(brush, null, r, radius + grow, radius + grow);
        }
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

    /// <summary>Umriss der Leiste samt Wölbung für die Darstellung ohne Shader.</summary>
    private Geometry Outline(Rect rect, double radius)
    {
        var pose = _shape.Pose;
        if (!IsBar || pose.Bulge < 0.05) return new RectangleGeometry(rect, radius, radius);
        var body = Body;
        var path = new StreamGeometry();
        var horizontal = Inward.Y != 0;
        double length = horizontal ? body.Width : body.Height, centre = length / 2 + pose.Center;
        double from = Math.Max(radius, centre - pose.BulgeWidth), to = Math.Min(length - radius, centre + pose.BulgeWidth);
        // In eigenen Richtungen gezeichnet: a läuft an der Leiste entlang, b zeigt zur Bildschirmmitte.
        double inset = rect.X - body.X, thick = horizontal ? rect.Height : rect.Width;
        Point At(double a, double b)
        {
            var x = Inward.Y < 0 || Inward.X < 0 ? thick - b : b;
            return horizontal ? new Point(body.X + a, rect.Y + x) : new Point(rect.X + x, body.Y + a);
        }
        var sweep = Inward.Y < 0 || Inward.X > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
        var corner = new Size(radius, radius);
        using (var g = path.Open())
        {
            g.BeginFigure(At(inset, 0 + radius), true, true);
            g.LineTo(At(inset, thick - radius), true, true);
            g.ArcTo(At(inset + radius, thick), corner, 0, false, sweep, true, true);
            const int steps = 28;
            for (var i = 0; i <= steps && to > from; i++)
            {
                var a = from + (to - from) * i / steps;
                var u = (a - centre) / pose.BulgeWidth;
                var hill = Math.Max(0, 1 - u * u);
                g.LineTo(At(a, thick + pose.Bulge * hill * hill), true, true);
            }
            g.LineTo(At(length - inset - radius, thick), true, true);
            g.ArcTo(At(length - inset, thick - radius), corner, 0, false, sweep, true, true);
            g.LineTo(At(length - inset, radius), true, true);
            g.ArcTo(At(length - inset - radius, 0), corner, 0, false, sweep, true, true);
            g.LineTo(At(inset + radius, 0), true, true);
            g.ArcTo(At(inset, radius), corner, 0, false, sweep, true, true);
        }
        path.Freeze();
        return path;
    }

    /// <summary>Glasfläche und Leuchtkante hinter dem Symbol, ohne Shader.</summary>
    private void DrawTile(DrawingContext dc)
    {
        var (pose, tile, radius, glass, ring, glow, neon) = _shape;
        if (!IsBar || pose.Presence <= 0.01 || tile.Width < 2) return;
        tile.Offset(Room.Left, Room.Top);
        radius = Math.Min(radius, Math.Min(tile.Width, tile.Height) / 2);
        var fill = new LinearGradientBrush(ThemeService.WithAlpha(ThemeService.Mix(neon, Colors.White, 0.75), (byte)(Math.Min(1, glass) * 52)), ThemeService.WithAlpha(ThemeService.Mix(neon, Colors.White, 0.5), (byte)(Math.Min(1, glass) * 20)), 90);
        fill.Freeze();
        dc.DrawRoundedRectangle(fill, null, tile, radius, radius);
        if (ring <= 0.01) return;
        for (var i = 3; i >= 0; i--)
        {
            var alpha = i == 0 ? Math.Min(1, ring * 0.8) * 235 : Math.Min(1, ring) * 30 * glow / 5;
            var pen = new Pen(ThemeService.Solid(ThemeService.WithAlpha(i == 0 ? ThemeService.Mix(neon, Colors.White, 0.2) : neon, (byte)Math.Clamp(alpha, 0, 255))), i == 0 ? 1.3 : 1 + i * 2.6);
            pen.Freeze();
            dc.DrawRoundedRectangle(null, pen, tile, radius, radius);
        }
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

    private void DrawReduced(DrawingContext dc)
    {
        var colors = VortexHost.Current.Theme;
        var radius = CornerRadius;
        var rect = Rect.Inflate(Body, -0.5, -0.5);
        var g = Glass;
        var outline = Outline(rect, radius);
        if (HasPicture) dc.DrawGeometry(Picture(), null, outline);
        dc.DrawGeometry(ThemeService.Solid(ThemeService.WithAlpha(TintColor, (byte)(Math.Clamp(Alpha, 0, 1) * 255))), null, outline);

        if (ShowGlow && Theme.Glow > 0)
        {
            var glow = new RadialGradientBrush(ThemeService.WithAlpha(colors.Accent, (byte)(Theme.Glow * 58)), ThemeService.WithAlpha(colors.Accent, 0))
            { Center = new Point(0.5, 1.05), GradientOrigin = new Point(0.5, 1.05), RadiusX = 0.75, RadiusY = 0.6 };
            glow.Freeze();
            dc.DrawGeometry(glow, null, outline);
        }
        if (ShowBorder && HasPicture && g.Gloss > 0)
        {
            var gloss = new LinearGradientBrush(ThemeService.WithAlpha(Colors.White, (byte)(g.Gloss * 40)), ThemeService.WithAlpha(Colors.White, 0), new Point(0.2, 0), new Point(0.32, 0.6));
            gloss.Freeze();
            dc.DrawGeometry(gloss, null, outline);
        }
        DrawTile(dc);
        if (!ShowBorder || Neon) return;
        var edge = ThemeService.Mix(colors.Accent, Colors.White, 0.35);
        var strength = 0.35 + g.Edge * 0.65;
        var stroke = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0.35, 1),
            GradientStops = { new(ThemeService.WithAlpha(edge, (byte)(205 * strength)), 0), new(ThemeService.WithAlpha(edge, (byte)(70 * strength)), 0.5), new(ThemeService.WithAlpha(edge, (byte)(150 * strength)), 1) },
        };
        stroke.Freeze();
        var pen = new Pen(stroke, 1);
        pen.Freeze();
        dc.DrawGeometry(null, pen, outline);
    }

    private void DrawNeon(DrawingContext dc)
    {
        if (!Neon || !ShowBorder || Body.Width < 2 || Body.Height < 2) return;
        var colors = VortexHost.Current.Theme;
        var rect = Rect.Inflate(Body, -0.8, -0.8);
        var outline = Outline(rect, CornerRadius);
        for (var i = 3; i >= 0; i--) // Weicher Schein durch mehrere breite, fast durchsichtige Linien.
        {
            var color = i == 0 ? ThemeService.WithAlpha(ThemeService.Mix(colors.Accent, Colors.White, 0.15), 235) : ThemeService.WithAlpha(colors.Accent, (byte)(26 * Theme.Glow));
            var pen = new Pen(ThemeService.Solid(color), i == 0 ? 1.6 : 1 + i * 3);
            pen.Freeze();
            dc.DrawGeometry(null, pen, outline);
        }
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
