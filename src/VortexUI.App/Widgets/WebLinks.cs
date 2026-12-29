using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media.Imaging;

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
        tile.Background = Paint.Linear(ThemeService.Mix(color, Colors.White, 0.12), ThemeService.Mix(color, Colors.Black, 0.35), 60);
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
        this.AllowDrop = true;
        Background = Brushes.Transparent;
        this.DragOver += (_, e) => { e.Effects = Dropped(e.Data) is null ? DragDropEffects.None : DragDropEffects.Link; e.Handled = true; };
        this.Drop += (_, e) => { e.Handled = true; if (Dropped(e.Data) is { } url) Append("", url); };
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
