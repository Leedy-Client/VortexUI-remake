using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>Ein eigenes Bild oder ein Ordner als Diashow.</summary>
public sealed class ImageWidget : Widget
{
    private readonly Border _front = new(), _back = new(), _frame = new();
    private readonly Grid _stage = new();
    private readonly TextBlock _caption = new() { TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(0x3A, 0x30, 0x48)) };
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private FrameworkElement? _empty;
    private List<string> _files = [];
    private int _index = -1, _request;

    protected override bool PanelByDefault => false;
    public override bool HasPanelOption => false;
    public override bool HasGlassOptions => false;
    public override bool HasPanel => Source.Length == 0;
    private string Source => Option("source");
    private string Shape => Option("shape", "round");
    private int Seconds => int.TryParse(Option("interval", "20"), out var s) ? Math.Clamp(s, 3, 3600) : 20;

    protected override void Build()
    {
        Background = Brushes.Transparent;
        _stage.Children.Add(_back);
        _stage.Children.Add(_front);
        _frame.Child = _stage;
        Children.Add(_frame);
        Children.Add(_caption);
        AllowDrop = true;
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) Choose(files[0]); };
        SizeChanged += (_, _) => Shapes();
        _timer.Tick += (_, _) => Step(1);
        ShowEmpty();
        Shapes();
    }

    public override void Start() => Load(keep: false);
    public override void Stop() { _timer.Stop(); _request++; }
    protected override void OnCovered(bool covered) => Pace();
    private void Pace() { _timer.Stop(); _timer.Interval = TimeSpan.FromSeconds(Seconds); if (_files.Count > 1 && !Covered) _timer.Start(); }

    private void Choose(string path)
    {
        if (!Directory.Exists(path) && !WallpaperService.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant())) { App.Desktop.ShowToast("Diese Datei ist kein unterstütztes Bild"); return; }
        SetOption("source", path);
        ShowEmpty();
        Host.Restyle();
        Load(keep: false);
    }

    private void PickImage() { if (Form.PickImage(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)) is { } file) Choose(file); }
    private void PickFolder() { var d = new OpenFolderDialog { Title = "Ordner für die Diashow" }; if (d.ShowDialog() == true) Choose(d.FolderName); }

    private void ShowEmpty()
    {
        if (_empty is not null) { Children.Remove(_empty); _empty = null; }
        if (Source.Length > 0) return;
        var text = Ui.Text("Bild oder Ordner hierher ziehen", 13, "TextDimBrush");
        (text.HorizontalAlignment, text.TextWrapping, text.TextAlignment) = (HorizontalAlignment.Center, TextWrapping.Wrap, TextAlignment.Center);
        var buttons = Ui.Row(8, Ui.Button("Bild …", PickImage, "AccentButton"), Ui.Button("Ordner …", PickFolder));
        (buttons.HorizontalAlignment, buttons.Margin) = (HorizontalAlignment.Center, new Thickness(0, 6, 0, 0));
        _empty = Ui.Column(8, Ui.Glyph("\uE8B9", 30, "AccentBrightBrush"), text, buttons);
        (_empty.VerticalAlignment, _empty.Margin) = (VerticalAlignment.Center, new Thickness(14));
        Children.Add(_empty);
    }

    private async void Load(bool keep)
    {
        var (source, request) = (Source, ++_request);
        if (source.Length == 0) return;
        var files = await Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(source)) return File.Exists(source) ? [source] : [];
                return Directory.EnumerateFiles(source).Where(f => WallpaperService.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.CurrentCultureIgnoreCase).Take(5000).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Bild-Widget: " + ex.Message); return new List<string>(); }
        });
        if (request != _request) return;
        _files = files;
        if (Flag("shuffle", false)) Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_files));
        if (_files.Count == 0) { Problem(Directory.Exists(source) ? "Der Ordner enthält keine Bilder" : "Das Bild ist nicht mehr da"); return; }
        if (!keep || _index < 0 || _index >= _files.Count) _index = 0;
        await Show(_files[_index]);
        Pace();
    }

    private void Problem(string text)
    {
        _front.Background = _back.Background = null;
        ToolTip = Source;
        if (_empty is not null) Children.Remove(_empty);
        var message = Ui.Text(text, 13, "TextDimBrush");
        (message.HorizontalAlignment, message.TextWrapping) = (HorizontalAlignment.Center, TextWrapping.Wrap);
        var button = Ui.Button("Neu wählen", () => { SetOption("source", ""); ShowEmpty(); Host.Restyle(); });
        button.HorizontalAlignment = HorizontalAlignment.Center;
        _empty = Ui.Column(8, Ui.Glyph("\uE7BA", 26, "TextFaintBrush"), message, button);
        _empty.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_empty);
    }

    private async void Step(int by)
    {
        if (_files.Count < 2) return;
        _index = (_index + by + _files.Count) % _files.Count;
        await Show(_files[_index]);
        Pace();
    }

    private async Task Show(string file)
    {
        var request = ++_request;
        var pixels = (int)Math.Clamp(Math.Max(ActualWidth, ActualHeight) * VisualTreeHelper.GetDpi(this).DpiScaleX * 1.6, 320, 2560);
        var image = await Task.Run(() => CustomWidgetStore.LoadOriented(file, pixels));
        if (request != _request) return;
        if (image is null) { if (_files.Count > 1) { _files.Remove(file); _index = -1; Step(1); } else Problem("Das Bild lässt sich nicht öffnen"); return; }
        ToolTip = null;
        if (_empty is not null) { Children.Remove(_empty); _empty = null; }
        _back.Background = _front.Background;
        var brush = new ImageBrush(image) { Stretch = Option("fit", "fill") == "fill" || Shape == "circle" ? Stretch.UniformToFill : Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        _front.Background = brush;
        Anim.To(_front, OpacityProperty, 1, 900, from: 0, done: () => { if (request == _request) _back.Background = null; });
        Shapes();
    }

    private void Shapes()
    {
        var (width, height) = (ActualWidth, ActualHeight);
        var polaroid = Shape == "photo" && Source.Length > 0;
        var side = polaroid ? Math.Max(8, Math.Min(width, height) * 0.045) : 0;
        var foot = polaroid ? Math.Max(30, height * 0.14) : 0;
        _frame.Padding = new Thickness(side, side, side, foot);
        _frame.Background = polaroid ? new SolidColorBrush(Color.FromRgb(0xF6, 0xF2, 0xFA)) : null;
        _frame.CornerRadius = new CornerRadius(4);
        var radius = Shape switch { "circle" => Math.Min(width, height) / 2, "round" => App.Settings.Current.Theme.CornerRadius, "photo" => 2, _ => 0 };
        (_front.CornerRadius, _back.CornerRadius) = (new CornerRadius(radius), new CornerRadius(radius));
        _stage.Width = Shape == "circle" && width > 0 ? Math.Min(width, height) : double.NaN;
        _stage.Height = _stage.Width;
        (_caption.Text, _caption.Visibility) = (Option("caption"), polaroid ? Visibility.Visible : Visibility.Collapsed);
        _caption.Margin = new Thickness(12, 0, 12, Math.Max(4, foot / 2 - 10));
        Effect = Source.Length > 0 && Flag("shadow", true) ? new DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Opacity = 0.5, RenderingBias = RenderingBias.Performance } : null;
    }

    public override IEnumerable<MenuItem> MenuItems()
    {
        if (_files.Count > 1) { yield return Ui.MenuItem("Nächstes Bild", "\uE893", () => Step(1)); yield return Ui.MenuItem("Voriges Bild", "\uE892", () => Step(-1)); }
        yield return Ui.MenuItem("Bild wählen …", "\uE8B9", PickImage);
        yield return Ui.MenuItem("Ordner wählen …", "\uE8B7", PickFolder);
        if (_index >= 0 && _index < _files.Count) yield return Ui.MenuItem("Bild öffnen", "\uE8A7", () => Launcher.Open(_files[_index]));
    }

    public override void BuildConfig(Form form)
    {
        form.Row("Quelle", Source.Length > 0 ? Source : "Noch nichts gewählt", Ui.Row(8, Ui.Button("Bild …", PickImage), Ui.Button("Ordner …", PickFolder)));
        form.Segments("Form", null, [("round", "Abgerundet"), ("rect", "Eckig"), ("circle", "Rund"), ("photo", "Foto")], () => Shape, v => { SetOption("shape", v); Shapes(); Load(keep: true); });
        form.TextBox("Bildunterschrift", "Erscheint in der Form „Foto“", () => Option("caption"), v => { SetOption("caption", v); Shapes(); });
        form.Segments("Ausschnitt", null, [("fill", "Füllen"), ("fit", "Ganz zeigen")], () => Option("fit", "fill"), v => { SetOption("fit", v); Load(keep: true); });
        FlagRow(form, "Schatten", null, "shadow", true, Shapes);
        form.Slider("Bildwechsel", "Nur bei einem Ordner", 5, 300, 5, () => Seconds, v => { SetOption("interval", ((int)v).ToString()); Pace(); }, v => v < 60 ? $"{v:0} s" : $"{v / 60:0.#} min");
        FlagRow(form, "Zufällige Reihenfolge", null, "shuffle", false, () => Load(keep: false));
    }
}

