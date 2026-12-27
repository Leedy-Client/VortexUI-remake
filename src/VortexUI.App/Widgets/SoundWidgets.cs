using System.Windows.Input;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Großes Albumcover. Bedienung und Titel erscheinen beim Überfahren.</summary>
public sealed class CoverWidget : Widget
{
    private readonly Border _cover = new() { ClipToBounds = true };
    private readonly TextBlock _placeholder = Ui.Glyph("\uE8D6", 54, "TextFaintBrush");
    private readonly TextBlock _title = Ui.Text("", 16, weight: FontWeights.SemiBold, display: true);
    private readonly TextBlock _artist = Ui.Text("", 12.5, "TextDimBrush");
    private readonly Border _panel = new() { VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(16, 26, 16, 12) };
    private Button _play = null!, _previous = null!, _next = null!;
    private byte[]? _shown;

    protected override void Build()
    {
        _play = Ui.Icon("\uE768", () => _ = App.Media.PlayPauseAsync(), "Wiedergabe/Pause", 18, 40);
        _previous = Ui.Icon("\uE892", () => _ = App.Media.PreviousAsync(), "Vorheriger Titel", 14, 34);
        _next = Ui.Icon("\uE893", () => _ = App.Media.NextAsync(), "Nächster Titel", 14, 34);
        var names = Ui.Column(0, _title, _artist);
        names.VerticalAlignment = VerticalAlignment.Center;
        _panel.Child = Ui.Columns((Ui.Star, names), (Ui.Auto, Ui.Row(2, _previous, _play, _next)));
        var shade = new LinearGradientBrush(Color.FromArgb(0, 6, 3, 14), Color.FromArgb(0xE0, 6, 3, 14), 90);
        shade.Freeze();
        _panel.Background = shade;
        // Auf dem Cover ist der Untergrund immer dunkel, egal wie hell das Widget sonst eingefärbt wäre.
        foreach (var key in new[] { "TextBrush", "TextDimBrush" }) _panel.Resources[key] = Brushes.White;
        _cover.Child = new Grid { Children = { _placeholder, _panel } };
        Margin = new Thickness(1.5);
        Children.Add(_cover);
        MouseEnter += (_, _) => ShowPanel(true);
        MouseLeave += (_, _) => ShowPanel(false);
        SizeChanged += (_, _) => Round();
    }

    private void Round()
    {
        var radius = Math.Max(0, App.Settings.Current.Theme.CornerRadius - 1.5);
        _cover.CornerRadius = new CornerRadius(radius);
        _cover.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)), radius, radius);
    }

    public override void Start() { App.Media.Changed += OnMedia; Update(); }
    public override void Stop() => App.Media.Changed -= OnMedia;
    public override void OnThemeChanged() { if (IsLoaded) Round(); }
    private void OnMedia() => App.Ui(Update);

    private void ShowPanel(bool hover) => Anim.To(_panel, OpacityProperty, App.Media.State is not null && (hover || Flag("title", false)) ? 1 : 0, 220);

    private void Update()
    {
        var state = App.Media.State;
        _title.Text = state?.Title ?? "";
        _artist.Text = state?.Artist ?? "";
        _play.Content = state?.IsPlaying == true ? "\uE769" : "\uE768";
        (_play.IsEnabled, _previous.IsEnabled, _next.IsEnabled) = (state?.CanPlayPause == true, state?.CanPrevious == true, state?.CanNext == true);
        ShowPanel(IsMouseOver);
        if (ReferenceEquals(state?.Cover, _shown) && _shown is not null) return;
        _shown = state?.Cover;
        if (IconService.FromBytes(_shown, 900) is { } image)
        {
            _cover.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            _placeholder.Visibility = Visibility.Collapsed;
            Anim.To(_cover, OpacityProperty, 1, 420, from: 0.2);
        }
        else { _cover.Background = null; _placeholder.Visibility = Visibility.Visible; }
    }

    public override void BuildConfig(Form form) => FlagRow(form.Group("Albumcover"), "Titel und Bedienung immer zeigen", "Aus: nur beim Überfahren mit der Maus", "title", false, Update);
}

/// <summary>Zeichnet ein Klangspektrum in drei Stilen.</summary>
public sealed class SpectrumView : FrameworkElement
{
    public float[] Values { get; private set; } = new float[48];
    public string Look { get; set; } = "bars";
    public Color From { get; set; }
    public Color To { get; set; }

