using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>Ein laufendes Hintergrundvideo. Mehrere Monitore mit demselben Video teilen sich einen Decoder.</summary>
public sealed class VideoPlayback
{
    private readonly VideoService _service;
    private readonly DispatcherTimer _still = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private bool _playing;

    public string Path { get; }
    public MediaPlayer Player { get; } = new() { ScrubbingEnabled = true };
    /// <summary>Wer das Video zeigt und ob er gerade verdeckt ist.</summary>
    public Dictionary<object, bool> Users { get; } = [];
    public string? Error { get; private set; }
    public bool IsOpen { get; private set; }
    public bool IsPlaying => _playing;
    public Size NaturalSize => new(Math.Max(1, Player.NaturalVideoWidth), Math.Max(1, Player.NaturalVideoHeight));

    public event Action? Changed;

    public VideoPlayback(VideoService service, string path)
    {
        (_service, Path) = (service, path);
        Player.MediaOpened += (_, _) =>
        {
            if (!Player.HasVideo) { Fail("Die Datei enthält keine Bildspur, die Windows abspielen kann. Oft fehlt der passende Codec, zum Beispiel für HEVC."); return; }
            IsOpen = true;
            Log.Info($"Video geöffnet: {Player.NaturalVideoWidth}×{Player.NaturalVideoHeight}");
            _still.Start();
            Changed?.Invoke();
            _service.Update();
        };
        Player.MediaEnded += (_, _) =>
        {
            if (!_service.Config.Loop) { _playing = false; Player.Pause(); return; }
            Player.Position = TimeSpan.Zero;
            if (_playing) Player.Play();
        };
        Player.MediaFailed += (_, e) => Fail(Explain(e.ErrorException));
        _still.Tick += (_, _) => { _still.Stop(); CaptureStill(); };
        Player.IsMuted = true;
        Player.Open(new Uri(path));
        Player.Play(); // Öffnen allein liefert noch kein Bild.
        _playing = true;
    }

    private void Fail(string message)
    {
        Error = message;
        Log.Warn($"Video {System.IO.Path.GetFileName(Path)}: {message}");
        Changed?.Invoke();
        _service.ReportFailure(this);
    }

    private static string Explain(Exception? ex) => unchecked((uint)(ex?.HResult ?? 0)) switch
    {
        0xC00D11B1 or 0xC00D109B or 0xC00D10B3 or 0x8898050C => "Windows kann dieses Videoformat nicht abspielen. Am zuverlässigsten ist MP4 mit H.264.",
        0xC00D1197 or 0x80070002 => "Die Datei wurde nicht gefunden oder ist beschädigt.",
        0x80131500 or 0x80131509 => "Die Windows-Medienwiedergabe fehlt auf diesem PC. Auf Windows N muss das „Media Feature Pack“ installiert sein.",
        _ => "Windows konnte die Datei nicht abspielen" + (ex is null ? "." : $" (Fehler 0x{ex.HResult:X8})."),
    };

    /// <summary>Hält ein Bild fest. RenderTargetBitmap liest dafür einmalig das aktuelle Videobild aus.</summary>
    private void CaptureStill()
    {
        if (!IsOpen || Player.Position == TimeSpan.Zero && Error is not null) return;
        var size = NaturalSize;
        var scale = Math.Min(1, 2560 / size.Width);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawVideo(Player, new Rect(0, 0, size.Width * scale, size.Height * scale));
        var bitmap = new RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var image = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
        var copy = BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Bgr32, null, Copy(image), image.PixelWidth * 4);
        copy.Freeze();
        _service.StillReady(Path, copy);
    }

    private static byte[] Copy(BitmapSource image)
    {
        var data = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(data, image.PixelWidth * 4, 0);
        return data;
    }

    public void SetPlaying(bool on)
    {
        if (_playing == on || !IsOpen) return;
        _playing = on;
        if (on) Player.Play(); else Player.Pause();
        Changed?.Invoke();
    }

    public void Close() { _still.Stop(); Player.Close(); IsOpen = false; }
}

/// <summary>Verwaltet Hintergrundvideos und entscheidet zentral, wann sie ruhen: Vollbild, verdeckt, hohe Last, Akku, Sperrbildschirm.</summary>
public sealed class VideoService
{
    private readonly VortexHost _host;
    private readonly Dictionary<string, VideoPlayback> _videos = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<double> _load = new();
    private bool _fullscreen, _overloaded, _locked, _measuring;
    private long _overloadedSince;
    private int _streams;

