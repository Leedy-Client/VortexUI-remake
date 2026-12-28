namespace VortexUI.Core;

public enum HoverStyle { Smooth, Liquid, Neon, Minimal, Elastic, PremiumGlass }

/// <summary>Einstellungen der Seite „Hover-Animationen“.</summary>
public sealed class TaskbarMotionSettings
{
    public bool Enabled { get; set; } = true;
    public HoverStyle Style { get; set; } = HoverStyle.PremiumGlass;
    public double Speed { get; set; } = 1;
    /// <summary>Größe des Symbols unter der Maus. 1 = unverändert.</summary>
    public double Scale { get; set; } = 1.16;
    public double Neon { get; set; } = 0.6;
    /// <summary>Leer = Akzentfarbe des Designs.</summary>
    public string NeonColor { get; set; } = "";
    /// <summary>Deckkraft der Glasfläche hinter dem Symbol.</summary>
    public double Opacity { get; set; } = 0.55;
    public double Radius { get; set; } = 13;
    /// <summary>Wie stark sich die Leiste verformt und das Symbol anhebt.</summary>
    public double Strength { get; set; } = 0.6;

    public void Normalize()
    {
        static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        Speed = C(Speed, 0.4, 2.5, 1);
        Scale = C(Scale, 1, 1.4, 1.16);
        Neon = C(Neon, 0, 1, 0.6);
        Opacity = C(Opacity, 0, 1, 0.55);
        Radius = C(Radius, 0, 28, 13);
        Strength = C(Strength, 0, 1, 0.6);
        NeonColor ??= "";
        if (!Enum.IsDefined(Style)) Style = HoverStyle.PremiumGlass;
    }
}

/// <summary>
/// Gedämpfte Feder, exakt gelöst statt schrittweise genähert. Dadurch ist sie bei jeder Bildrate gleich schnell
/// und kann auch nach einer langen Pause nicht aufschaukeln.
/// </summary>
public struct Spring(double value)
{
    public double Value { get; private set; } = value;
    public double Velocity { get; private set; }

    public void Snap(double value) => (Value, Velocity) = (value, 0);
    public readonly bool IsAtRest(double target, double tolerance) => Math.Abs(Value - target) < tolerance && Math.Abs(Velocity) < tolerance * 12;

    /// <param name="frequency">Schwingungen je Sekunde ohne Dämpfung. Höher ist schneller.</param>
    /// <param name="damping">1 = kein Überschwingen, darunter federt es leicht nach.</param>
    public void Step(double target, double seconds, double frequency, double damping)
    {
        if (seconds <= 0) return;
        seconds = Math.Min(seconds, 1);
        double w = 2 * Math.PI * frequency, x = Value - target, v = Velocity;
        if (damping >= 0.999)
        {
            double b = v + w * x, e = Math.Exp(-w * seconds);
            Value = target + (x + b * seconds) * e;
            Velocity = (b - w * (x + b * seconds)) * e;
            return;
        }
        double d = w * Math.Sqrt(1 - damping * damping), k = damping * w, decay = Math.Exp(-k * seconds);
        double c = Math.Cos(d * seconds), s = Math.Sin(d * seconds), a = (v + k * x) / d;
        Value = target + decay * (x * c + a * s);
        Velocity = decay * (v * c - (k * a + d * x) * s);
    }
}

