using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Werte, die ein eigenes Widget live anzeigen kann.</summary>
public static class LiveValues
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static readonly IReadOnlyList<(string Id, string Name)> All =
    [
        ("time", "Uhrzeit"), ("seconds", "Uhrzeit mit Sekunden"), ("date", "Datum"), ("weekday", "Wochentag"), ("greeting", "Begrüßung nach Tageszeit"),
        ("song", "Titel"), ("artist", "Interpret"), ("cpu", "CPU-Auslastung"), ("ram", "RAM-Auslastung"), ("gpu", "GPU-Auslastung"), ("battery", "Akkustand"), ("uptime", "Laufzeit des PCs"),
    ];

    public static bool NeedsMetrics(string id) => id is "cpu" or "ram" or "gpu";
    public static bool NeedsMedia(string id) => id is "song" or "artist";

    public static string Read(string id, VortexHost host, Metrics? metrics)
    {
        var now = DateTime.Now;
        return id switch
        {
            "time" => now.ToString("HH:mm", German),
            "seconds" => now.ToString("HH:mm:ss", German),
            "date" => now.ToString("d. MMMM yyyy", German),
            "weekday" => now.ToString("dddd", German),
            "greeting" => now.Hour switch { < 5 => "Gute Nacht", < 11 => "Guten Morgen", < 18 => "Guten Tag", _ => "Guten Abend" },
            "song" => host.Media.State?.Title is { Length: > 0 } title ? title : "Keine Wiedergabe",
            "artist" => host.Media.State?.Artist ?? "",
            "cpu" => metrics is null ? "–" : $"{metrics.Cpu:0} %",
            "ram" => metrics is null ? "–" : $"{metrics.Ram:0} %",
            "gpu" => metrics?.Gpu is { } gpu ? $"{gpu:0} %" : "–",
            "battery" => BatteryState.Read() is { Present: true } b ? $"{b.Percent} %" : "Netzbetrieb",
            "uptime" => MachineInfo.Uptime is var up && up.TotalDays >= 1 ? $"{(int)up.TotalDays} T {up.Hours} Std" : $"{MachineInfo.Uptime.Hours} Std {MachineInfo.Uptime.Minutes} Min",
            _ => "",
        };
    }
}

/// <summary>Führt die Aktion eines Elements aus.</summary>
public static class ElementActions
{
    public static readonly IReadOnlyList<(ElementAction Action, string Name, string? Target)> All =
    [
        (ElementAction.None, "Keine", null), (ElementAction.OpenUrl, "Webseite öffnen", "Adresse"), (ElementAction.OpenPath, "Programm, Datei oder Ordner öffnen", "Pfad"),
        (ElementAction.PlayPause, "Musik: Wiedergabe/Pause", null), (ElementAction.NextTrack, "Musik: nächster Titel", null), (ElementAction.PreviousTrack, "Musik: voriger Titel", null),
        (ElementAction.SteamGame, "Steam-Spiel starten", "Spiel"), (ElementAction.StartTimer, "Timer starten", "Dauer, z. B. 5 oder 1:30"), (ElementAction.CopyText, "Text kopieren", "Text"),
        (ElementAction.NextWallpaper, "Nächster Hintergrund", null), (ElementAction.NextLayout, "Nächstes Layout", null), (ElementAction.StartMenu, "Startmenü öffnen", null), (ElementAction.Settings, "VortexUI-Einstellungen", null),
    ];

