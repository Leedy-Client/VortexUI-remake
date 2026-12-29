namespace VortexUI.App;

/// <summary>Hintergrundvideos fehlen in der Mac-Fassung noch. Der Dienst sagt das, statt einen leeren Hintergrund zu zeigen.</summary>
public sealed class VideoService(VortexHost host)
{
    public const string Missing = "Video- und Webhintergründe gibt es in der Mac-Fassung noch nicht. Zu sehen ist solange das Bild des Designs.";

    public string? Blocked => null;
    public string? LastError { get; private set; }
    public bool IsShowing => false;
    public event Action? Changed;

    public void SetCovered(object user, bool covered) { }
    public void SetFullscreen(bool on) { }
    public void Update() => Changed?.Invoke();

    public void Report(string message)
    {
        var known = LastError == message;
        LastError = message;
        if (!known) host.Ui(() => host.Desktop.ShowToast(message, 6));
        Changed?.Invoke();
    }
}

public sealed class VideoLayer : Grid
{
    public string Path { get; }
    public Brush? Live => null;
    public event Action? LiveChanged { add { } remove { } }
    public VideoLayer(VortexHost host, MonitorDevice monitor, string path) { Path = path; IsVisible = false; host.Video.Report(VideoService.Missing); }
    public void Apply() { }
    public void Close() { }
}

public sealed class StreamLayer : Grid
{
    public WallpaperSource Source { get; }
    public bool IsYouTube => false;
    public StreamLayer(VortexHost host, WallpaperSource source) { Source = source; IsVisible = false; host.Video.Report(VideoService.Missing); }
    public void SetCovered(bool covered) { }
    public void Apply() { }
    public void Close() { }
}
