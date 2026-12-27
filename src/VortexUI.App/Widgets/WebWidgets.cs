using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace VortexUI.App;

/// <summary>Symbole von Webseiten. Abgerufen wird nur die Seite selbst, kein Icon-Dienst eines Dritten.</summary>
public static class WebIcons
{
    private static HttpClient? _http;
    private static string FileFor(string host) => Path.Combine(VortexPaths.Data, "cache", "icons", string.Concat(host.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_')) + ".png");

    public static string? Cached(Uri page) => File.Exists(FileFor(page.Host)) ? FileFor(page.Host) : null;

    public static void Store(Uri page, Stream image)
    {
        try
        {
            var frame = BitmapDecoder.Create(image, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth * f.Format.BitsPerPixel).FirstOrDefault();
            if (frame is null || frame.PixelWidth < 8) return;
            var file = FileFor(page.Host);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(frame) } };
            using var output = File.Create(file);
            encoder.Save(output);
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or COMException or UnauthorizedAccessException or OverflowException) { Log.Info("Seitensymbol: " + ex.Message); }
    }

    public static async Task<string?> GetAsync(Uri page)
    {
        if (Cached(page) is { } known) return known;
        try
        {
            _http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 1_000_000 };
            var bytes = await _http.GetByteArrayAsync(new Uri(page, "/favicon.ico"));
            await Task.Run(() => Store(page, new MemoryStream(bytes)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        return Cached(page);
    }

    /// <summary>Eigenes Bild, sonst Seitensymbol, sonst Anfangsbuchstabe in einer Farbe, die zur Seite gehört.</summary>
    public static FrameworkElement Create(string name, Uri? page, string? own, double size)
    {
        var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.26) };
        var file = own is { Length: > 0 } && File.Exists(own) ? own : page is null ? null : Cached(page);
        if (file is not null && IconService.LoadFile(file, (int)(size * 2)) is { } image)
        {
            var picture = new Image { Source = image, Stretch = own is { Length: > 0 } ? Stretch.UniformToFill : Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            if (size > 26 && own is not { Length: > 0 }) { tile.Res(Border.BackgroundProperty, "CardBrush"); picture.Margin = new Thickness(size * 0.2); }
            else picture.Clip = new RectangleGeometry(new Rect(0, 0, size, size), size * 0.24, size * 0.24);
            tile.Child = picture;
            return tile;
        }
        var theme = VortexHost.Current.Theme;
        var tone = (page?.Host ?? name).Aggregate(17u, (h, c) => h * 31 + c) % 100 / 100.0;
        var color = ThemeService.Mix(theme.Accent, theme.Accent2, tone);
        tile.Background = new LinearGradientBrush(ThemeService.Mix(color, Colors.White, 0.12), ThemeService.Mix(color, Colors.Black, 0.35), 60);
        var letter = Ui.Text(name.Trim().Length > 0 ? name.Trim()[..1].ToUpperInvariant() : "?", size * 0.46, weight: FontWeights.SemiBold);
        (letter.Foreground, letter.HorizontalAlignment) = (Brushes.White, HorizontalAlignment.Center);
        tile.Child = letter;
        return tile;
    }
}

public static class WebPresets
{
    public static readonly IReadOnlyList<(string Name, string Url, string Glyph, string Hint)> All =
    [
        ("YouTube", "https://www.youtube.com", "\uE714", "Videos und Abos auf dem Desktop"),
        ("Twitch", "https://www.twitch.tv", "\uE93E", "Livestreams und Chat"),
        ("Discord Web", "https://discord.com/app", "\uE8BD", "Server und Nachrichten"),
        ("Spotify Web", "https://open.spotify.com", "\uE8D6", "Playlists im Webplayer"),
        ("Google Kalender", "https://calendar.google.com", "\uE787", "Deine Termine"),
        ("tagesschau", "https://www.tagesschau.de", "\uE736", "Nachrichten"),
    ];
}

/// <summary>
/// Eine Webseite auf dem Desktop, dargestellt von Microsoft WebView2 in eigenen, abgeschirmten Prozessen.
/// Ist der Desktop verdeckt, wird die Seite angehalten, außer sie spielt gerade Ton.
/// </summary>
public sealed class WebWidget : Widget
{
    private readonly Grid _stage = new();
    private readonly Border _frame = new();
    private readonly Grid _message = new();
    private readonly TextBlock _title = Ui.Text("", 13, weight: FontWeights.SemiBold);
    private readonly Border _icon = new() { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _refresh = new(DispatcherPriority.Background);
    private readonly DispatcherTimer _sleep = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _sync = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly Border _spark = new() { Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
    private Border _bar = null!;
    private Button _back = null!;
    private WebView2CompositionControl? _view;
    private bool _running, _suspended;
    private int _generation, _pulses;

    private Uri? Page => WebAddress.Parse(Option("url"), out _)?.Uri;
    private string DisplayName => Option("name") is { Length: > 0 } name ? name : Page is { } p ? (p.Host.StartsWith("www.") ? p.Host[4..] : p.Host) : "Website";
    private double Zoom => double.TryParse(Option("zoom", "1"), CultureInfo.InvariantCulture, out var z) ? Math.Clamp(z, 0.25, 3) : 1;

    protected override void Build()
    {
        _back = Ui.Icon("\uE72B", () => { if (_view?.CoreWebView2 is { CanGoBack: true } core) core.GoBack(); }, "Zurück", 12, 28);
        _title.Margin = new Thickness(9, 0, 6, 0);
        var tools = Ui.Row(0, _back, Ui.Icon("\uE80F", GoHome, "Startseite", 12, 28), Ui.Icon("\uE72C", Reload, "Aktualisieren", 12, 28), Ui.Icon("\uE8A7", OpenOutside, "Im Browser öffnen", 12, 28));
        _bar = new Border { Child = Ui.Columns((Ui.Auto, _icon), (Ui.Star, _title), (Ui.Auto, tools)), Height = 38, Padding = new Thickness(13, 0, 7, 0), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Top };
        _frame.Child = _stage;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        Children.Add(_frame);
        Children.Add(_message);
        Children.Add(_bar);
        Children.Add(_spark);
        _sync.Tick += (_, _) => Sync();
        IsKeyboardFocusWithinChanged += (_, _) => Pace();
        MouseEnter += (_, _) => { HoverBar(true); Pace(); };
        MouseLeave += (_, _) => { HoverBar(false); Pace(); };
        SizeChanged += (_, _) => Round();
        Loaded += (_, _) => { App.Video.Changed -= Pace; App.Video.Changed += Pace; };
        Unloaded += (_, _) => App.Video.Changed -= Pace;
        _refresh.Tick += (_, _) => { if (!Covered) Reload(); };
        _sleep.Tick += (_, _) => { _sleep.Stop(); _ = SuspendAsync(); };
        Arrange();
    }

    private void Arrange()
    {
        var always = Flag("bar", true);
        SetRow(_frame, always ? 1 : 0); SetRowSpan(_frame, always ? 1 : 2);
        SetRow(_message, always ? 1 : 0); SetRowSpan(_message, always ? 1 : 2);
        _bar.SetValue(BackgroundProperty, always ? Brushes.Transparent : null);
        if (!always) _bar.Res(Border.BackgroundProperty, "PopupBrush");
        _bar.BeginAnimation(OpacityProperty, null);
        _bar.Opacity = always || Page is null ? 1 : 0;
        _bar.IsHitTestVisible = always;
        Round();
        UpdateHead();
    }

    /// <summary>Benutzte Seiten laufen mit voller Bildrate, Seiten mit Ton flüssig, alle anderen sparsam.</summary>
    private void Pace()
    {
        if (_view is not { CoreWebView2: { } core } view) return;
        var inUse = IsMouseOver || IsKeyboardFocusWithin;
        WebService.SetFrameRate(view, inUse ? 0 : core.IsDocumentPlayingAudio ? 60 : App.Video.IsSaving ? 12 : 24);
        _sync.IsEnabled = !inUse && !Covered;
    }

    /// <summary>
    /// Die gebremste Übernahme kann das letzte Bild nach einer Änderung verschlucken. Ein neues Seitenbild entsteht aber mit
    /// jeder Bildausgabe des Fensters, daher regelmäßig so viele auslösen, dass eines davon sicher übernommen wird.
    /// </summary>
    private void Sync()
    {
        if (_view is not { CoreWebView2: not null } view || Covered) { _sync.Stop(); return; }
        if (_pulses > 0) return;
        _pulses = WebService.GetFrameDivider(view) + 1;
        CompositionTarget.Rendering += Pulse;
    }

    private void Pulse(object? sender, EventArgs e)
    {
        _spark.Opacity = _spark.Opacity == 0 ? 0.004 : 0;
        if (--_pulses <= 0) CompositionTarget.Rendering -= Pulse;
    }
    private void HoverBar(bool on)
    {
        if (Flag("bar", true)) return;
        _bar.IsHitTestVisible = on;
        Anim.To(_bar, OpacityProperty, on ? 1 : 0, 180);
    }

    private void Round()
    {
        var always = Flag("bar", true);
        var radius = Math.Max(0, App.Settings.Current.Theme.CornerRadius - 1.5);
        double w = Math.Max(1, ActualWidth - 3), h = Math.Max(1, ActualHeight - 3 - (always ? 38 : 0));
        _frame.Margin = new Thickness(1.5, always ? 0 : 1.5, 1.5, 1.5);
        // Oben schließt die Seite an die Leiste an, dort bleibt sie eckig.
        Geometry shape = new RectangleGeometry(new Rect(0, always ? -radius : 0, w, h + (always ? radius : 0)), radius, radius);
        shape.Freeze();
        _frame.Clip = shape;
        _bar.CornerRadius = new CornerRadius(radius, radius, 0, 0);
    }

    private void UpdateHead()
    {
        _title.Text = DisplayName;
        _title.ToolTip = Page is { } page ? (page.Scheme == "https" ? "" : "Unverschlüsselt: ") + page.Host : null;
        _icon.Child = WebIcons.Create(DisplayName, Page, Option("icon"), 20);
        _back.IsEnabled = _view?.CoreWebView2?.CanGoBack == true;
    }

    // ---------------------------------------------------------------- Lebenslauf

    public override void Start()
    {
        _running = true;
        if (IsLoaded) Begin(); else Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) { Loaded -= OnLoaded; if (_running) Begin(); }

    public override void Stop()
    {
        _running = false;
        Loaded -= OnLoaded;
        _refresh.Stop();
        _sleep.Stop();
        _sync.Stop();
        CompositionTarget.Rendering -= Pulse;
        _pulses = 0;
        CloseView();
    }

    private void CloseView()
    {
        _generation++;
        if (_view is null) return;
        _stage.Children.Clear();
        _view.Dispose();
        (_view, _suspended) = (null, false);
    }

    private void Begin()
    {
        UpdateHead();
        if (Page is null) { ShowSetup(); return; }
        _ = OpenAsync();
    }

    private async Task OpenAsync()
    {
        CloseView();
        var generation = _generation;
        if (Page is not { } page) return;
        ShowMessage("\uE774", "Seite wird geladen …", null);
        var view = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.White }; // Seiten ohne eigene Farbe rechnen mit Weiß.
        _view = view;
        _stage.BeginAnimation(OpacityProperty, null); // Die Deckkraft des Steuerelements selbst ist gesperrt.
        _stage.Opacity = 0;
        _stage.Children.Add(view);
        try
        {
            var core = await App.Web.PrepareAsync(view, stream: false);
            if (generation != _generation) return;
            core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
            core.Settings.IsBuiltInErrorPageEnabled = false; // Das Widget erklärt Fehler selbst.
            core.IsMuted = Flag("muted", false);
            view.ZoomFactor = Zoom;
            view.ZoomFactorChanged += (_, _) => { if (generation == _generation) SetOption("zoom", view.ZoomFactor.ToString("0.##", CultureInfo.InvariantCulture)); };
            core.HistoryChanged += (_, _) => _back.IsEnabled = core.CanGoBack;
            core.FaviconChanged += async (_, _) => await TakeIconAsync(core);
            core.IsDocumentPlayingAudioChanged += (_, _) => { if (Covered && !core.IsDocumentPlayingAudio) { _sleep.Stop(); _sleep.Start(); } };
            core.NavigationCompleted += (_, e) => { if (generation == _generation) OnNavigated(view, e); };
            core.ProcessFailed += (_, e) => App.Ui(() => { if (generation == _generation) OnFailed(e.ProcessFailedKind); });
            core.IsDocumentPlayingAudioChanged += (_, _) => Pace();
            core.Navigate(page.AbsoluteUri);
            ApplyRefresh();
        }
        catch (Exception ex)
        {
            if (generation != _generation) return;
            Log.Error("Website-Widget", ex);
            ShowMessage("\uE783", ex is InvalidOperationException ? ex.Message : "Die Web-Engine konnte nicht starten.", "Erneut versuchen");
        }
    }

    private void OnNavigated(WebView2CompositionControl view, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.ConnectionAborted) Log.Info($"Website-Widget {Page?.Host}: {e.WebErrorStatus}, HTTP {e.HttpStatusCode}");
        // Abgebrochen wird eine Navigation auch, wenn die Seite selbst sofort weiterleitet.
        if (!e.IsSuccess && e.HttpStatusCode == 0 && e.WebErrorStatus is CoreWebView2WebErrorStatus.OperationCanceled or CoreWebView2WebErrorStatus.ConnectionAborted) return;
        if (!e.IsSuccess && e.HttpStatusCode == 0)
        {
            ShowMessage("\uEB55", e.WebErrorStatus switch
            {
                CoreWebView2WebErrorStatus.HostNameNotResolved => $"{Page?.Host} wurde nicht gefunden. Stimmt die Adresse, und besteht eine Internetverbindung?",
                CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ServerUnreachable => "Die Seite ist nicht erreichbar.",
                CoreWebView2WebErrorStatus.Timeout => "Die Seite antwortet nicht.",
                CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or CoreWebView2WebErrorStatus.CertificateExpired or CoreWebView2WebErrorStatus.CertificateIsInvalid or CoreWebView2WebErrorStatus.CertificateRevoked
                    => "Das Sicherheitszertifikat der Seite ist ungültig. Sie wird deshalb nicht angezeigt.",
                var other => $"Die Seite ließ sich nicht laden ({other}).",
            }, "Erneut versuchen");
            _stage.BeginAnimation(OpacityProperty, null);
            _stage.Opacity = 0;
            return;
        }
        _message.Children.Clear();
        Pace();
        if (_stage.Opacity < 1) Anim.To(_stage, OpacityProperty, 1, 260);
        if (Covered) { _sleep.Stop(); _sleep.Start(); }
    }