    public static async void Run(VortexHost host, CustomElement element)
    {
        void Toast(string text) => host.Desktop.ShowToast(text, 2.5);
        try
        {
            switch (element.Action)
            {
                case ElementAction.OpenUrl:
                    if (WebAddress.Parse(element.Target, out var problem) is null) Toast(problem); else WebService.OpenInBrowser(element.Target);
                    break;
                case ElementAction.OpenPath:
                    if (element.Target.Trim().Length == 0) Toast("Für diese Schaltfläche ist noch kein Ziel festgelegt.");
                    else Launcher.Open(Environment.ExpandEnvironmentVariables(element.Target.Trim()), element.Text.Length > 0 ? element.Text : null);
                    break;
                case ElementAction.PlayPause: await host.Media.PlayPauseAsync(); break;
                case ElementAction.NextTrack: await host.Media.NextAsync(); break;
                case ElementAction.PreviousTrack: await host.Media.PreviousAsync(); break;
                case ElementAction.NextLayout: host.NextLayout(); break;
                case ElementAction.NextWallpaper: host.Wallpaper.Next(); break;
                case ElementAction.StartMenu: host.ToggleMenu(); break;
                case ElementAction.Settings: host.ShowSettings(); break;
                case ElementAction.CopyText: Clipboard.SetText(element.Target); Toast("Kopiert"); break;
                case ElementAction.SteamGame:
                    if (uint.TryParse(element.Target, out var id) && host.Steam.Data?.Find(id) is { } game) host.Steam.Launch(game);
                    else if (uint.TryParse(element.Target, out id) && id > 0) Launcher.Open($"steam://rungameid/{id}", "Steam");
                    else Toast("Für diese Schaltfläche ist noch kein Spiel ausgewählt.");
                    break;
                case ElementAction.StartTimer:
                    if (!TimerItem.TryParseDuration(element.Target, out var seconds)) { Toast("Die Timer-Dauer ist nicht lesbar."); break; }
                    var timer = new TimerItem { Name = element.Text.Length > 0 ? element.Text : "Timer", Seconds = seconds, Listed = true };
                    host.Timers.Add(timer);
                    host.Timers.Update(() => timer.Start(DateTime.UtcNow));
                    Toast($"Timer läuft: {TimerItem.Format(seconds)}");
                    break;
            }
        }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException) { Log.Warn("Aktion im eigenen Widget: " + ex.Message); }
    }
}

