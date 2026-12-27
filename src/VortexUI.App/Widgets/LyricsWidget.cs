using System.Globalization;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using MediaState = VortexUI.Platform.MediaState;

namespace VortexUI.App;

/// <summary>
/// Synchronisierte Liedtexte. Statt laufend nach der Zeit zu fragen, wartet ein Wecker genau bis zur nächsten Zeile.
/// Ohne echte Zeitstempel zeigt das Widget keinen Text, sondern sagt, warum.
/// </summary>
public sealed class LyricsWidget : Widget
{
    private readonly Border _backdrop = new() { IsHitTestVisible = false, ClipToBounds = true, Visibility = Visibility.Collapsed };
    private readonly Border _cover = new() { Width = 46, Height = 46, CornerRadius = new CornerRadius(9) };
    private readonly TextBlock _title = Ui.Text("", 15, weight: FontWeights.SemiBold, display: true);
    private readonly TextBlock _artist = Ui.Text("", 12.5, "TextDimBrush");
    private readonly Grid _view = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly StackPanel _lines = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly TranslateTransform _scroll = new();
    private readonly StackPanel _state = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly DispatcherTimer _next = new(DispatcherPriority.Render);
    private Grid _header = null!;
    private SyncedLyrics? _lyrics;
    private byte[]? _shownCover;
    /// <summary>Angezeigte Zeile, -1 vor der ersten, null solange noch nichts angeordnet ist.</summary>
    private int? _current;
    private bool _running;

    private string Design => Option("design", "flow");
    private double TextSize => double.TryParse(Option("size", "21"), CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 12, 60) : 21;
    private double OffsetSeconds => double.TryParse(Option("offset", "0"), CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, -10, 10) : 0;
    // Der Zeilenwechsel beginnt etwas früher, damit die Bewegung mit dem Einsatz endet und nicht erst anfängt.
    private TimeSpan Position(MediaState state) => state.CurrentPosition + TimeSpan.FromSeconds(OffsetSeconds + (Anim.Enabled ? 0.18 : 0));

