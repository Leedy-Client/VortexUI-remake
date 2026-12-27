using System.Globalization;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace VortexUI.App;

/// <summary>
/// Hintergrundvideo aus dem Netz. Direkte Videodateien spielt ein HTML-Player ab, YouTube ausschließlich der offizielle
/// eingebettete Player. Dessen Regeln verbieten, ihn zu verdecken oder zu verändern: Er bekommt deshalb eine eigene Fläche
/// ohne Widgets, Bildkorrektur und Abdunkelung.
/// </summary>
public sealed class StreamLayer : Grid
{
    private readonly VortexHost _host;
    private readonly WebView2CompositionControl _view = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 7, 4, 15) };
    private bool _ready, _covered, _closed, _captured;

    public WallpaperSource Source { get; }
    public bool IsYouTube => Source.Address!.Kind == WebKind.YouTube;
    public string? Error { get; private set; }

    public StreamLayer(VortexHost host, WallpaperSource source)
    {
        (_host, Source) = (host, source);
        IsHitTestVisible = IsYouTube; // Bedienelemente des YouTube-Players müssen erreichbar bleiben.
        Children.Add(_view);
        Opacity = 0;
        host.Video.AddStream(1);
        host.Video.Changed += Send;
        Loaded += (_, _) => _ = StartAsync();
    }

    private async Task StartAsync()
    {
        if (_ready || _closed || _view.CoreWebView2 is not null) return;
        try
        {
            var core = await _host.Web.PrepareAsync(_view, stream: true);
            if (_closed) return;
            core.SetVirtualHostNameToFolderMapping(WebService.LocalHost, Path.Combine(AppFiles.Assets, "Web"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += (_, e) => { Log.Warn("Web-Video: " + e.ProcessFailedKind); if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) { _ready = false; core.Reload(); } };
            // Gleiches Protokoll wie das Video, sonst blockiert die Engine http-Videos als gemischte Inhalte.
            core.Navigate($"{(IsYouTube ? "https" : Source.Address!.Uri.Scheme)}://{WebService.LocalHost}/stream.html");
        }
        catch (Exception ex) { Fail(ex is InvalidOperationException ? ex.Message : "Die Web-Engine konnte nicht starten. " + ex.Message); }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var from) || from.Host != WebService.LocalHost) return;
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var detail = doc.RootElement.GetProperty("detail").GetString() ?? "";
        switch (doc.RootElement.GetProperty("event").GetString())
        {
            case "loaded": _ready = true; Send(); break;
            case "ready": Reveal(); break;
            case "playing": Reveal(); if (!IsYouTube && !_captured) { _captured = true; _ = CaptureAsync(); } break;
            case "blocked": Log.Warn("Web-Video: " + detail); break;
            case "error": Fail(Explain(detail)); break;
        }
    }

    private static string Explain(string code) => code switch
    {
        "2" => "YouTube kennt diese Video-ID nicht. Bitte den Link prüfen.",
        "5" => "YouTube konnte das Video im eingebetteten Player nicht abspielen.",
        "100" => "Das YouTube-Video wurde gelöscht oder ist privat.",
        "101" or "150" => "Der Rechteinhaber erlaubt die Wiedergabe dieses Videos nur direkt auf YouTube. Bitte ein anderes Video wählen.",
        "153" => "YouTube hat die Einbettung abgelehnt (Fehler 153).",
        "offline" => "YouTube ist nicht erreichbar. Bitte die Internetverbindung prüfen.",
        "media2" => "Die Verbindung zum Videoserver ist abgebrochen.",
        "media3" => "Das Video ist beschädigt oder benutzt einen Codec, den die Web-Engine nicht abspielt.",
        "media4" => "Unter der Adresse liegt kein abspielbares Video, oder der Server verweigert den Zugriff. Unterstützt werden MP4 und WebM.",
        _ => $"Der Player meldet Fehler {code}.",
    };

    private void Fail(string message)
    {
        Error = message;
        Log.Warn($"Web-Video ({Source.Address!.Host}): {message}");
        Anim.To(this, OpacityProperty, 0, 200);
        _host.Video.Report("Videohintergrund: " + message);
    }

    private void Reveal() { Error = null; WebService.SetFrameRate(_view, _host.Settings.Current.Desktop.Video.Quality == VideoQuality.Best ? 60 : 30); if (Opacity == 0) Anim.To(this, OpacityProperty, 1, 500); }

    public void SetCovered(bool covered) { if (_covered == covered) return; _covered = covered; Send(); }
    public void Apply() => Send();

    private void Send()
    {
        if (!_ready || _closed || _view.CoreWebView2 is not { } core) return;
        var d = _host.Settings.Current.Desktop;
        var a = d.Adjust;
        FormattableString filter = $"brightness({1 + a.Brightness * 0.8:0.###}) contrast({1 + a.Contrast:0.###}) saturate({1 + a.Saturation:0.###}) sepia({Math.Max(0, a.Warmth) * 0.4:0.###}) blur({a.Blur * 40:0.#}px)";
        FormattableString position = $"{a.FocusX * 100:0}% {a.FocusY * 100:0}%";
        core.PostWebMessageAsJson(JsonSerializer.Serialize(new
        {
            kind = IsYouTube ? "youtube" : "video", source = IsYouTube ? Source.Address!.VideoId : Source.Address!.Uri.AbsoluteUri,
            muted = d.Video.Muted, volume = d.Video.Volume, loop = d.Video.Loop, paused = _covered || _host.Video.Blocked is not null,
            fit = d.Fit switch { WallpaperFit.Fit => "contain", WallpaperFit.Stretch => "fill", WallpaperFit.Center => "none", _ => "cover" },
            position = position.ToString(CultureInfo.InvariantCulture), zoom = a.Zoom, filter = a.ChangesColor || a.Blur > 0 ? filter.ToString(CultureInfo.InvariantCulture) : "none",
        }));
    }

    /// <summary>Ein Standbild für Glas und Farbanalyse. Nur bei direkten Videodateien, nie bei YouTube.</summary>
    private async Task CaptureAsync()
    {
        try
        {
            await Task.Delay(1200);
            if (_closed || _view.CoreWebView2 is not { } core) return;
            using var stream = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            stream.Position = 0;
            // Ein BitmapFrame bleibt auch eingefroren an seinen Thread gebunden. Gespeichert wird im Hintergrund, daher eine reine Pixelkopie.
            var frame = new FormatConvertedBitmap(BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgr32, null, 0);
            var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            _host.Wallpaper.SetStill(Source.Path, Pixels.ToBitmap(pixels, frame.PixelWidth, frame.PixelHeight));
        }
        catch (Exception ex) { Log.Warn("Standbild des Web-Videos: " + ex.Message); }
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _host.Video.Changed -= Send;
        _host.Video.AddStream(-1);
        Children.Clear();
        _view.Dispose();
    }
}