/// <summary>Zeichnet ein eigenes Widget. Desktop, Vorschau und Builder benutzen dieselbe Darstellung.</summary>
public sealed class CustomWidgetView : Grid
{
    private readonly VortexHost _host;
    private readonly bool _design;
    private readonly Canvas _canvas = new() { ClipToBounds = false };
    private readonly Border _back = new();
    private readonly List<(CustomElement Element, TextBlock Block)> _live = [];
    private readonly Dictionary<string, FrameworkElement> _items = [];
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background);
    private Metrics? _metrics;
    private bool _running, _metricsOn, _mediaOn;

    public CustomWidget Widget { get; private set; }

    public CustomWidgetView(VortexHost host, CustomWidget widget, bool design = false)
    {
        (_host, Widget, _design) = (host, widget, design);
        Children.Add(_back);
        Children.Add(_canvas);
        _clock.Tick += (_, _) => { Refresh(); Schedule(); };
        Show(widget);
    }

    public FrameworkElement? ItemFor(string id) => _items.GetValueOrDefault(id);

    public void Show(CustomWidget widget)
    {
        Widget = widget;
        (Width, Height) = (widget.Width, widget.Height);
        var round = widget.Background switch { BackgroundKind.None => 0, BackgroundKind.Glass => _host.Settings.Current.Theme.CornerRadius, _ => widget.Radius };
        Clip = new RectangleGeometry(new Rect(0, 0, widget.Width, widget.Height), round, round);
        ShowBackground();
        _canvas.Children.Clear();
        _items.Clear();
        _live.Clear();
        foreach (var element in widget.Elements)
        {
            var item = Create(element);
            _items[element.Id] = item;
            _canvas.Children.Add(item);
            Place(element, item);
        }
        Refresh();
        if (_running) { Stop(); Start(); }
    }

    public void Place(CustomElement e) { if (ItemFor(e.Id) is { } item) Place(e, item); }

    private static void Place(CustomElement e, FrameworkElement item)
    {
        Canvas.SetLeft(item, e.X);
        Canvas.SetTop(item, e.Y);
        (item.Width, item.Height, item.Opacity) = (e.Width, e.Height, e.Opacity);
        item.RenderTransformOrigin = Paint.Origin(0.5, 0.5);
        item.RenderTransform = e.Rotation == 0 ? Transform.Identity : new RotateTransform(e.Rotation);
    }

    private void ShowBackground()
    {
        var w = Widget;
        _back.CornerRadius = new CornerRadius(w.Radius);
        _back.Opacity = w.BackgroundOpacity;
        Color c1 = ThemeService.Parse(w.Color1, _host.Theme.Panel), c2 = ThemeService.Parse(w.Color2, _host.Theme.Accent);
        var image = w.Background == BackgroundKind.Image ? _host.CustomWidgets.GetImage(w.BackgroundImage) : null;
        _back.Background = w.Background switch
        {
            BackgroundKind.Color => ThemeService.Solid(c1),
            BackgroundKind.Gradient => Gradient(c1, c2, w.Angle),
            BackgroundKind.Image => image is null ? ThemeService.Solid(c1) : Paint.Picture(image),
            _ => null,
        };
        // Auf eigenem Untergrund richtet sich die Textfarbe nach diesem, nicht nach dem Desktop-Hintergrund.
        double? light = w.BackgroundOpacity < 0.45 ? null : w.Background switch
        {
            BackgroundKind.Color => Luminance(c1), BackgroundKind.Gradient => (Luminance(c1) + Luminance(c2)) / 2, BackgroundKind.Image => image is null ? Luminance(c1) : Luminance(image), _ => null,
        };
        Resources.Clear();
        if (light is { } value) _host.Theme.ApplyLook(Resources, value > 0.58);
    }

    public static LinearGradientBrush Gradient(Color a, Color b, double angle)
    {
        var rad = angle * Math.PI / 180;
        double x = Math.Cos(rad) / 2, y = Math.Sin(rad) / 2;
        return Paint.Linear(a, b, new Point(0.5 - x, 0.5 - y), new Point(0.5 + x, 0.5 + y));
    }

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;

    private static double Luminance(ImageSource source)
    {
        if (source is not BitmapSource image) return 0;
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(12.0 / image.PixelWidth, 12.0 / image.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var data = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(data, small.PixelWidth * 4, 0);
        double sum = 0;
        for (var i = 0; i < data.Length; i += 4) sum += Luminance(Color.FromRgb(data[i + 2], data[i + 1], data[i]));
        return sum / Math.Max(1, data.Length / 4);
    }

    // ---------------------------------------------------------------- Elemente

    private Color? Pick(string hex) => hex.Length > 0 ? ThemeService.Parse(hex, _host.Theme.Accent) : null;

    private T Tone<T>(T element, DependencyProperty property, string hex, string fallback) where T : FrameworkElement
    {
        if (Pick(hex) is { } color) element.SetValue(property, ThemeService.Solid(color)); else element.SetResourceReference(property, fallback);
        return element;
    }

    private FrameworkElement Create(CustomElement e)
    {
        FrameworkElement item = e.Kind switch
        {
            ElementKind.Text or ElementKind.Value => TextItem(e),
            ElementKind.Image => ImageItem(e),
            ElementKind.Button => ButtonItem(e),
            ElementKind.Icon => IconItem(e),
            _ => ShapeItem(e),
        };
        if (e.Action == ElementAction.None || _design) { item.IsHitTestVisible = false; return item; }
        var box = new ActionBox(() => ElementActions.Run(_host, e)) { Child = item, Background = Brushes.Transparent };
        MakeClickable(e, box);
        return box;
    }

    /// <summary>Rahmen um ein Element mit Aktion. Meldet sich bei Bildschirmleser und Fernbedienung als Schaltfläche.</summary>
    private sealed class ActionBox(Action run) : Border
    {
#if MAC
        protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this, run);

        private sealed class Peer(ActionBox owner, Action run) : Avalonia.Automation.Peers.ControlAutomationPeer(owner), Avalonia.Automation.Provider.IInvokeProvider
        {
            protected override Avalonia.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => Avalonia.Automation.Peers.AutomationControlType.Button;
            public void Invoke() => Owner.Dispatcher.BeginInvoke(run);
        }
#else
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this, run);

        private sealed class Peer(ActionBox owner, Action run) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner), System.Windows.Automation.Provider.IInvokeProvider
        {
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Button;
            public override object? GetPattern(System.Windows.Automation.Peers.PatternInterface pattern) => pattern == System.Windows.Automation.Peers.PatternInterface.Invoke ? this : base.GetPattern(pattern);
            public void Invoke() => Owner.Dispatcher.BeginInvoke(run);
        }