/// <summary>Freier Schriftzug, z. B. ein Zitat oder eine Überschrift für einen Desktopbereich.</summary>
public sealed class TextWidget : Widget
{
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    protected override bool PanelByDefault => false;

    protected override void Build()
    {
        Background = Brushes.Transparent;
        Margin = new Thickness(14, 8, 14, 8);
        Children.Add(_text);
        MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { Host.Configure(); e.Handled = true; } };
        SizeChanged += (_, _) => Fit();
        Apply();
    }

    public override void OnThemeChanged() => Apply();

    private void Apply()
    {
        _text.Text = Option("text", "一期一会\nJeder Augenblick ist einmalig");
        if (Option("font") is { Length: > 0 } font) _text.FontFamily = new FontFamily(font); else _text.Res(TextBlock.FontFamilyProperty, "UiFont");
        _text.FontWeight = Flag("bold", true) ? FontWeights.SemiBold : FontWeights.Normal;
        _text.FontStyle = Flag("italic", false) ? FontStyles.Italic : FontStyles.Normal;
        _text.TextAlignment = Option("align", "center") switch { "left" => TextAlignment.Left, "right" => TextAlignment.Right, _ => TextAlignment.Center };
        var color = Color.FromRgb(0xFF, 0xFF, 0xFF);
        switch (Option("tone", "auto"))
        {
            case "accent": _text.Res(TextBlock.ForegroundProperty, "AccentBrightBrush"); color = (Color)Application.Current.FindResource("AccentColor"); break;
            case "own": color = ThemeService.Parse(Option("color", "#FF9ECF"), color); _text.Foreground = ThemeService.Solid(color); break;
            default: _text.Res(TextBlock.ForegroundProperty, "TextBrush"); break;
        }
        // Ein Leuchten in Schriftfarbe oder ein dunkler Schatten hält den Text auf jedem Hintergrund lesbar.
        _text.Effect = Option("effect", "shadow") switch
        {
            "glow" => new DropShadowEffect { Color = color, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.85, RenderingBias = RenderingBias.Performance },
            "shadow" => new DropShadowEffect { Color = Colors.Black, BlurRadius = 12, ShadowDepth = 2, Opacity = 0.6, RenderingBias = RenderingBias.Performance },
            _ => null,
        };
        Fit();
    }

    /// <summary>Die eingestellte Größe ist die Obergrenze. Passt der Text nicht in die Fläche, wird er kleiner statt abgeschnitten.</summary>
    private void Fit()
    {
        var size = double.TryParse(Option("size", "34"), out var s) ? Math.Clamp(s, 10, 200) : 34;
        while (true)
        {
            (_text.FontSize, _text.LineHeight) = (size, size * 1.25);
            if (ActualWidth < 1 || size <= 9) return;
            _text.Measure(new Size(ActualWidth, double.PositiveInfinity));
            if (_text.DesiredSize.Height <= ActualHeight + 1) return;
            size *= 0.94;
        }
    }

    public override void BuildConfig(Form form)
    {
        void Set(string key, string value) { SetOption(key, value); Apply(); }
        var box = new TextBox { Text = Option("text", _text.Text), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 84, MaxHeight = 200, VerticalContentAlignment = VerticalAlignment.Top, MaxLength = 2000 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Text");
        box.TextChanged += (_, _) => Set("text", box.Text);
        form.Custom(box);
        form.Slider("Größe", null, 12, 160, 1, () => double.TryParse(Option("size", "34"), out var s) ? s : 34, v => Set("size", $"{v:0}"), v => $"{v:0} px");
        form.Choice("Schriftart", null, [("", "Wie im Design"), .. Fonts.SystemFontFamilies.Select(f => f.Source).Order(StringComparer.CurrentCultureIgnoreCase).Select(f => (f, f))], () => Option("font"), v => Set("font", v));
        FlagRow(form, "Fett", null, "bold", true, Apply);
        FlagRow(form, "Kursiv", null, "italic", false, Apply);
        form.Segments("Ausrichtung", null, [("left", "Links"), ("center", "Mitte"), ("right", "Rechts")], () => Option("align", "center"), v => Set("align", v));
        form.Segments("Farbe", "Automatisch richtet sich nach dem Hintergrund", [("auto", "Automatisch"), ("accent", "Akzentfarbe"), ("own", "Eigene")], () => Option("tone", "auto"), v => Set("tone", v));
        form.Color("Farbton", null, () => Option("color", "#FF9ECF"), v => { SetOption("color", v); Set("tone", "own"); });
        form.Segments("Effekt", null, [("none", "Ohne"), ("shadow", "Schatten"), ("glow", "Leuchten")], () => Option("effect", "shadow"), v => Set("effect", v));
    }
}