    /// <summary>Übernimmt neue Werte: schneller Anstieg, weiches Abklingen. Gibt zurück, ob noch etwas in Bewegung ist.</summary>
    public bool Push(float[] next, double seconds)
    {
        if (Values.Length != next.Length) Values = new float[next.Length];
        var fall = (float)Math.Pow(0.0025, seconds);
        var moving = false;
        for (var i = 0; i < next.Length; i++)
        {
            var target = next[i];
            Values[i] = target > Values[i] ? Values[i] + (target - Values[i]) * 0.62f : Math.Max(target, Values[i] * fall);
            if (Values[i] > 0.004f) moving = true; else Values[i] = 0;
        }
        InvalidateVisual();
        return moving;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        var n = Values.Length;
        var brush = new LinearGradientBrush(ThemeService.Mix(To, Colors.White, 0.12), From, 90) { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, h) };
        brush.Freeze();
        switch (Look)
        {
            case "wave":
                var points = Enumerable.Range(0, n).Select(i => new Point(i * w / (n - 1), h - 3 - Values[i] * (h - 8))).ToArray();
                StreamGeometry line = new(), fill = new();
                using (var a = line.Open())
                using (var b = fill.Open())
                {
                    a.BeginFigure(points[0], false, false);
                    b.BeginFigure(new Point(0, h), true, true);
                    b.LineTo(points[0], false, false);
                    for (var i = 1; i < n; i++)
                    {
                        var mid = (points[i - 1].X + points[i].X) / 2;
                        a.BezierTo(new Point(mid, points[i - 1].Y), new Point(mid, points[i].Y), points[i], true, true);
                        b.BezierTo(new Point(mid, points[i - 1].Y), new Point(mid, points[i].Y), points[i], false, true);
                    }
                    b.LineTo(new Point(w, h), false, false);
                }
                line.Freeze(); fill.Freeze();
                var soft = new LinearGradientBrush(ThemeService.WithAlpha(To, 0x90), ThemeService.WithAlpha(From, 0x08), 90);
                soft.Freeze();
                dc.DrawGeometry(soft, null, fill);
                dc.DrawGeometry(null, new Pen(brush, 2.4) { LineJoin = PenLineJoin.Round }, line);
                break;
            case "circle":
                var center = new Point(w / 2, h / 2);
                var radius = Math.Min(w, h) * 0.26;
                var reach = Math.Min(w, h) / 2 - radius - 4;
                var stroke = Math.Max(2, 2 * Math.PI * radius / (2 * n) * 0.55);
                for (var i = 0; i < 2 * n; i++)
                {
                    // Gespiegelt, damit der Kreis ohne Bruch schließt.
                    var value = Values[i < n ? i : 2 * n - 1 - i];
                    var angle = Math.PI * i / n - Math.PI / 2;
                    var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
                    var pen = new Pen(ThemeService.Solid(ThemeService.Mix(From, To, (i < n ? i : 2 * n - 1 - i) / (double)n)), stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    dc.DrawLine(pen, center + direction * radius, center + direction * (radius + 1 + value * reach));
                }
                break;
            default:
                var gap = Math.Max(1.5, w / n * 0.28);
                var width = Math.Max(1, (w - gap * (n - 1)) / n);
                for (var i = 0; i < n; i++)
                {
                    var height = Math.Max(Math.Min(width, 3), Values[i] * (h - 2));
                    dc.DrawRoundedRectangle(brush, null, new Rect(i * (width + gap), h - height, width, height), Math.Min(width / 2, 4), Math.Min(width / 2, 4));
                }
                break;
        }
    }
}

/// <summary>Visualizer für alles, was der PC gerade abspielt. Bei Stille oder verdecktem Desktop ruht er vollständig.</summary>
public sealed class VisualizerWidget : Widget
{
    private readonly SpectrumView _view = new();
    private readonly TextBlock _hint = Ui.Text("Wartet auf Musik", 12.5, "TextFaintBrush");
    private readonly DispatcherTimer _watch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly float[] _samples = new float[LoopbackService.Window];
    private bool _listening, _drawing;
    private long _last;
    private float _peak = 0.6f;

    protected override bool PanelByDefault => true;

    protected override void Build()
    {
        Margin = new Thickness(18, 16, 18, 16);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(_view);
        Children.Add(_hint);
        _watch.Tick += (_, _) => { if (!App.Loopback.IsSilent) SetDrawing(true); };
    }

    public override void Start() { Style_(); Listen(!Covered); }
    public override void Stop() => Listen(false);
    protected override void OnCovered(bool covered) => Listen(!covered);
    public override void OnThemeChanged() => Style_();

    private void Style_()
    {
        _view.Look = Option("look", "bars");
        (_view.From, _view.To) = (App.Theme.Accent, App.Theme.Accent2);
        _view.InvalidateVisual();
    }

    private void Listen(bool on)
    {
        if (_listening == on) return;
        _listening = on;
        if (on) { App.Loopback.Acquire(); _watch.Start(); }
        else { SetDrawing(false); _watch.Stop(); App.Loopback.Release(); }
    }

    private void SetDrawing(bool on)
    {
        if (_drawing == on) return;
        _drawing = on;
        _last = Environment.TickCount64;
        Anim.To(_hint, OpacityProperty, on ? 0 : 1, 300);
        if (on) { _watch.Stop(); CompositionTarget.Rendering += OnFrame; }
        else { CompositionTarget.Rendering -= OnFrame; if (_listening) _watch.Start(); }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = Environment.TickCount64;
        if (now - _last < 22) return; // Rund 40 Bilder je Sekunde wirken flüssig und halbieren die Last gegenüber 60 und mehr.
        var seconds = Math.Min(0.1, (now - _last) / 1000.0);
        _last = now;
        var bands = Math.Clamp((int)(_view.ActualWidth / (_view.Look == "bars" ? 9 : 14)), 12, _view.Look == "circle" ? 40 : 72);
        float[] next;
        if (App.Loopback.IsSilent) next = new float[bands];
        else
        {
            App.Loopback.Read(_samples);
            next = Spectrum.Bands(_samples, App.Loopback.SampleRate, bands);
            // Leise Musik soll den Raum genauso nutzen wie laute.
            _peak = Math.Max(next.Max(), _peak * (float)Math.Pow(0.82, seconds));
            var gain = 0.96f / Math.Max(0.25f, _peak);
            for (var i = 0; i < next.Length; i++) next[i] = Math.Min(1, next[i] * gain);
        }
        if (!_view.Push(next, seconds) && App.Loopback.IsSilent) SetDrawing(false);
    }

    public override void BuildConfig(Form form)
    {
        form.Group("Visualizer");
        form.Segments("Stil", null, [("bars", "Balken"), ("wave", "Welle"), ("circle", "Kreis")], () => Option("look", "bars"), v => { SetOption("look", v); Style_(); });
        form.Info("Zeigt den Ton, den der PC über das Standardgerät ausgibt. Mikrofone werden nicht benutzt, und nichts wird gespeichert.");
    }
}