#endif
    }

    private TextBlock Block(CustomElement e, string text, string color, string fallback)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = e.FontSize, FontWeight = e.Bold ? FontWeights.SemiBold : FontWeights.Normal, FontStyle = e.Italic ? FontStyles.Italic : FontStyles.Normal,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = e.Align switch { TextAlign.Center => TextAlignment.Center, TextAlign.Right => TextAlignment.Right, _ => TextAlignment.Left },
        };
        if (e.Font.Length > 0) block.FontFamily = new FontFamily(e.Font + ", Segoe UI"); else block.SetResourceReference(TextBlock.FontFamilyProperty, e.FontSize >= 18 ? "UiFont" : "UiTextFont");
        return Tone(block, TextBlock.ForegroundProperty, color, fallback);
    }

    private FrameworkElement TextItem(CustomElement e)
    {
        var block = Block(e, e.Text, e.Color, "TextBrush");
        if (e.Kind == ElementKind.Value) { block.TextWrapping = TextWrapping.NoWrap; _live.Add((e, block)); }
        return new Border { Child = block, Background = e.Action != ElementAction.None ? Brushes.Transparent : null };
    }

    private FrameworkElement ImageItem(CustomElement e)
    {
        var image = _host.CustomWidgets.GetImage(e.Image);
        var frame = new Border { CornerRadius = new CornerRadius(e.Radius) };
        if (image is not null) { frame.Background = Paint.Picture(image, e.Cover ? Stretch.UniformToFill : Stretch.Uniform); RenderOptions.SetBitmapScalingMode(frame, BitmapScalingMode.HighQuality); }
        else if (_design) { frame.Res(Border.BackgroundProperty, "CardBrush"); frame.Child = Ui.Glyph("\uE8B9", Math.Clamp(Math.Min(e.Width, e.Height) * 0.35, 12, 40), "TextFaintBrush"); }
        return frame;
    }

    private FrameworkElement ButtonItem(CustomElement e)
    {
        var parts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var ink = Pick(e.Fill) is { } fill && Luminance(fill) > 0.62 ? "#15101F" : "#FFFFFF";
        var color = e.Color.Length > 0 ? e.Color : ink;
        var image = _host.CustomWidgets.GetImage(e.Image);
        if (image is not null)
        {
            var size = Math.Clamp(e.Height * 0.55, 12, 64);
            parts.Children.Add(new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.2), Background = Paint.Picture(image) });
        }
        else if (e.Glyph.Length > 0) { var glyph = Ui.Glyph(e.Glyph, e.FontSize * 1.15); glyph.Foreground = ThemeService.Solid(ThemeService.Parse(color, Colors.White)); parts.Children.Add(glyph); }
        if (e.Text.Length > 0)
        {
            var text = Block(e, e.Text, color, "TextBrush");
            text.TextWrapping = TextWrapping.NoWrap;
            if (parts.Children.Count > 0) text.Margin = new Thickness(e.FontSize * 0.6, 0, 0, 0);
            parts.Children.Add(text);
        }
        var frame = new Border { CornerRadius = new CornerRadius(e.Radius), Child = parts, ClipToBounds = false };
        return Tone(frame, Border.BackgroundProperty, e.Fill, "AccentGradient");
    }

    private FrameworkElement IconItem(CustomElement e)
    {
        var glyph = Ui.Glyph(e.Glyph.Length > 0 ? e.Glyph : "\uE734", Math.Min(e.Width, e.Height) * (e.Fill.Length > 0 ? 0.5 : 0.8));
        Tone(glyph, TextBlock.ForegroundProperty, e.Color, "AccentBrightBrush");
        return new Border { Child = glyph, CornerRadius = new CornerRadius(e.Radius), Background = Pick(e.Fill) is { } fill ? ThemeService.Solid(fill) : Brushes.Transparent };
    }

    private FrameworkElement ShapeItem(CustomElement e)
    {
        if (e.Shape == ShapeKind.Ellipse) return Tone(new Ellipse(), Shape.FillProperty, e.Fill, "AccentGradient");
        return Tone(new Border { CornerRadius = new CornerRadius(e.Shape == ShapeKind.Line ? Math.Min(e.Width, e.Height) / 2 : e.Radius) }, Border.BackgroundProperty, e.Fill, "AccentGradient");
    }

    private void MakeClickable(CustomElement e, FrameworkElement item)
    {
        item.Cursor = Cursors.Hand;
        item.Focusable = true;
        if (this.TryFindResource("Focus") is Style ring) item.FocusVisualStyle = ring;
        var name = e.Text.Length > 0 ? e.Text : ElementActions.All.First(a => a.Action == e.Action).Name;
        System.Windows.Automation.AutomationProperties.SetName(item, name);
        if (e.Action is ElementAction.OpenUrl or ElementAction.OpenPath) item.ToolTip = e.Target;
        var lighten = new DropShadowEffect { Color = _host.Theme.Accent, BlurRadius = 18, ShadowDepth = 0, Opacity = 0 };
        item.MouseEnter += (_, _) =>
        {
            if (!_host.ReduceEffects) { item.Effect = lighten; Anim.To(lighten, DropShadowEffect.OpacityProperty, 0.75, 140); }
            Anim.To(item, OpacityProperty, Math.Min(1, e.Opacity + 0.12), 120);
        };
        item.MouseLeave += (_, _) =>
        {
            item.Effect = null;
            Anim.To(item, OpacityProperty, e.Opacity, 160);
        };
        item.MouseLeftButtonDown += (_, a) => { a.Handled = true; item.CaptureMouse(); Anim.To(item, OpacityProperty, e.Opacity * 0.7, 60); };
        item.MouseLeftButtonUp += (_, a) =>
        {
            if (!item.IsMouseCaptured) return;
            item.ReleaseMouseCapture();
            a.Handled = true;
            Anim.To(item, OpacityProperty, e.Opacity, 160);
            var p = a.GetPosition(item);
            if (p.X >= 0 && p.Y >= 0 && p.X <= item.ActualWidth && p.Y <= item.ActualHeight) ElementActions.Run(_host, e);
        };
        item.KeyDown += (_, a) => { if (a.Key is Key.Enter or Key.Space) { a.Handled = true; ElementActions.Run(_host, e); } };
    }

    // ---------------------------------------------------------------- Live-Werte

    public void Start()
    {
        if (_running) return;
        _running = true;
        if (_live.Any(l => LiveValues.NeedsMetrics(l.Element.Value))) { _host.Metrics.Updated += OnMetrics; _metricsOn = true; }
        if (_live.Any(l => LiveValues.NeedsMedia(l.Element.Value))) { _host.Media.Changed += OnMedia; _mediaOn = true; }
        Refresh();
        Schedule();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _clock.Stop();
        if (_metricsOn) _host.Metrics.Updated -= OnMetrics;
        if (_mediaOn) _host.Media.Changed -= OnMedia;
        _metricsOn = _mediaOn = false;
    }

    /// <summary>Weckt genau zur nächsten Sekunde oder Minute, statt ständig nachzusehen.</summary>
    private void Schedule()
    {
        _clock.Stop();
        if (!_running || !_live.Any(l => !LiveValues.NeedsMetrics(l.Element.Value) && !LiveValues.NeedsMedia(l.Element.Value))) return;
        var now = DateTime.Now;
        var step = _live.Any(l => l.Element.Value == "seconds") ? 1000 : 60000;
        _clock.Interval = TimeSpan.FromMilliseconds(step - (now.Second * 1000 + now.Millisecond) % step + 15);
        _clock.Start();
    }

    private void OnMetrics(Metrics m) => _host.Ui(() => { _metrics = m; Refresh(); });
    private void OnMedia() => _host.Ui(Refresh);

    private void Refresh()
    {
        foreach (var (element, block) in _live)
        {
            var value = LiveValues.Read(element.Value, _host, _metrics);
            var text = element.Text.Contains("{0}") ? element.Text.Replace("{0}", value) : element.Text.Length > 0 ? $"{element.Text} {value}" : value;
            if (block.Text != text) block.Text = text;
        }
    }
}