    private void OnFailed(CoreWebView2ProcessFailedKind kind)
    {
        Log.Warn($"Website-Widget: {kind}");
        if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited) { CloseView(); ShowMessage("\uE783", "Die Web-Engine wurde beendet.", "Neu laden"); }
        else if (kind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) ShowMessage("\uE783", "Die Seite ist abgestürzt.", "Neu laden");
    }

    private async Task TakeIconAsync(CoreWebView2 core)
    {
        // Nur das Symbol der eingerichteten Seite übernehmen, nicht das einer später besuchten.
        if (Page is not { } page || !Uri.TryCreate(core.Source, UriKind.Absolute, out var now) || Bare(now.Host) != Bare(page.Host)) return;
        static string Bare(string host) => host.StartsWith("www.") ? host[4..] : host;
        try
        {
            using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream is null) return;
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            if (copy.Length < 32) return;
            copy.Position = 0;
            WebIcons.Store(page, copy);
            UpdateHead();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
    }

    protected override void OnCovered(bool covered)
    {
        _sleep.Stop();
        if (covered) { _sync.Stop(); _sleep.Start(); }
        else if (_view is { } view)
        {
            view.Visibility = Visibility.Visible;
            if (_suspended && view.CoreWebView2 is { } core) core.Resume();
            _suspended = false;
            Pace();
        }
    }