    public VideoSettings Config => _host.Settings.Current.Desktop.Video;
    /// <summary>Grund, aus dem gerade alle Videos ruhen, oder null.</summary>
    public string? Blocked { get; private set; }
    public string? LastError { get; private set; }
    public bool IsShowing => _videos.Count + _streams > 0;
    /// <summary>Stufe „Sparsam“: Jede Änderung auf dem Desktop kostet bei laufendem Video deutlich mehr, daher laufen auch Webseiten langsamer.</summary>
    public bool IsSaving => IsShowing && Config.Quality == VideoQuality.Saver;
    /// <summary>Zusätzlich zu lokalen Dateien laufende Web-Videos beachten.</summary>
    public event Action? Changed;

    public VideoService(VortexHost host)
    {
        _host = host;
        SystemEvents.SessionSwitch += (_, e) => host.Ui(() =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock) _locked = true;
            else if (e.Reason is SessionSwitchReason.SessionUnlock) _locked = false;
            Update();
        });
        SystemEvents.PowerModeChanged += (_, _) => host.Ui(Update);
    }

    public VideoPlayback Acquire(string path, object user)
    {
        if (!_videos.TryGetValue(path, out var video)) { LastError = null; _videos[path] = video = new VideoPlayback(this, path); }
        video.Users[user] = false;
        Update();
        return video;
    }

    public void Release(VideoPlayback video, object user)
    {
        video.Users.Remove(user);
        if (video.Users.Count > 0) { Update(); return; }
        _videos.Remove(video.Path);
        video.Close();
        Update();
    }

    public void SetCovered(object user, bool covered)
    {
        foreach (var video in _videos.Values) if (video.Users.ContainsKey(user)) video.Users[user] = covered;
        Update();
    }

    public void AddStream(int change) { _streams += change; Update(); }
    public void SetFullscreen(bool on) { if (_fullscreen == on) return; _fullscreen = on; Update(); }

    /// <summary>Bewertet alle Pausengründe neu und überträgt Lautstärke und Zustand auf die Player.</summary>
    public void Update()
    {
        Measure(Config.PauseOnLoad && _videos.Count + _streams > 0);
        if (!Config.PauseOnLoad) _overloaded = false;
        var battery = Config.PauseOnBattery && BatteryState.Read() is { Present: true, OnAc: false };
        Blocked = _locked ? "PC gesperrt" : _fullscreen && Config.PauseFullscreen ? "Vollbildprogramm aktiv" : battery ? "Akkubetrieb" : _overloaded ? "Hohe Systemlast" : null;
        var sound = true;
        foreach (var video in _videos.Values)
        {
            // Zwei Tonspuren gleichzeitig wären nur Lärm, deshalb klingt höchstens das erste Video.
            video.Player.IsMuted = Config.Muted || !sound;
            video.Player.Volume = Config.Volume;
            if (video.IsOpen) sound = false;
            video.SetPlaying(Blocked is null && !video.Users.Values.All(covered => covered));
        }
        Changed?.Invoke();
    }

    private void Measure(bool on)
    {
        if (_measuring == on) return;
        _measuring = on;
        _load.Clear();
        if (on) _host.Metrics.Updated += OnMetrics; else _host.Metrics.Updated -= OnMetrics;
    }

    private void OnMetrics(Metrics m) => _host.Ui(() =>
    {
        _load.Enqueue(Math.Max(m.Cpu, m.Gpu ?? 0));
        while (_load.Count > 4) _load.Dequeue();
        if (_load.Count < 4) return;
        var average = _load.Average();
        // Die Pause senkt selbst die Last. Ohne Mindestdauer und Abstand zur Grenze würde das Video ständig an- und ausgehen.
        if (!_overloaded && average > Config.LoadLimit) (_overloaded, _overloadedSince) = (true, Environment.TickCount64);
        else if (_overloaded && average < Config.LoadLimit - 15 && Environment.TickCount64 - _overloadedSince > 20_000) _overloaded = false;
        else return;
        Log.Info($"Systemlast {average:0} %: Videohintergrund {(_overloaded ? "pausiert" : "läuft weiter")}.");
        Update();
    });

    public void StillReady(string path, BitmapSource image) => _host.Wallpaper.SetStill(path, image);

    public void ReportFailure(VideoPlayback video) => Report($"Videohintergrund: {video.Error}");

    public void Report(string message)
    {
        LastError = message;
        _host.Desktop.ShowToast(message, 6);
        Changed?.Invoke();
    }
}