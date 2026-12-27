using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Ein Symbol der Leiste, das der gemeinsamen Bewegung folgt.</summary>
public interface IMotionTile
{
    FrameworkElement Element { get; }
    /// <param name="scale">1 = unverändert.</param>
    /// <param name="offset">Anhebung zur Bildschirmmitte.</param>
    void Follow(double scale, Vector offset);
}

/// <summary>
/// Verbindet <see cref="BarMotion"/> mit einer Leiste. Gerechnet wird nur, solange sich etwas bewegt:
/// Steht alles still, ist der Bildtakt abgemeldet und die Leiste kostet nichts.
/// </summary>
public sealed class BarMotionDriver(VortexHost host, TaskbarWindow bar, GlassPanel glass)
{
    /// <summary>Platz zur Bildschirmmitte hin für die Wölbung und den Schein.</summary>
    public const double Headroom = 22;

    private readonly BarMotion _motion = new();
    private readonly DispatcherTimer _demo = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private IMotionTile? _current;
    private List<IMotionTile> _tiles = [];
    private TimeSpan _last;
    private bool _running, _posed;

    private static AnimationSettings General => VortexHost.Current.Settings.Current.Animations;

    /// <summary>Ob die Hover-Bewegung läuft. Sonst gibt es nur eine ruhige Hervorhebung.</summary>
    public static bool Active => Anim.Enabled && VortexHost.Current.Settings.Current.Taskbar.Motion.Enabled;

    /// <summary>Einstellungen nach Abzug dessen, was der Performance-Modus weglässt.</summary>
    private static TaskbarMotionSettings Effective
    {
        get
        {
            var s = VortexHost.Current.Settings.Current.Taskbar.Motion;
            return General.Performance ? new TaskbarMotionSettings { Style = HoverStyle.Minimal, Speed = s.Speed, Scale = s.Scale, Neon = s.Neon, NeonColor = s.NeonColor, Opacity = s.Opacity, Radius = s.Radius, Strength = 0 } : s;
        }
    }

    public Color Neon => Effective.NeonColor is { Length: > 0 } own ? ThemeService.Parse(own, host.Theme.Accent) : ThemeService.Mix(host.Theme.Accent, Colors.White, 0.12);

    public void Attach(IEnumerable<IMotionTile> tiles) => _tiles = tiles.ToList();

    /// <summary>Nach einem Neuaufbau der Leiste gibt es die alten Symbole nicht mehr.</summary>
    public void Reset()
    {
        _demo.Stop();
        (_current, _posed) = (null, false);
        _motion.Leave();
        _motion.Settle(Effective);
        Stop();
        glass.Morph(Shape());
    }

    public void Enter(IMotionTile tile, Point? mouse = null)
    {
        if (!Active) return;
        _demo.Stop();
        Aim(tile, mouse);
    }

    public void Move(IMotionTile tile, Point mouse)
    {
        if (Active && _current == tile) Aim(tile, mouse);
    }

    public void Leave(IMotionTile tile)
    {
        if (_current != tile) return;
        _current = null;
        _motion.Leave();
        Run();
    }

    private void Aim(IMotionTile tile, Point? mouse)
    {
        var element = tile.Element;
        if (!element.IsVisible || element.ActualWidth < 1) return;
        _current = tile;
        var size = Along(element);
        var pull = mouse is { } m ? (bar.IsVertical ? m.Y - element.ActualHeight / 2 : m.X - element.ActualWidth / 2) : 0;
        _motion.Enter(CenterOf(element), size, bar.IsVertical ? element.ActualWidth : element.ActualHeight, Math.Clamp(pull, -size / 2, size / 2));
        Run();
    }

    private double Along(FrameworkElement e) => bar.IsVertical ? e.ActualHeight : e.ActualWidth;

    /// <summary>Mitte eines Symbols entlang der Leiste, gemessen ab der Mitte der Leiste.</summary>
    private double CenterOf(FrameworkElement element)
    {
        var p = element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), glass);
        var body = bar.Body;
        return bar.IsVertical ? p.Y - body.Y - body.Height / 2 : p.X - body.X - body.Width / 2;
    }

    /// <summary>Zeigt die Bewegung kurz an einem Symbol, damit Änderungen in den Einstellungen sofort zu sehen sind.</summary>
    public void Demo()
    {
        if (_current is not null && !_demo.IsEnabled) { Run(); return; } // Die Maus steht gerade auf einem Symbol, dort sieht man es ohnehin.
        var visible = _tiles.Where(t => t is AppButton && t.Element.IsVisible && Math.Abs(CenterOf(t.Element)) < (bar.IsVertical ? bar.Body.Height : bar.Body.Width) * 0.4).ToList();
        if (!Active || visible.Count == 0) return;
        var tile = _current ?? visible[visible.Count / 2];
        Aim(tile, null);
        _demo.Stop();
        _demo.Tick -= EndDemo;
        _demo.Tick += EndDemo;
        _demo.Start();
    }

    private void EndDemo(object? sender, EventArgs e)
    {
        _demo.Stop();
        if (_current is { } tile) Leave(tile);
    }

    // ---------------------------------------------------------------- Takt

    private void Run()
    {
        if (_running) return;
        _running = true;
        _last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        var seconds = _last == TimeSpan.Zero ? 1.0 / 90 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        if (_current is { Element.IsVisible: false } gone) { _current = null; _motion.Leave(); gone.Follow(1, default); }
        _motion.Step(seconds, Effective, General.Speed);
        Apply();
        if (!_motion.IsMoving) Stop();
    }

    private void Apply()
    {
        var pose = _motion.Pose;
        var settings = Effective;
        if (pose.Presence > 0 || _posed)
        {
            _posed = pose.Presence > 0;
            var spacing = bar.TileSize;
            foreach (var tile in _tiles)
            {
                if (!tile.Element.IsVisible) continue;
                var influence = _posed ? _motion.Influence(CenterOf(tile.Element), spacing, settings) : 0;
                tile.Follow(influence < 0.002 ? 1 : 1 + (settings.Scale - 1) * influence, influence < 0.002 ? default : glass.Inward * (pose.Lift * influence));
            }
        }
        glass.Morph(Shape());
    }

    private BarShape Shape()
    {
        var pose = _motion.Pose;
        var s = Effective;
        var c = HoverCharacter.Of(s.Style);
        var body = bar.Body;
        double across = bar.IsVertical ? body.Width : body.Height, along = (bar.IsVertical ? body.Height : body.Width) / 2 + pose.Center;
        var shift = pose.Lift * 0.35 + pose.Bulge * 0.35;
        // Die Fläche wächst mit der Wölbung mit, damit rundum der gleiche Abstand zum Rand bleibt.
        double thick = pose.TileThickness + pose.Bulge * 0.45;
        var centre = across / 2;
        Rect tile = bar.IsVertical
            ? new(centre + shift * glass.Inward.X - thick / 2, along - pose.TileLength / 2, thick, pose.TileLength)
            : new(along - pose.TileLength / 2, centre + shift * glass.Inward.Y - thick / 2, pose.TileLength, thick);
        return new BarShape(pose, tile, s.Radius, Math.Min(1, s.Opacity * c.Tile) * pose.Presence, s.Neon * c.Ring * pose.Presence, 4 + 5 * c.Glow * s.Neon, Neon);
    }
}