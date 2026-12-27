using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>
/// Fallende Kirschblütenblätter. Jedes Blatt ist ein einmal gezeichnetes Visual, pro Schritt ändern sich nur
/// Verschiebung, Drehung und Stauchung. Läuft mit 30 Bildern pro Sekunde und pausiert, wenn der Desktop verdeckt ist.
/// </summary>
public sealed class PetalLayer : FrameworkElement
{
    private sealed class Petal
    {
        public required DrawingVisual Visual;
        public readonly TranslateTransform Move = new();
        public readonly RotateTransform Rotate = new();
        public readonly ScaleTransform Flip = new();
        public double X, Y, Speed, Drift, Phase, Spin, Size;
    }

    private readonly VisualCollection _visuals;
    private readonly List<Petal> _petals = [];
    private readonly DispatcherTimer _timer;
    private long _last;
    private Color _color;

    public PetalLayer()
    {
        _visuals = new VisualCollection(this);
        IsHitTestVisible = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Step();
    }

    protected override int VisualChildrenCount => _visuals?.Count ?? 0; // WPF fragt schon im Basiskonstruktor danach.
    protected override Visual GetVisualChild(int index) => _visuals[index];

    public void Configure(int count, Color color)
    {
        if (_petals.Count == count && _color == color) return;
        _color = color;
        _visuals.Clear();
        _petals.Clear();
        for (var i = 0; i < count; i++) Add();
    }

    private void Add()
    {
        var r = Random.Shared;
        var depth = r.NextDouble();
        var petal = new Petal
        {
            Visual = new DrawingVisual(), X = r.NextDouble(), Y = r.NextDouble() * 1.1 - 0.1, Speed = 22 + depth * 38, Drift = 10 + depth * 22,
            Phase = r.NextDouble() * Math.Tau, Spin = (r.NextDouble() - 0.5) * 90, Size = 0.45 + depth * 0.65,
        };
        petal.Rotate.Angle = r.NextDouble() * 360;
        using (var dc = petal.Visual.RenderOpen())
        {
            var shape = Geometry.Parse("M0,-9 C5,-7 7,-1 4,5 C3,8 1,9 0,7 C-1,9 -3,8 -4,5 C-7,-1 -5,-7 0,-9 Z");
            var fill = new LinearGradientBrush(ThemeService.Mix(_color, Colors.White, 0.45), ThemeService.Mix(_color, Colors.Black, 0.12), 70);
            fill.Freeze();
            dc.DrawGeometry(fill, null, shape);
        }
        petal.Visual.Opacity = 0.35 + depth * 0.5;
        petal.Visual.Transform = new TransformGroup { Children = { petal.Flip, petal.Rotate, petal.Move } };
        petal.Move.X = petal.Move.Y = -100;
        _petals.Add(petal);
        _visuals.Add(petal.Visual);
    }

    public void SetRunning(bool running)
    {
        Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (_timer.IsEnabled == running) return;
        _last = Environment.TickCount64;
        _timer.IsEnabled = running;
    }

    private void Step()
    {
        if (ActualWidth < 1) return;
        var now = Environment.TickCount64;
        var dt = Math.Min(0.1, (now - _last) / 1000.0);
        _last = now;
        var time = now / 1000.0;
        foreach (var p in _petals)
        {
            p.Y += p.Speed * dt / ActualHeight;
            p.X += (p.Drift + Math.Sin(time * 0.6 + p.Phase) * 24) * dt / ActualWidth;
            if (p.Y > 1.03 || p.X > 1.05) { p.Y = -0.05; p.X = Random.Shared.NextDouble() * 1.1 - 0.1; }
            p.Move.X = p.X * ActualWidth;
            p.Move.Y = p.Y * ActualHeight;
            p.Rotate.Angle += p.Spin * dt;
            p.Flip.ScaleX = p.Size * (0.35 + 0.65 * Math.Abs(Math.Cos(time * 0.9 + p.Phase)));
            p.Flip.ScaleY = p.Size;
        }
    }
}