    private async Task SuspendAsync()
    {
        if (!Covered || _suspended || _view is not { CoreWebView2: { IsDocumentPlayingAudio: false } core } view) return;
        try
        {
            view.Visibility = Visibility.Hidden;
            _suspended = await core.TrySuspendAsync();
            if (_suspended) Log.Info($"Website-Widget ruht ({Page?.Host}).");
            if (!Covered) OnCovered(false);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { Log.Info("Website-Widget lässt sich nicht anhalten: " + ex.Message); }
    }

    // ---------------------------------------------------------------- Bedienung

    private void Reload() { if (_view?.CoreWebView2 is { } core && _message.Children.Count == 0) core.Reload(); else Begin(); }
    private void GoHome() { if (_view?.CoreWebView2 is { } core && Page is { } page) core.Navigate(page.AbsoluteUri); else Begin(); }

    private void OpenOutside()
    {
        var url = _view?.CoreWebView2?.Source is { } now && now.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? now : Page?.AbsoluteUri;
        if (url is not null) WebService.OpenInBrowser(url);
    }

    private void ApplyRefresh()
    {
        _refresh.Stop();
        if (!int.TryParse(Option("refresh", "0"), out var minutes) || minutes <= 0) return;
        _refresh.Interval = TimeSpan.FromMinutes(minutes);
        _refresh.Start();
    }

    private bool SetUrl(string text, string? name = null)
    {
        if (WebAddress.Parse(text, out var problem) is not { } address) { VxDialog.Info("Adresse nicht möglich", problem); return false; }
        SetOption("url", address.Uri.AbsoluteUri);
        if (name is not null) SetOption("name", name);
        Arrange();
        if (_running) _ = OpenAsync();
        return true;
    }

    private void ShowMessage(string glyph, string text, string? action)
    {
        _message.Children.Clear();
        var line = Ui.Text(text, 13, "TextDimBrush");
        (line.TextWrapping, line.TextAlignment, line.MaxWidth, line.Margin) = (TextWrapping.Wrap, TextAlignment.Center, 380, new Thickness(16, 10, 16, 12));
        var panel = Ui.Column(0, Ui.Glyph(glyph, 28, "TextFaintBrush"), line);
        if (action is not null)
        {
            var buttons = Ui.Row(8, Ui.Button(action, Begin, "AccentButton"), Ui.Button("Im Browser öffnen", OpenOutside));
            buttons.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(buttons);
        }
        panel.VerticalAlignment = VerticalAlignment.Center;
        _message.Children.Add(panel);
    }

    private void ShowSetup()
    {
        CloseView();
        _message.Children.Clear();
        var box = new TextBox { MinWidth = 190 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Adresse der Webseite");
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) SetUrl(box.Text); };
        var go = Ui.Button("Anzeigen", () => SetUrl(box.Text), "AccentButton");
        go.Margin = new Thickness(8, 0, 0, 0);
        var chips = new WrapPanel { Margin = new Thickness(-4, 12, 0, 0) };
        foreach (var (name, url, glyph, _) in WebPresets.All)
        {
            var chip = Ui.Button(Ui.Row(7, Ui.Glyph(glyph, 13), Ui.Text(name, 12.5)), () => SetUrl(url, name), "GhostButton", name);
            chip.Margin = new Thickness(0, 0, 4, 4);
            chips.Children.Add(chip);
        }
        var note = Ui.Text("Die Seite läuft in einem eigenen Profil, getrennt von deinem Browser. Kamera, Mikrofon, Standort und Downloads sind gesperrt.", 12, "TextFaintBrush");
        (note.TextWrapping, note.Margin) = (TextWrapping.Wrap, new Thickness(0, 10, 0, 0));
        var panel = Ui.Column(0, Ui.Text("Welche Seite soll hier erscheinen?", 15, weight: FontWeights.SemiBold), Ui.Columns((Ui.Star, Ui.WithHint(box, "https://")), (Ui.Auto, go)).With(g => g.Margin = new Thickness(0, 10, 0, 0)), chips, note);
        var scroll = Ui.Scroll(panel);
        scroll.Margin = new Thickness(18, 8, 14, 14);
        _message.Children.Add(scroll);
    }

