using System.Windows.Media.Effects;

namespace VortexUI.App;

/// <summary>
/// Zeichnet ein Hintergrundvideo auf einen Monitor und stellt dem Glas eine kleine, weichgezeichnete Live-Fassung bereit.
/// Beide greifen auf denselben Decoder zu.
/// </summary>
public sealed class VideoLayer : Grid
{
    private readonly VortexHost _host;
    private readonly MonitorDevice _monitor;
    private readonly Picture _large, _small;
    private readonly Decorator _smallHost;
    private readonly VisualBrush _live;

    public VideoPlayback Video { get; }
    public string Path => Video.Path;
    /// <summary>Weichgezeichnetes Livebild oder null, wenn das Glas ein Standbild benutzen soll.</summary>
    public Brush? Live { get; private set; }
    public event Action? LiveChanged;

    public VideoLayer(VortexHost host, MonitorDevice monitor, string path)
    {
        (_host, _monitor) = (host, monitor);
        IsHitTestVisible = false;
        Video = host.Video.Acquire(path, this);
        _large = new Picture(this, 1);
        _small = new Picture(this, 480 / monitor.WidthDip);
        _smallHost = new Decorator { Child = new Decorator { Child = _small } };
        _live = new VisualBrush(_smallHost) { AutoLayoutContent = false };
        Children.Add(_large);
        Opacity = 0;
        Video.Changed += OnChanged;
        Apply();
        OnChanged();
    }

    private void OnChanged()
    {
        _large.InvalidateVisual();
        ArrangeSmall();
        if (Video.IsOpen && Opacity == 0) Anim.To(this, OpacityProperty, 1, 700);
        if (Video.Error is not null) Anim.To(this, OpacityProperty, 0, 200); // Dahinter liegt das Standbild oder das Theme.
        UpdateLive();
    }

    public void Apply()
    {
        var desktop = _host.Settings.Current.Desktop;
        var adjust = desktop.Adjust;
        _large.Effect = adjust.ChangesColor ? new AdjustEffect(adjust) : null;
        _small.Effect = adjust.ChangesColor ? new AdjustEffect(adjust) : null;
        // Weichzeichnen auf kleiner Fläche sieht gleich aus und kostet nur einen Bruchteil.
        var blur = adjust.Blur > 0.01;
        var scale = blur ? 0.25 : 1;
        var dpi = _monitor.Scale;
        Effect = blur ? new BlurEffect { Radius = 2.2 * Pixels.Sigma(adjust.Blur * 0.8) * _monitor.WidthDip / 2560, RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian } : null;
        CacheMode = scale < 1 ? new BitmapCache(scale * dpi) : null;

        var level = _host.Settings.Current.Theme.Glass.Blur;
        ((Decorator)_smallHost.Child).Effect = new BlurEffect { Radius = Math.Max(1, 2.2 * Pixels.Sigma(level) * 480 / 2560), RenderingBias = RenderingBias.Performance };
        _smallHost.CacheMode = new BitmapCache(1);
        _large.InvalidateVisual();
        ArrangeSmall();
        UpdateLive();
    }

    private void ArrangeSmall()
    {
        var size = new Size(480, 480 * _monitor.HeightDip / _monitor.WidthDip);
        (_small.Width, _small.Height) = (size.Width, size.Height);
        _smallHost.Measure(size);
        _smallHost.Arrange(new Rect(size));
        _small.InvalidateVisual();
        _smallHost.UpdateLayout();
        _live.ViewboxUnits = BrushMappingMode.Absolute;
        _live.Viewbox = new Rect(size);
    }

    private void UpdateLive()
    {
        var v = _host.Settings.Current.Desktop.Video;
        var next = v.LiveGlass && v.Quality != VideoQuality.Saver && Video is { IsOpen: true, Error: null } && GlassPanel.FullQuality ? _live : null;
        if (ReferenceEquals(next, Live)) return;
        Live = next;
        LiveChanged?.Invoke();
    }

    public void Close()
    {
        Video.Changed -= OnChanged;
        _host.Video.Release(Video, this);
    }

    private sealed class Picture : FrameworkElement
    {
        private readonly VideoLayer _owner;
        private readonly double _scale;

        public Picture(VideoLayer owner, double scale) { (_owner, _scale) = (owner, scale); ClipToBounds = true; }

        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(0, 0, ActualWidth, ActualHeight);
            dc.DrawRectangle(ThemeService.Solid(_owner._host.Theme.Panel), null, area);
            if (!_owner.Video.IsOpen) return;
            var desktop = _owner._host.Settings.Current.Desktop;
            var monitor = _owner._monitor;
            var natural = _owner.Video.NaturalSize;
            // Originalgröße heißt: ein Videopixel je Bildschirmpixel.
            var place = WallpaperMath.Place(natural.Width / monitor.Scale, natural.Height / monitor.Scale, monitor.WidthDip, monitor.HeightDip, desktop.Fit, desktop.Adjust.Zoom, desktop.Adjust.FocusX, desktop.Adjust.FocusY);
            dc.PushClip(new RectangleGeometry(area));
            dc.DrawVideo(_owner.Video.Player, new Rect(place.X * _scale, place.Y * _scale, place.Width * _scale, place.Height * _scale));
            dc.Pop();
        }
    }
}