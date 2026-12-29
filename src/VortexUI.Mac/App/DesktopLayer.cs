using System.Windows.Threading;

namespace VortexUI.App;

public static class WindowPlacer
{
    /// <summary>Setzt ein eigenes Fenster. macOS rechnet überall in Punkten, eine Umrechnung wie unter Windows entfällt.</summary>
    public static void Place(IntPtr handle, RECT r, IntPtr? after = null)
    {
        if (Window.All.Find(w => new System.Windows.Interop.WindowInteropHelper(w).Handle == handle) is not { } window) return;
        window.Position = new PixelPoint(r.Left, r.Top);
        (window.Width, window.Height) = (r.Width, r.Height);
    }

    public static RECT ToPixels(MonitorDevice m, Box area) => new(
        m.Origin.X + (int)Math.Round(area.X), m.Origin.Y + (int)Math.Round(area.Y), m.Origin.X + (int)Math.Round(area.Right), m.Origin.Y + (int)Math.Round(area.Bottom));
}

/// <summary>Einordnung über den Symbolen des Schreibtischs und unter allen Fenstern.</summary>
public sealed partial class DesktopWindow
{
    private void Attach() => WindowLayer.Desktop(Handle);

    private void Settle()
    {
        Position = Monitor.Origin;
        (Width, Height) = (Monitor.WidthDip, Monitor.HeightDip);
        WindowLayer.Desktop(Handle);
    }

    private void Lift(bool on) { if (on) WindowLayer.Editing(Handle); else WindowLayer.Desktop(Handle); }
    private void Detach() { }

    /// <summary>Der Schreibtisch von macOS drängt sich nie vor, die Ebenen sind fest.</summary>
    public static bool IsShell(IntPtr app) => false;
    public void RaiseAboveShell() { }

    public static bool CoveredBy(IReadOnlyList<AppWindow> windows, MonitorDevice monitor) => VortexHost.Current.Windows.Covers(monitor);

    /// <summary>Füllt das vordere Programm einen ganzen Bildschirm samt Menüleiste?</summary>
    public static bool FullscreenInFront()
    {
        var tracker = VortexHost.Current.Windows;
        return Monitors.GetAll().Any(m => tracker.Surfaces.Any(s => s.ProcessId == (int)tracker.Foreground && s.Bounds.X <= m.Origin.X && s.Bounds.Y <= m.Origin.Y
            && s.Bounds.Right >= m.Origin.X + m.WidthDip && s.Bounds.Bottom >= m.Origin.Y + m.HeightDip));
    }
}

/// <summary>Fallende Kirschblütenblätter, 30 Bilder je Sekunde. Ruht, wenn der Desktop verdeckt ist.</summary>
public sealed class PetalLayer : Drawn
{
    private sealed class Petal { public double X, Y, Speed, Drift, Phase, Spin, Size, Angle, Opacity; }

    private static readonly Geometry Shape = Geometry.Parse("M0,-9 C5,-7 7,-1 4,5 C3,8 1,9 0,7 C-1,9 -3,8 -4,5 C-7,-1 -5,-7 0,-9 Z");
    private readonly List<Petal> _petals = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private long _last;
    private Color _color;
    private Brush? _fill;

    public PetalLayer()
    {
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => Step();
    }

    public void Configure(int count, Color color)
    {
        if (_petals.Count == count && _color == color) return;
        _color = color;
        _fill = Paint.Linear(ThemeService.Mix(color, Colors.White, 0.45), ThemeService.Mix(color, Colors.Black, 0.12), 70);
        _petals.Clear();
        for (var i = 0; i < count; i++)
        {
            var r = Random.Shared;
            var depth = r.NextDouble();
            _petals.Add(new Petal
            {
                X = r.NextDouble(), Y = r.NextDouble() * 1.1 - 0.1, Speed = 22 + depth * 38, Drift = 10 + depth * 22, Phase = r.NextDouble() * Math.Tau,
                Spin = (r.NextDouble() - 0.5) * 90, Size = 0.45 + depth * 0.65, Angle = r.NextDouble() * 360, Opacity = 0.35 + depth * 0.5,
            });
        }
    }

    public void SetRunning(bool running)
    {
        IsVisible = running;
        if (_timer.IsEnabled == running) return;
        _last = Environment.TickCount64;
        _timer.IsEnabled = running;
    }

    private void Step()
    {
        if (Bounds.Width < 1) return;
        var now = Environment.TickCount64;
        var dt = Math.Min(0.1, (now - _last) / 1000.0);
        _last = now;
        foreach (var p in _petals)
        {
            p.Y += p.Speed * dt / Bounds.Height;
            p.X += (p.Drift + Math.Sin(now / 1000.0 * 0.6 + p.Phase) * 24) * dt / Bounds.Width;
            if (p.Y > 1.03 || p.X > 1.05) { p.Y = -0.05; p.X = Random.Shared.NextDouble() * 1.1 - 0.1; }
            p.Angle += p.Spin * dt;
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var time = Environment.TickCount64 / 1000.0;
        foreach (var p in _petals)
        {
            var flip = p.Size * (0.35 + 0.65 * Math.Abs(Math.Cos(time * 0.9 + p.Phase)));
            dc.PushOpacity(p.Opacity);
            dc.PushTransform(new MatrixTransform(Matrix.CreateScale(flip, p.Size) * Matrix.CreateRotation(p.Angle * Math.PI / 180) * Matrix.CreateTranslation(p.X * Bounds.Width, p.Y * Bounds.Height)));
            dc.DrawGeometry(_fill, null, Shape);
            dc.Pop();
            dc.Pop();
        }
    }
}