    public override IEnumerable<MenuItem> MenuItems() =>
        [Ui.MenuItem("Aktualisieren", "\uE72C", Reload, enabled: Page is not null), Ui.MenuItem("Im Browser öffnen", "\uE8A7", OpenOutside, enabled: Page is not null)];

    public override void BuildConfig(Form form)
    {
        form.Group("Webseite");
        form.TextBox("Adresse", null, () => Option("url"), v => SetUrl(v), 300);
        form.TextBox("Name", "Leer: Name der Seite", () => Option("name"), v => { SetOption("name", v.Trim()); UpdateHead(); }, 220);
        form.Row("Symbol", "Ohne eigenes Bild erscheint das Symbol der Seite", Ui.Row(8,
            Ui.Button("Standard", () => { SetOption("icon", ""); UpdateHead(); }), Ui.Button("Bild wählen …", () => { if (Form.PickImage(null) is { } file) { SetOption("icon", file); UpdateHead(); } })));
        form.Slider("Zoom", "Auch mit Strg und Mausrad auf der Seite", 0.25, 2, 0.05, () => Zoom, v => { SetOption("zoom", v.ToString("0.##", CultureInfo.InvariantCulture)); if (_view is not null) _view.ZoomFactor = v; }, v => $"{v * 100:0} %");
        form.Choice("Automatisch aktualisieren", "Nur solange der Desktop sichtbar ist", [("0", "Nie"), ("5", "Alle 5 Minuten"), ("15", "Alle 15 Minuten"), ("30", "Alle 30 Minuten"), ("60", "Stündlich")], () => Option("refresh", "0"), v => { SetOption("refresh", v); ApplyRefresh(); });
        FlagRow(form, "Leiste immer zeigen", "Aus: erscheint beim Überfahren mit der Maus", "bar", true, Arrange);
        FlagRow(form, "Ton aus", null, "muted", false, () => { if (_view?.CoreWebView2 is { } core) core.IsMuted = Flag("muted", false); });
        form.Button("Cookies und Anmeldungen", "Gelten für alle Website-Widgets gemeinsam", "Verwalten …", () => App.ShowSettings("services"));
    }
}