/// <summary>Japanisch inspirierte Zierelemente, alle als Vektoren gezeichnet.</summary>
public sealed class DecorationWidget : Widget
{
    public static readonly (string Id, string Name)[] Motifs = [("enso", "Enso-Kreis"), ("moon", "Mondphase"), ("lantern", "Papierlaterne"), ("blossom", "Kirschblüte"), ("torii", "Torii-Tor"), ("waves", "Wellenmuster"), ("line", "Zierlinie")];

    private readonly DecorationArt _art = new() { IsHitTestVisible = false };
    private readonly TextBlock _label = Ui.Text("", 13, "TextDimBrush");
    private readonly RotateTransform _turn = new();
    private readonly DispatcherTimer _hour = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(20) };

    protected override bool PanelByDefault => false;
    private string Motif => Option("motif", "enso");
    public override string Title => Motifs.FirstOrDefault(m => m.Id == Motif).Name ?? "Dekoration";

    protected override void Build()
    {
        Background = Brushes.Transparent;
        _art.RenderTransform = _turn;
        (_label.HorizontalAlignment, _label.Margin) = (HorizontalAlignment.Center, new Thickness(0, 0, 0, 6));
        Rows(4, (Ui.Star, _art), (Ui.Auto, _label));
        _hour.Tick += (_, _) => Apply();
        Apply();
    }

    public override void Start() { _hour.Start(); Move(); }
    public override void Stop() { _hour.Stop(); _turn.BeginAnimation(RotateTransform.AngleProperty, null); }
    public override void OnThemeChanged() => Apply();
    protected override void OnCovered(bool covered) => Move();

    private void Apply()
    {
        var accent = (Color)Application.Current.FindResource("AccentColor");
        var phase = Moon.Phase(DateTime.UtcNow);
        _art.Set(Motif, Option("tone", "motif") switch { "accent" => accent, "own" => ThemeService.Parse(Option("color", "#FF9ECF"), accent), _ => null }, accent, phase);
        var label = Motif == "moon" && Flag("label", true);
        (_label.Text, _label.Visibility) = ($"{Moon.Name(phase)}, {Moon.Illumination(phase) * 100:0} %", label ? Visibility.Visible : Visibility.Collapsed);
        Opacity = double.TryParse(Option("opacity", "100"), out var o) ? Math.Clamp(o / 100, 0.1, 1) : 1;
        Move();
    }

    /// <summary>Laterne und Blüte pendeln sanft um den Aufhängepunkt. 24 Bilder je Sekunde genügen und schonen die Grafikkarte.</summary>
    private void Move()
    {
        _turn.BeginAnimation(RotateTransform.AngleProperty, null);
        if (Motif is not ("lantern" or "blossom") || !Flag("move", false) || Covered || !Anim.Enabled || !IsLoaded) return;
        _art.RenderTransformOrigin = Motif == "lantern" ? new Point(0.5, 0) : new Point(0.5, 0.5);
        var swing = new DoubleAnimation(-3.5, 3.5, TimeSpan.FromSeconds(3.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(swing, 24);
        _turn.BeginAnimation(RotateTransform.AngleProperty, swing);
    }

    public override void BuildConfig(Form form)
    {
        void Set(string key, string value) { SetOption(key, value); Apply(); }
        form.Choice("Motiv", null, Motifs, () => Motif, v => Set("motif", v));
        form.Segments("Farbe", null, [("motif", "Wie gemalt"), ("accent", "Akzent"), ("own", "Eigene")], () => Option("tone", "motif"), v => Set("tone", v));
        form.Color("Farbton", null, () => Option("color", "#FF9ECF"), v => { SetOption("color", v); Set("tone", "own"); });
        form.Slider("Deckkraft", null, 10, 100, 5, () => double.TryParse(Option("opacity", "100"), out var o) ? o : 100, v => Set("opacity", $"{v:0}"), v => $"{v:0} %");
        FlagRow(form, "Sanfte Bewegung", "Laterne und Kirschblüte", "move", false, Move);
        FlagRow(form, "Mondphase beschriften", null, "label", true, Apply);
    }
}

public sealed class DecorationArt : FrameworkElement
{
    private static readonly Color Sakura = Color.FromRgb(0xFF, 0xA9, 0xCF), Red = Color.FromRgb(0xE2, 0x3D, 0x54), Paper = Color.FromRgb(0xFF, 0xC4, 0x74);
    private string _motif = "enso";
    private Color? _tone;
    private Color _accent;
    private double _phase;

    public void Set(string motif, Color? tone, Color accent, double phase) { (_motif, _tone, _accent, _phase) = (motif, tone, accent, phase); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, s = Math.Min(w, h);
        if (s < 12) return;
        // Quadratische Motive zeichnen in einem Feld von 100 × 100, das hier mittig eingepasst wird.
        void Square(Action draw)
        {
            dc.PushTransform(new MatrixTransform(s / 100, 0, 0, s / 100, (w - s) / 2, (h - s) / 2));
            draw();
            dc.Pop();
        }
        switch (_motif)
        {
            case "moon": Square(() => MoonDisc(dc)); break;
            case "lantern": Square(() => Lantern(dc)); break;
            case "blossom": Square(() => { Blossom(dc, 46, 52, 34, 8, _tone ?? Sakura); Blossom(dc, 82, 22, 13, 40, _tone ?? Sakura); Blossom(dc, 85, 78, 8, 12, _tone ?? Sakura); }); break;
            case "torii": Square(() => Torii(dc)); break;
            case "waves": Waves(dc, w, h); break;
            case "line": Line(dc, w, h); break;
            default: Square(() => Enso(dc)); break;
        }
    }

    private static Brush Solid(Color c, byte alpha = 0xFF) => ThemeService.Solid(ThemeService.WithAlpha(c, alpha));
    private static Pen Round(Brush brush, double width) { var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; pen.Freeze(); return pen; }

    /// <summary>Pinselkreis aus vielen versetzten Haaren. Fester Startwert, damit er bei jedem Zeichnen gleich aussieht.</summary>
    private void Enso(DrawingContext dc)
    {
        var random = new Random(7);
        var color = _tone ?? Colors.White;
        for (var hair = 0; hair < 34; hair++)
        {
            double t = hair / 33.0, radius = 33 + t * 10, start = -112 + random.NextDouble() * 5, length = 318 - Math.Abs(t - 0.45) * 60 - random.NextDouble() * 34;
            var line = new StreamGeometry();
            using (var g = line.Open())
                for (var i = 0; i <= 60; i++)
                {
                    double p = i / 60.0, angle = (start + length * p) * Math.PI / 180, r = 38 + (radius - 38) * (1 - 0.62 * p) + Math.Sin(p * 9 + hair) * 0.25;
                    var point = new Point(50 + r * Math.Cos(angle), 50 + r * Math.Sin(angle) * 0.985);
                    if (i == 0) g.BeginFigure(point, false, false); else g.LineTo(point, true, true);
                }
            line.Freeze();
            dc.DrawGeometry(null, Round(Solid(color, (byte)(60 + random.Next(120))), 0.35 + random.NextDouble() * 0.6), line);
        }
    }

    private void MoonDisc(DrawingContext dc)
    {
        var color = _tone ?? Color.FromRgb(0xF1, 0xEC, 0xFA);
        var center = new Point(50, 50);
        const double r = 38;
        var glow = new RadialGradientBrush(ThemeService.WithAlpha(color, 0x46), ThemeService.WithAlpha(color, 0)) { GradientOrigin = new Point(0.5, 0.5) };
        dc.DrawEllipse(glow, null, center, 50, 50);
        dc.DrawEllipse(Solid(ThemeService.Mix(color, Color.FromRgb(0x16, 0x0E, 0x2B), 0.86), 0xE0), new Pen(Solid(color, 0x30), 0.5), center, r, r);
        // Lichtgrenze: ein Halbkreis am Rand, eine halbe Ellipse als Rückweg.
        var waxing = _phase < 0.5;
        var across = Math.Cos(_phase * 2 * Math.PI);
        if (Moon.Illumination(_phase) < 0.01) return;
        var lit = new StreamGeometry();
        using (var g = lit.Open())
        {
            g.BeginFigure(new Point(50, 50 - r), true, true);
            g.ArcTo(new Point(50, 50 + r), new Size(r, r), 0, false, waxing ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
            g.ArcTo(new Point(50, 50 - r), new Size(Math.Max(0.01, r * Math.Abs(across)), r), 0, false, (across > 0) == waxing ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, false);
        }
        lit.Freeze();
        dc.DrawGeometry(new RadialGradientBrush(ThemeService.Mix(color, Colors.White, 0.5), ThemeService.Mix(color, Color.FromRgb(0x6C, 0x5C, 0x94), 0.28)) { GradientOrigin = new Point(0.42, 0.36), RadiusX = 0.7, RadiusY = 0.7 }, null, lit);
        dc.PushClip(lit);
        foreach (var (x, y, rx, ry, a) in new[] { (39.0, 38.0, 11.0, 9.0, 0x30), (55, 34, 8, 6, 0x2A), (60, 48, 9, 8, 0x22), (36, 56, 7, 10, 0x26), (52, 66, 6, 4, 0x20), (66, 62, 4, 4, 0x1C), (46, 24, 4, 3, 0x1C) })
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb((byte)(a * 2), 0x5A, 0x4A, 0x86), Color.FromArgb(0, 0x5A, 0x4A, 0x86)), null, new Point(x, y), rx * 1.4, ry * 1.4);
        dc.Pop();
    }

    private void Lantern(DrawingContext dc)
    {
        var paper = _tone ?? Paper;
        var dark = Color.FromRgb(0x24, 0x14, 0x22);
        dc.DrawEllipse(new RadialGradientBrush(ThemeService.WithAlpha(paper, 0x6A), ThemeService.WithAlpha(paper, 0)), null, new Point(50, 50), 50, 48);
        dc.DrawLine(Round(Solid(dark), 0.9), new Point(50, 0), new Point(50, 18));
        var body = Geometry.Parse("M36,22 C22,30 20,42 20,50 C20,58 22,70 36,78 L64,78 C78,70 80,58 80,50 C80,42 78,30 64,22 Z");
        dc.DrawGeometry(new RadialGradientBrush([new(ThemeService.Mix(paper, Colors.White, 0.75), 0), new(paper, 0.55), new(ThemeService.Mix(paper, Red, 0.55), 1)]) { GradientOrigin = new Point(0.5, 0.55), RadiusX = 0.62, RadiusY = 0.62 }, null, body);
        dc.PushClip(body);
        for (var i = 1; i < 8; i++)
        {
            var y = 22 + i * 7.0;
            dc.DrawGeometry(null, new Pen(Solid(ThemeService.Mix(paper, dark, 0.6), 0x58), 0.5), Geometry.Parse(FormattableString.Invariant($"M18,{y - 1} Q50,{y + 2.4} 82,{y - 1}")));
        }
        dc.Pop();
        foreach (var (y, half) in new[] { (17.5, 15.5), (77.0, 15.5) }) dc.DrawRoundedRectangle(Solid(dark), null, new Rect(50 - half, y, half * 2, 5), 1.6, 1.6);
        dc.DrawLine(Round(Solid(ThemeService.Mix(paper, Red, 0.6)), 1), new Point(50, 82), new Point(50, 88));
        for (var i = -2; i <= 2; i++) dc.DrawLine(Round(Solid(ThemeService.Mix(paper, Red, 0.6), 0xD0), 0.7), new Point(50 + i * 0.5, 88), new Point(50 + i * 1.5, 98));
    }

    private static void Blossom(DrawingContext dc, double x, double y, double r, double turn, Color color)
    {
        var petal = Geometry.Parse("M0,0 C-0.34,-0.24 -0.5,-0.62 -0.24,-0.95 Q-0.1,-1.02 0,-0.86 Q0.1,-1.02 0.24,-0.95 C0.5,-0.62 0.34,-0.24 0,0 Z");
        var deep = ThemeService.Mix(color, Color.FromRgb(0xD8, 0x3A, 0x86), 0.6);
        dc.DrawEllipse(new RadialGradientBrush(ThemeService.WithAlpha(color, 0x40), ThemeService.WithAlpha(color, 0)), null, new Point(x, y), r * 1.35, r * 1.35);
        dc.PushTransform(new TranslateTransform(x, y));
        for (var i = 0; i < 5; i++)
        {
            dc.PushTransform(new RotateTransform(turn + i * 72));
            dc.PushTransform(new ScaleTransform(r, r));
            dc.DrawGeometry(new LinearGradientBrush(ThemeService.Mix(color, Colors.White, 0.45), deep, 90), new Pen(Solid(Colors.White, 0x50), 0.012), petal);
            dc.Pop();
            for (var k = -1; k <= 1; k++)
            {
                double a = k * 0.2, length = r * (0.42 - Math.Abs(k) * 0.05);
                var tip = new Point(Math.Sin(a) * length, -Math.Cos(a) * length);
                dc.DrawLine(new Pen(Solid(Colors.White, 0x90), r * 0.013), new Point(0, 0), tip);
                dc.DrawEllipse(Solid(Color.FromRgb(0xFF, 0xE3, 0x9A)), null, tip, r * 0.032, r * 0.032);
            }
            dc.Pop();
        }
        dc.DrawEllipse(Solid(deep), null, new Point(0, 0), r * 0.08, r * 0.08);
        dc.Pop();
    }

    private void Torii(DrawingContext dc)
    {
        var color = _tone ?? Red;
        var sun = ThemeService.Mix(_tone ?? _accent, Colors.White, 0.25);
        dc.DrawEllipse(new LinearGradientBrush(ThemeService.WithAlpha(sun, 0xD8), ThemeService.WithAlpha(sun, 0x18), 90), null, new Point(50, 46), 34, 34);
        var paint = new LinearGradientBrush(ThemeService.Mix(color, Colors.White, 0.12), ThemeService.Mix(color, Colors.Black, 0.38), 90);
        var black = Solid(Color.FromRgb(0x1C, 0x10, 0x22));
        dc.DrawGeometry(paint, null, Geometry.Parse("F1 M28,34 L34,34 L32.5,92 L25,92 Z M66,34 L72,34 L75,92 L67.5,92 Z M18,44 L82,44 L82,49.5 L18,49.5 Z M47.5,32 L52.5,32 L52.5,45 L47.5,45 Z M10,28 Q50,34 90,28 L89,34 Q50,38.5 11,34 Z"));
        dc.DrawGeometry(black, null, Geometry.Parse("F1 M6,22 Q50,31 94,22 L91.5,28.5 Q50,35 8.5,28.5 Z M23.5,89 L34,89 L34,94 L23.5,94 Z M66,89 L76.5,89 L76.5,94 L66,94 Z"));
    }

    private void Waves(DrawingContext dc, double w, double h)
    {
        var color = _tone ?? ThemeService.Mix(_accent, Colors.White, 0.45);
        const double r = 26;
        var pen = new Pen(Solid(color, 0xC0), 1.3);
        var fill = Solid(Color.FromRgb(0x14, 0x0A, 0x28), 0x38);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 12, 12));
        dc.PushOpacityMask(new LinearGradientBrush([new(Color.FromArgb(0x10, 0, 0, 0), 0), new(Colors.Black, 1)], 90));
        var rows = (int)Math.Ceiling(h / (r / 2)) + 2;
        for (var row = 0; row <= rows; row++)
            for (var x = row % 2 == 0 ? 0 : r; x <= w + r; x += 2 * r)
                for (var ring = 0; ring < 4; ring++) dc.DrawEllipse(ring == 0 ? fill : null, pen, new Point(x, row * r / 2 + r / 2), r * (1 - ring * 0.24), r * (1 - ring * 0.24));
        dc.Pop();
        dc.Pop();
    }

    private void Line(DrawingContext dc, double w, double h)
    {
        var color = _tone ?? ThemeService.Mix(_accent, Colors.White, 0.3);
        double y = h / 2, m = w / 2, size = Math.Min(h * 0.9, 26);
        LinearGradientBrush Fade(bool left) => new(left ? ThemeService.WithAlpha(color, 0) : color, left ? color : ThemeService.WithAlpha(color, 0), 0);
        dc.DrawRectangle(Fade(true), null, new Rect(0, y - 0.8, Math.Max(0, m - size * 0.8), 1.6));
        dc.DrawRectangle(Fade(false), null, new Rect(m + size * 0.8, y - 0.8, Math.Max(0, m - size * 0.8), 1.6));
        Blossom(dc, m, y, size / 2, 0, _tone ?? Sakura);
    }
}
