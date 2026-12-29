namespace VortexUI.Core;

public enum BarKind { Taskbar, Dock }

/// <summary>Was nur das Dock kennt. Lage, Höhe, Randabstand, Deckkraft, Design und Ausblenden teilt es sich mit der Taskleiste.</summary>
public sealed class DockSettings
{
    /// <summary>Größe eines Symbols unter dem Zeiger. 1 schaltet die Welle ab.</summary>
    public double Magnify { get; set; } = 1.7;
    /// <summary>Eigener Schalter: Das Dock bewegt sich auch, wenn die übrigen Animationen aus sind.</summary>
    public bool Animate { get; set; } = true;
    public bool Bounce { get; set; } = true;
    public bool ShowNames { get; set; } = true;
    /// <summary>Laufende Programme zeigen, die nicht angeheftet sind.</summary>
    public bool ShowRunning { get; set; } = true;
    /// <summary>Downloads und Papierkorb am Ende.</summary>
    public bool ShowPlaces { get; set; } = true;
}

/// <summary>
/// Welle eines Docks entlang der Leiste. Ausgangspunkt ist die ruhende Leiste: Jede ihrer Stellen rückt vom Zeiger weg, und zwar so, dass Symbole
/// direkt darunter um <paramref name="Magnify"/> wachsen und der Effekt nach <see cref="Reach"/> Symbolbreiten weich ausläuft.
/// </summary>
/// <param name="Pointer">Stelle des Zeigers.</param>
/// <param name="Icon">Breite eines Symbols in Ruhe.</param>
/// <param name="Presence">0 = Ruhe, 1 = volle Welle.</param>
public readonly record struct DockWave(double Pointer, double Icon, double Magnify, double Presence)
{
    public const double Reach = 2.7;
    /// <summary>Dauer eines Hüpfers in Sekunden.</summary>
    public const double HopTime = 0.36;

    /// <summary>Wohin eine Stelle der ruhenden Leiste rückt. Unter dem Zeiger bleibt alles stehen, deshalb rutscht nie ein Symbol unter der Maus weg.</summary>
    public double At(double rest)
    {
        var reach = Reach * Icon;
        var z = Math.Clamp(rest - Pointer, -reach, reach);
        return rest + (Magnify - 1) * Presence * (z / 2 + reach / Math.Tau * Math.Sin(Math.PI * z / reach));
    }

    /// <summary>Höhe eines hüpfenden Symbols, 0 am Boden und 1 ganz oben.</summary>
    public static double Hop(double seconds) => Math.Abs(Math.Sin(Math.PI * seconds / HopTime));
}