/// <summary>Eigene Webadressen als Kacheln oder Liste. Ein Klick öffnet den normalen Browser.</summary>
public sealed class WebLinksWidget : Widget
{
    public sealed class Link { public string Name { get; set; } = ""; public string Url { get; set; } = ""; public string Icon { get; set; } = ""; }

    private readonly Border _body = new();
    private List<Link> _links = [];
    private bool AsList => Option("look", "tiles") == "list";

    protected override void Build()
    {
        try { _links = JsonSerializer.Deserialize<List<Link>>(Option("links", "[]")) ?? []; }
        catch (JsonException ex) { Log.Warn("Web-Schnellzugriffe: " + ex.Message); }
        var scroll = Ui.Scroll(_body);
        scroll.Margin = new Thickness(0, 10, 0, 0);
        Rows(16, (Ui.Auto, Header(AsList ? "\uE735" : "\uE774", Option("title", AsList ? "Lieblingswebseiten" : "Web-Schnellzugriffe"), Ui.Icon("\uE710", Add, "Webseite hinzufügen", 13, 30))), (Ui.Star, scroll));
        AllowDrop = true;
        Background = Brushes.Transparent;
        DragOver += (_, e) => { e.Effects = Dropped(e.Data) is null ? DragDropEffects.None : DragDropEffects.Link; e.Handled = true; };
        Drop += (_, e) => { e.Handled = true; if (Dropped(e.Data) is { } url) Append("", url); };
        Render();
    }