    protected override void Build()
    {
        _lines.RenderTransform = _scroll;
        // Auf einem Canvas darf der Text höher sein als das Widget, ohne beim Layout beschnitten zu werden.
        _view.Children.Add(new Canvas { Children = { _lines } });
        _view.SizeChanged += (_, e) => { _lines.Width = e.NewSize.Width; _lines.UpdateLayout(); if (_running) Sync(animate: false); };
        _view.Children.Add(_state);
        var names = Ui.Column(0, _title, _artist);
        names.VerticalAlignment = VerticalAlignment.Center;
        names.Margin = new Thickness(12, 0, 0, 0);
        _cover.Res(Border.BackgroundProperty, "CardBrush");
        _header = Ui.Columns((Ui.Auto, _cover), (Ui.Star, names));
        _header.Margin = new Thickness(0, 0, 0, 10);
        var content = new Grid { Margin = new Thickness(18, 16, 18, 14) };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition());
        content.Children.Add(_header);
        content.Children.Add(_view.At(1));
        Children.Add(_backdrop);
        Children.Add(content);
        SizeChanged += (_, _) => Arrange();
        _next.Tick += (_, _) => Sync(animate: true);
    }

    public override void Start()
    {
        _running = true;
        App.Lyrics.Acquire();
        App.Lyrics.Changed += OnLyrics;
        App.Media.Changed += OnMedia;
        Refresh();
    }

    public override void Stop()
    {
        _running = false;
        App.Media.Changed -= OnMedia;
        App.Lyrics.Changed -= OnLyrics;
        App.Lyrics.Release();
        _next.Stop();
    }

    protected override void OnCovered(bool covered) { if (covered) _next.Stop(); else if (_running) Sync(animate: false); }
    public override void OnThemeChanged() { if (_running) Refresh(); }
    private void OnMedia() => App.Ui(() => { if (_running) { UpdateHeader(); Sync(animate: true); } });
    private void OnLyrics() { if (_running) Refresh(); }

    // ---------------------------------------------------------------- Aufbau

    private void Refresh()
    {
        UpdateHeader();
        Arrange();
        _lyrics = App.Lyrics.Lyrics;
        _lines.Children.Clear();
        _state.Children.Clear();
        _current = null;
        if (_lyrics is null) { _next.Stop(); ShowState(); return; }
        var center = Option("align", Design == "flow" ? "left" : "center") == "center";
        foreach (var line in _lyrics.Lines)
        {
            var text = new TextBlock
            {
                Text = line.Text.Length > 0 ? line.Text : "♪", FontSize = TextSize, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, LineHeight = TextSize * 1.3,
                TextAlignment = center ? TextAlignment.Center : TextAlignment.Left, Padding = new Thickness(2, TextSize * 0.26, 2, TextSize * 0.26), Opacity = 0, Tag = line,
                RenderTransformOrigin = new Point(center ? 0.5 : 0, 0.5), RenderTransform = new ScaleTransform(1, 1),
            }.Res(TextBlock.FontFamilyProperty, "UiFont").Res(TextBlock.ForegroundProperty, "TextBrush");
            text.MouseLeftButtonUp += OnLineClick;
            _lines.Children.Add(text);
        }
        UpdateLayout();
        _lines.Width = _view.ActualWidth;
        _lines.UpdateLayout();
        Sync(animate: false);
    }

    private void OnLineClick(object sender, MouseButtonEventArgs e)
    {
        if (App.Media.State is not { CanSeek: true } || sender is not TextBlock { Tag: LyricLine line } text || text.Opacity < 0.05) return;
        e.Handled = true;
        _ = App.Media.SeekAsync(line.Time - TimeSpan.FromSeconds(OffsetSeconds) is var t && t > TimeSpan.Zero ? t : TimeSpan.Zero);
    }

    private void UpdateHeader()
    {
        var state = App.Media.State;
        _title.Text = state is null ? "Keine Wiedergabe" : state.Title.Length > 0 ? state.Title : "Unbekannter Titel";
        _artist.Text = state is null ? "Starte Musik in einem beliebigen Player" : string.Join("  ·  ", new[] { state.Artist, state.Album.Length > 0 && state.Album != state.Title ? state.Album : "", state.SourceName }.Where(s => s.Length > 0));
        _artist.ToolTip = _artist.Text;
        var cover = state?.Cover;
        if (ReferenceEquals(cover, _shownCover) && cover is not null) return;
        _shownCover = cover;
        if (IconService.FromBytes(cover, 320) is { } image)
        {
            _cover.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            _cover.Child = null;
            // Kleines, weiches Cover als Bühnenlicht. Der Zwischenspeicher sorgt dafür, dass es nur einmal gerechnet wird.
            _backdrop.Child = new Image { Source = image, Stretch = Stretch.UniformToFill, Margin = new Thickness(-60), Effect = new BlurEffect { Radius = 70, RenderingBias = RenderingBias.Performance }, CacheMode = new BitmapCache(0.3) };
        }
        else
        {
            _cover.Res(Border.BackgroundProperty, "CardBrush");
            _cover.Child = Ui.Glyph("\uE8D6", 18, "TextFaintBrush");
            _backdrop.Child = null;
        }
    }

    private void Arrange()
    {
        var compact = Design == "line" || ActualHeight is > 0 and < 150;
        _header.Visibility = !compact && Flag("header", true) ? Visibility.Visible : Visibility.Collapsed;
        _backdrop.Visibility = Design == "stage" && !App.IsSaving ? Visibility.Visible : Visibility.Collapsed;
        _backdrop.Opacity = 0.55;
        var radius = App.Settings.Current.Theme.CornerRadius;
        _backdrop.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)), radius, radius);
        _view.OpacityMask = compact || Design == "focus" ? null : Fade;
    }

    private static readonly LinearGradientBrush Fade = CreateFade();
    private static LinearGradientBrush CreateFade()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, alpha) in new[] { (0.0, 0), (0.14, 255), (0.8, 255), (1.0, 0) }) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)alpha, 0, 0, 0), at));
        brush.Freeze();
        return brush;
    }

    private void ShowState()
    {
        var (glyph, title, text) = App.Lyrics.Status switch
        {
            LyricsStatus.NoPlayer => ("\uE8D6", "Keine Wiedergabe", "Sobald ein Player läuft, erscheinen hier die Liedtexte."),
            LyricsStatus.Searching => ("\uE721", "Suche Liedtext …", ""),
            LyricsStatus.PlainOnly => ("\uE8D2", "Kein synchronisierter Text", "Es gibt nur einen Text ohne Zeitangaben."),
            LyricsStatus.Instrumental => ("\uE8D6", "Instrumental", "Dieser Titel hat keinen Gesang."),
            LyricsStatus.OnlineOff => ("\uE8D2", "Kein Liedtext auf diesem PC", "Passende .lrc-Dateien findet das Widget im Lyrics-Ordner."),
            LyricsStatus.NoPosition => ("\uE8D2", "Player meldet keine Position", "Ohne sie lässt sich kein Text synchron anzeigen."),
            LyricsStatus.Offline => ("\uEB55", "Textdatenbank nicht erreichbar", "Beim nächsten Titel wird es erneut versucht."),
            _ => ("\uE8D2", "Kein synchronisierter Text gefunden", ""),
        };
        var small = ActualHeight is > 0 and < 190;
        // In der schmalen Zeile stehen Hinweis und Knopf nebeneinander.
        var flat = ActualHeight is > 0 and < 120;
        _state.Orientation = flat ? Orientation.Horizontal : Orientation.Vertical;
        var heading = Ui.Text(title, small ? 13.5 : 15, "TextDimBrush", FontWeights.SemiBold);
        (heading.HorizontalAlignment, heading.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        if (!small) _state.Children.Add(Ui.Glyph(glyph, 26, "TextFaintBrush"));
        heading.Margin = new Thickness(0, small ? 0 : 10, 0, 2);
        _state.Children.Add(heading);
        if (text.Length > 0 && !small)
        {
            var line = Ui.Text(text, 12.5, "TextFaintBrush");
            (line.TextWrapping, line.TextAlignment, line.MaxWidth) = (TextWrapping.Wrap, TextAlignment.Center, 330);
            _state.Children.Add(line);
        }
        if (App.Lyrics.Status == LyricsStatus.OnlineOff)
        {
            var allow = Ui.Button("Online suchen …", () => App.Lyrics.AskForOnline());
            (allow.HorizontalAlignment, allow.Margin) = (HorizontalAlignment.Center, flat ? new Thickness(14, 0, 0, 0) : new Thickness(0, 10, 0, 0));
            _state.Children.Add(allow);
        }
    }

    // ---------------------------------------------------------------- Synchronisierung

    /// <summary>Springt zur Zeile der gemeldeten Position und stellt den Wecker auf die nächste.</summary>
    private void Sync(bool animate)
    {
        _next.Stop();
        if (_lyrics is null || App.Media.State is not { } state) return;
        var position = Position(state);
        MoveTo(_lyrics.IndexAt(position), animate);
        if (!state.IsPlaying || Covered || _lyrics.UntilNext(position) is not { } wait) return;
        _next.Interval = wait < TimeSpan.FromMilliseconds(8) ? TimeSpan.FromMilliseconds(8) : wait + TimeSpan.FromMilliseconds(2);
        _next.Start();
    }

    private void MoveTo(int index, bool animate)
    {
        if (_lyrics is null || _lines.Children.Count == 0 || _view.ActualHeight <= 0) return;
        if (index == _current && animate) return;
        var jump = !animate || _current is not { } before || Math.Abs(index - before) > 6;
        _current = index;
        var design = Design;
        var compact = design == "line" || ActualHeight < 150;
        var reach = compact ? 0 : design == "focus" ? 1 : 14;
        var focus = Math.Clamp(index, 0, _lines.Children.Count - 1);
        var anchor = (FrameworkElement)_lines.Children[focus];
        var y = anchor.TranslatePoint(new Point(0, anchor.ActualHeight / 2), _lines).Y;
        var target = _view.ActualHeight * (compact || design == "focus" ? 0.5 : 0.42) - y;
        if (jump) { _scroll.BeginAnimation(TranslateTransform.YProperty, null); _scroll.Y = target; }
        else Anim.To(_scroll, TranslateTransform.YProperty, target, 560);
        var color = Highlight();
        for (var i = 0; i < _lines.Children.Count; i++)
        {
            var line = (TextBlock)_lines.Children[i];
            var distance = i - index;
            // Vor der ersten Zeile ist noch keine aktiv: Sie erscheint nur als kommende.
            var opacity = distance == 0 ? 1 : Math.Abs(distance) > reach && !(index < 0 && i == 0) ? 0 : distance < 0 ? Math.Max(0.14, 0.36 + distance * 0.05) : Math.Max(0.2, 0.66 - distance * 0.07);
            if (jump) { line.BeginAnimation(OpacityProperty, null); line.Opacity = opacity; }
            else if (Math.Abs(distance) <= reach + 2) Anim.To(line, OpacityProperty, opacity, 420);
            var scale = (ScaleTransform)line.RenderTransform;
            var grow = distance == 0 && !compact ? design == "focus" ? 1.12 : 1.05 : 1;
            if (Math.Abs(scale.ScaleX - grow) > 0.001 || jump)
            {
                if (jump) { scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); scale.ScaleX = scale.ScaleY = grow; }
                else { Anim.To(scale, ScaleTransform.ScaleXProperty, grow, 420); Anim.To(scale, ScaleTransform.ScaleYProperty, grow, 420); }
            }
            if (distance == 0 && color is not null) line.Foreground = color;
            else if (line.ReadLocalValue(TextBlock.ForegroundProperty) is SolidColorBrush) line.Res(TextBlock.ForegroundProperty, "TextBrush");
        }
    }

    private Brush? Highlight() => Option("color", "") switch
    {
        "" => null,
        "accent" => this.Brush("AccentBrightBrush"),
        var hex => ThemeService.Solid(ThemeService.Parse(hex, Colors.White)),
    };

    // ---------------------------------------------------------------- Optionen

    public override void BuildConfig(Form form)
    {
        form.Group("Lyrics");
        void Option_(string key, string value) { SetOption(key, value); Refresh(); }
        form.Segments("Design", null, [("flow", "Fließend"), ("focus", "Fokus"), ("stage", "Bühne"), ("line", "Eine Zeile")], () => Design, v => Option_("design", v));
        form.Slider("Schriftgröße", null, 12, 60, 1, () => TextSize, v => Option_("size", v.ToString("0", CultureInfo.InvariantCulture)), v => $"{v:0} px");
        form.Segments("Ausrichtung", null, [("left", "Links"), ("center", "Mitte")], () => Option("align", Design == "flow" ? "left" : "center"), v => Option_("align", v));
        form.Segments("Aktuelle Zeile", null, [("", "Textfarbe"), ("accent", "Akzentfarbe"), ("#FFFFFF", "Eigene Farbe")], () => Option("color") is "" or "accent" ? Option("color") : "#FFFFFF", v => { if (v != "#FFFFFF" || Option("color") is "" or "accent") Option_("color", v); });
        form.Color("Eigene Farbe", null, () => Option("color") is ['#', ..] own ? own : "#FFFFFF", v => Option_("color", v));
        FlagRow(form, "Cover und Titel anzeigen", null, "header", true, Refresh);
        form.Slider("Versatz", "Nach rechts, wenn der Text zu spät kommt", -5, 5, 0.1, () => OffsetSeconds, v => { SetOption("offset", v.ToString("0.0", CultureInfo.InvariantCulture)); Sync(animate: true); }, v => $"{v:+0.0;-0.0;0} s");
        form.Button("Textquellen", "Eigene Dateien und Online-Suche", "Einstellen …", () => App.ShowSettings("services"));
    }

    public override IEnumerable<MenuItem> MenuItems() => [Ui.MenuItem("Liedtext neu suchen", "\uE72C", App.Lyrics.Retry)];
}