/// <summary>Ein im Builder gebautes Widget auf dem Desktop. Skaliert als Ganzes, damit die Anordnung erhalten bleibt.</summary>
public sealed class CustomWidgetWidget : Widget
{
    private readonly Viewbox _box = new() { Stretch = Stretch.Uniform };
    private CustomWidgetView? _view;
    private bool _running;

    private CustomWidget? Definition => App.CustomWidgets.Find(Option("id"));
    public override string? Title => Definition?.Name;
    public override bool HasPanel => Definition is not { } d || d.Background == BackgroundKind.Glass;
    public override bool HasPanelOption => false;
    public override bool HasGlassOptions => false;
    public override double? Aspect => Definition is { } d ? d.Width / d.Height : null;
    public override GlassSettings? PreferredGlass => Definition?.Material is { Length: > 0 } m && Enum.TryParse<GlassMaterial>(m, out var id) ? GlassMaterials.Create(id) : null;

    protected override void Build() { Children.Add(_box); Render(); }

    private void Render()
    {
        _view?.Stop();
        _view = null;
        if (Definition is not { } widget)
        {
            _box.Child = null;
            if (Children.Count > 1) return;
            var note = Ui.Text("Dieses Widget wurde gelöscht.", 13, "TextDimBrush");
            (note.HorizontalAlignment, note.TextWrapping) = (HorizontalAlignment.Center, TextWrapping.Wrap);
            Children.Add(note);
            return;
        }
        if (Children.Count > 1) Children.RemoveAt(1);
        _view = new CustomWidgetView(App, widget.Clone(newId: false));
        _box.Child = _view;
        if (_running && !Covered) _view.Start();
    }

    public override void Start() { _running = true; App.CustomWidgets.Changed += OnChanged; if (!Covered) _view?.Start(); }
    public override void Stop() { _running = false; App.CustomWidgets.Changed -= OnChanged; _view?.Stop(); }
    protected override void OnCovered(bool covered) { if (!_running) return; if (covered) _view?.Stop(); else _view?.Start(); }
    public override void OnThemeChanged() { if (_view is not null) Render(); }

    private void OnChanged(string id) { if (id == Option("id")) { Render(); Host.ApplyTheme(); } }

    public override IEnumerable<MenuItem> MenuItems() =>
        [Ui.MenuItem("Im Builder bearbeiten …", "\uE70F", () => { if (Definition is { } d) App.OpenBuilder(d); }, enabled: Definition is not null)];

    public override void BuildConfig(Form form)
    {
        form.Group("Eigenes Widget");
        form.Button(Definition?.Name ?? "Gelöscht", "Inhalt, Farben und Aktionen", "Im Builder öffnen", () => { if (Definition is { } d) App.OpenBuilder(d); });
        form.Info("Beim Vergrößern wächst das ganze Widget gleichmäßig mit.");
    }
}