    private static string? Dropped(IDataObject data)
    {
        var text = data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) as string : null;
        return WebAddress.LooksLikeUrl(text) ? text!.Trim().Split('\n')[0].Trim() : null;
    }

    private void Save() { SetOption("links", JsonSerializer.Serialize(_links)); Render(); }

    private void Add()
    {
        if (VxDialog.Prompt("Webseite hinzufügen", "Adresse der Seite. Du kannst einen Link auch aus dem Browser auf das Widget ziehen.", "https://") is { } url) Append("", url);
    }

    private void Append(string name, string url)
    {
        if (WebAddress.Parse(url, out var problem) is not { } address) { VxDialog.Info("Adresse nicht möglich", problem); return; }
        var host = address.Host;
        var link = new Link { Url = address.Uri.AbsoluteUri, Name = name.Length > 0 ? name : char.ToUpper(host[0]) + host[1..] };
        _links.Add(link);
        Save();
        _ = FetchIcon(address.Uri);
    }

    private async Task FetchIcon(Uri page) { if (WebIcons.Cached(page) is null && await WebIcons.GetAsync(page) is not null) Render(); }

    private void Render()
    {
        if (_links.Count == 0)
        {
            var hint = Ui.Text("Noch keine Webseiten. Mit + hinzufügen oder einen Link aus dem Browser hierher ziehen.", 13, "TextFaintBrush");
            hint.TextWrapping = TextWrapping.Wrap;
            _body.Child = hint;
            return;
        }
        Panel panel = AsList ? new StackPanel() : new TilePanel { MinTileWidth = 84, TileHeight = 88 };
        foreach (var link in _links)
        {
            var page = WebAddress.Parse(link.Url, out _)?.Uri;
            var icon = WebIcons.Create(link.Name, page, link.Icon, AsList ? 34 : 40);
            var name = Ui.Text(link.Name, AsList ? 13.5 : 11.5);
            Button button;
            if (AsList)
            {
                var text = Ui.Column(0, name, Ui.Text(page?.Host ?? link.Url, 11.5, "TextFaintBrush"));
                (text.Margin, text.VerticalAlignment) = (new Thickness(12, 0, 8, 0), VerticalAlignment.Center);
                button = Ui.Button(Ui.Columns((Ui.Auto, icon), (Ui.Star, text), (Ui.Auto, Ui.Glyph("\uE8A7", 11, "TextFaintBrush"))), () => WebService.OpenInBrowser(link.Url), "GhostButton", link.Name);
                (button.HorizontalContentAlignment, button.Padding) = (HorizontalAlignment.Stretch, new Thickness(8, 6, 10, 6));
            }
            else
            {
                name.HorizontalAlignment = HorizontalAlignment.Center;
                button = Ui.Button(Ui.Column(7, icon, name), () => WebService.OpenInBrowser(link.Url), "GhostButton", link.Name);
                (button.VerticalContentAlignment, button.Padding) = (VerticalAlignment.Top, new Thickness(4, 10, 4, 4));
            }
            button.ToolTip = link.Url;
            button.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(link, page, button); };
            panel.Children.Add(button);
        }
        _body.Child = panel;
    }

    private void OpenMenu(Link link, Uri? page, FrameworkElement owner)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem("Im Browser öffnen", "\uE8A7", () => WebService.OpenInBrowser(link.Url)));
        menu.Items.Add(Ui.MenuItem("Als Widget anzeigen", "\uE774", () => App.Desktop.AddWidget("web.page", null, new Dictionary<string, string> { ["url"] = link.Url, ["name"] = link.Name, ["icon"] = link.Icon })));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Umbenennen …", "\uE8AC", () => { if (VxDialog.Prompt("Umbenennen", "Name der Webseite", link.Name) is { } name) { link.Name = name; Save(); } }));
        menu.Items.Add(Ui.MenuItem("Eigenes Symbol …", "\uE8B9", () => { if (Form.PickImage(null) is { } file) { link.Icon = file; Save(); } }));
        if (link.Icon.Length > 0) menu.Items.Add(Ui.MenuItem("Symbol der Seite verwenden", "\uE72C", () => { link.Icon = ""; Save(); }));
        var index = _links.IndexOf(link);
        menu.Items.Add(Ui.MenuItem("Nach vorn", "\uE70E", () => { (_links[index - 1], _links[index]) = (_links[index], _links[index - 1]); Save(); }, enabled: index > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Entfernen", "\uE74D", () => { _links.Remove(link); Save(); }));
        Ui.OpenMenu(menu, owner);
    }

    public override void OnThemeChanged() { if (IsLoaded) Render(); }

    public override void BuildConfig(Form form)
    {
        form.Group("Webseiten");
        form.Segments("Darstellung", null, [("tiles", "Kacheln"), ("list", "Liste")], () => Option("look", "tiles"), v => { SetOption("look", v); Render(); });
        form.TextBox("Überschrift", null, () => Option("title", AsList ? "Lieblingswebseiten" : "Web-Schnellzugriffe"), v => { SetOption("title", v); Children.RemoveAt(0); Children.Insert(0, Header("\uE774", v, Ui.Icon("\uE710", Add, "Webseite hinzufügen", 13, 30))); });
        form.Info("Beim Hinzufügen ruft VortexUI einmal das Symbol von der Seite selbst ab.");
    }
}