/// <summary>Charakter eines Hover-Stils. Die Regler der Einstellungen wirken als Faktor darauf.</summary>
/// <param name="Frequency">Tempo der Federn.</param>
/// <param name="Damping">Unter 1 schwingt die Bewegung leicht nach.</param>
/// <param name="Reach">Wie weit Nachbarsymbole mitgehen, in Symbolbreiten.</param>
/// <param name="Bulge">Höhe der Wölbung in der Leiste.</param>
/// <param name="Width">Breite der Wölbung.</param>
/// <param name="Stretch">Wie sehr sich die Fläche beim Gleiten in die Länge zieht.</param>
public sealed record HoverCharacter(double Frequency, double Damping, double Reach, double Bulge, double Width, double Lift, double Tile, double Ring, double Glow, double Light, double Stretch)
{
    public static HoverCharacter Of(HoverStyle style) => style switch
    {
        HoverStyle.Smooth => new(3.0, 1, 0.75, 0.75, 1.05, 0.8, 0.75, 0.65, 0.6, 0.6, 0),
        HoverStyle.Liquid => new(2.5, 0.86, 1.05, 1.3, 1.35, 1, 1, 0.55, 0.7, 0.5, 1),
        HoverStyle.Neon => new(3.6, 1, 0.6, 0.5, 0.95, 0.6, 0.45, 1.25, 1.5, 1, 0.2),
        HoverStyle.Minimal => new(4.6, 1, 0.4, 0.15, 0.9, 0.25, 0.55, 0.3, 0.2, 0, 0),
        HoverStyle.Elastic => new(2.9, 0.66, 0.85, 1.05, 1.1, 1.15, 0.8, 0.65, 0.65, 0.5, 0.5),
        _ => new(2.7, 0.95, 0.85, 1, 1.15, 1, 1.25, 0.8, 0.85, 0.8, 0.3),
    };

    public static string NameOf(HoverStyle style) => style switch
    {
        HoverStyle.Smooth => "Sanft", HoverStyle.Liquid => "Flüssig", HoverStyle.Elastic => "Federnd", HoverStyle.PremiumGlass => "Glaslinse", _ => style.ToString(),
    };
    public static string Describe(HoverStyle style) => style switch
    {
        HoverStyle.Smooth => "Ruhig und gleichmäßig",
        HoverStyle.Liquid => "Die Leiste fließt dem Zeiger nach",
        HoverStyle.Neon => "Kräftige Leuchtkante, wenig Form",
        HoverStyle.Minimal => "Nur das Nötigste, sehr schnell",
        HoverStyle.Elastic => "Federt einmal sanft nach",
        _ => "Glaslinse mit wanderndem Licht",
    };
}

/// <summary>Was die Leiste in einem Augenblick zeigt. Längen in DIP, <see cref="Center"/> entlang der Leiste.</summary>
public readonly record struct BarPose(double Center, double Presence, double Bulge, double BulgeWidth, double TileLength, double TileThickness, double Lift, double Light, double LightAngle)
{
    public static readonly BarPose Rest = new(0, 0, 0, 1, 0, 0, 0, 0, 0);
}

/// <summary>
/// Bewegt Wölbung, Glasfläche und Symbole einer Leiste. Alle Symbole leiten ihre Größe vom Abstand zur einen gleitenden
/// Mitte ab, deshalb bewegt sich die Leiste wie ein Stück und nicht wie viele einzelne Schaltflächen.
/// </summary>
public sealed class BarMotion
{
    private const double LightSeconds = 1.15;
    /// <summary>Platz, den die Wölbung höchstens braucht.</summary>
    public const double MaxBulge = 16;

    private Spring _center, _presence, _length, _thickness;
    private double _target, _targetLength, _targetThickness, _light = 1, _angle;
    private bool _over;

    public BarPose Pose { get; private set; } = BarPose.Rest;
    public bool IsMoving { get; private set; }

    /// <param name="center">Mitte des Symbols entlang der Leiste.</param>
    /// <param name="pull">Abweichung der Maus von der Mitte. Die Wölbung lehnt sich leicht dorthin.</param>
    public void Enter(double center, double length, double thickness, double pull = 0)
    {
        var fresh = !_over || Math.Abs(center + pull * 0.16 - _target) > length * 0.5;
        (_target, _targetLength, _targetThickness) = (center + pull * 0.16, length, thickness);
        if (!_over && _presence.Value < 0.02)
        {
            // Aus der Ruhe entsteht alles direkt am Symbol, statt von der letzten Stelle herüberzugleiten.
            _center.Snap(_target);
            _length.Snap(length * 0.8);
            _thickness.Snap(thickness * 0.8);
        }
        if (fresh && _light > 0.45) _light = 0;
        (_over, IsMoving) = (true, true);
    }

