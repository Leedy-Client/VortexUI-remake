namespace VortexUI.App;

/// <summary>Formänderung einer Leiste in einem Augenblick. Längen in DIP, <see cref="Tile"/> gemessen in der Leiste.</summary>
public readonly record struct BarShape(BarPose Pose, Rect Tile, double Radius, double Glass, double Ring, double Glow, Color Neon);

/// <summary>Werte und Zeichnung einer Glasfläche ohne Shader. Aufbau und volle Darstellung stehen in Glass.cs, für den Mac in VortexUI.Mac/App/GlassPanel.cs.</summary>
public sealed partial class GlassPanel
{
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

    /// <summary>Weicher Schatten aus gestapelten, fast durchsichtigen Flächen. Kommt ohne Effekt aus und wird nur einmal gezeichnet.</summary>
    private void DrawShadow(DrawingContext dc, Rect rect, double radius)
    {
        const int steps = 16;
        double spread = 10 + 26 * Glass.Depth, drop = 3 + 9 * Glass.Depth;
        var brush = ThemeService.Solid(ThemeService.WithAlpha(ThemeService.Mix(VortexHost.Current.Theme.Panel, Colors.Black, 0.6), (byte)(Glass.Shadow * 190 / steps)));
        for (var i = 1; i <= steps; i++)
        {
            var grow = spread * Math.Pow((double)i / steps, 1.7);
            dc.DrawRoundedRectangle(brush, null, new Rect(rect.X - grow, rect.Y - grow + drop, rect.Width + 2 * grow, rect.Height + 2 * grow), radius + grow, radius + grow);
        }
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
        tile = new Rect(tile.X + Room.Left, tile.Y + Room.Top, tile.Width, tile.Height);
        radius = Math.Min(radius, Math.Min(tile.Width, tile.Height) / 2);
        var fill = Paint.Linear(ThemeService.WithAlpha(ThemeService.Mix(neon, Colors.White, 0.75), (byte)(Math.Min(1, glass) * 52)), ThemeService.WithAlpha(ThemeService.Mix(neon, Colors.White, 0.5), (byte)(Math.Min(1, glass) * 20)), 90);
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
            var glow = Paint.Radial([new(ThemeService.WithAlpha(colors.Accent, (byte)(Theme.Glow * 58)), 0), new(ThemeService.WithAlpha(colors.Accent, 0), 1)], radius: 0.75, center: new Point(0.5, 1.05));
            glow.RadiusY = Paint.Share(0.6);
            glow.Freeze();
            dc.DrawGeometry(glow, null, outline);
        }
        if (ShowBorder && HasPicture && g.Gloss > 0)
        {
            var gloss = Paint.Linear(ThemeService.WithAlpha(Colors.White, (byte)(g.Gloss * 40)), ThemeService.WithAlpha(Colors.White, 0), new Point(0.2, 0), new Point(0.32, 0.6));
            gloss.Freeze();
            dc.DrawGeometry(gloss, null, outline);
        }
        DrawTile(dc);
        if (!ShowBorder || Neon) return;
        var edge = ThemeService.Mix(colors.Accent, Colors.White, 0.35);
        var strength = 0.35 + g.Edge * 0.65;
        var stroke = Paint.Linear([new(ThemeService.WithAlpha(edge, (byte)(205 * strength)), 0), new(ThemeService.WithAlpha(edge, (byte)(70 * strength)), 0.5), new(ThemeService.WithAlpha(edge, (byte)(150 * strength)), 1)], new Point(0, 0), new Point(0.35, 1));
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
}