    public void Leave()
    {
        if (!_over) return;
        (_over, IsMoving) = (false, true);
    }

    /// <summary>Endzustand ohne Bewegung, für abgeschaltete Animationen.</summary>
    public void Settle(TaskbarMotionSettings settings)
    {
        _center.Snap(_target); _presence.Snap(_over ? 1 : 0); _length.Snap(_targetLength); _thickness.Snap(_targetThickness);
        _light = 1;
        IsMoving = false;
        Compose(settings, HoverCharacter.Of(settings.Style));
    }

    public void Step(double seconds, TaskbarMotionSettings settings, double speed = 1)
    {
        if (!IsMoving) return;
        var c = HoverCharacter.Of(settings.Style);
        var f = c.Frequency * settings.Speed * speed;
        _center.Step(_target, seconds, f * 1.15, c.Damping);
        // Zurückbilden ohne Nachschwingen, sonst wirkte die leere Leiste unruhig.
        _presence.Step(_over ? 1 : 0, seconds, _over ? f : f * 0.8, _over ? c.Damping : 1);
        _length.Step(_targetLength, seconds, f, c.Damping);
        _thickness.Step(_targetThickness, seconds, f, c.Damping);
        if (_light < 1)
        {
            _light = Math.Min(1, _light + seconds / LightSeconds * settings.Speed * speed);
            _angle = -Math.PI * 0.75 + 2 * Math.PI * Ease(_light);
        }
        var goal = _over ? 1 : 0;
        if (_presence.IsAtRest(goal, 0.002) && (!_over || _light >= 1 && _center.IsAtRest(_target, 0.05) && _length.IsAtRest(_targetLength, 0.05) && _thickness.IsAtRest(_targetThickness, 0.05)))
        {
            _presence.Snap(goal);
            if (_over) { _center.Snap(_target); _length.Snap(_targetLength); _thickness.Snap(_targetThickness); }
            IsMoving = false;
        }
        Compose(settings, c);
    }

    private static double Ease(double t) => t * t * (3 - 2 * t);

    private void Compose(TaskbarMotionSettings s, HoverCharacter c)
    {
        var presence = Math.Max(0, _presence.Value);
        if (presence <= 0) { Pose = BarPose.Rest with { Center = _center.Value }; return; }
        // Beim Gleiten wird die Fläche länger und flacher, das Volumen bleibt gleich.
        var stretch = 1 + Math.Min(0.35, Math.Abs(_center.Velocity) / 2600) * c.Stretch;
        var bulge = Math.Min(MaxBulge, 9.5 * c.Bulge * s.Strength * presence);
        var grow = 0.86 + 0.14 * presence;
        Pose = new BarPose(_center.Value, Math.Min(1, presence), bulge / stretch, (_length.Value * 1.05 + 26) * c.Width * stretch,
            _length.Value * grow * stretch, _thickness.Value * grow / Math.Sqrt(stretch), 4.2 * c.Lift * s.Strength * presence,
            _light >= 1 ? 0 : Math.Sin(Math.PI * _light) * c.Light, _angle);
    }

    /// <summary>Größe und Anhebung eines Symbols, 0 bis 1, abhängig vom Abstand zur gleitenden Mitte.</summary>
    /// <param name="spacing">Abstand zweier Symbole.</param>
    public double Influence(double center, double spacing, TaskbarMotionSettings settings)
    {
        if (Pose.Presence <= 0 || spacing <= 0) return 0;
        var reach = spacing * HoverCharacter.Of(settings.Style).Reach;
        var x = (center - Pose.Center) / reach;
        return Math.Max(0, _presence.Value) * Math.Exp(-x * x * 1.6);
    }
}
