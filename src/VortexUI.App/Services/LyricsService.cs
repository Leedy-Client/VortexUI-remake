using System.Net;
using System.Net.Http;
using System.Windows.Threading;

namespace VortexUI.App;

public enum LyricsStatus { NoPlayer, Searching, Synced, PlainOnly, Instrumental, NotFound, OnlineOff, Offline, NoPosition }

/// <summary>
/// Findet zeitgestempelte Liedtexte zum laufenden Titel: zuerst eigene .lrc-Dateien, dann der Zwischenspeicher,
/// zuletzt (nur nach Zustimmung) die offene Datenbank lrclib.net. Gesucht wird einmal je Titelwechsel.
/// </summary>
public sealed class LyricsService
{
    private readonly VortexHost _host;
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly Dictionary<string, (LyricsStatus Status, SyncedLyrics? Lyrics)> _known = [];
    private HttpClient? _http;
    private TrackKey? _track;
    private int _users, _request;

    public LyricsStatus Status { get; private set; } = LyricsStatus.NoPlayer;
    /// <summary>Nur gesetzt, wenn echte Zeitstempel vorliegen.</summary>
    public SyncedLyrics? Lyrics { get; private set; }
    public event Action? Changed;

    public LyricsService(VortexHost host)
    {
        _host = host;
        _settle.Tick += (_, _) => { _settle.Stop(); _ = LookUpAsync(); };
    }

    public void Acquire() { if (++_users == 1) { _host.Media.Changed += OnMedia; OnMediaUi(); } }
    public void Release() { if (--_users == 0) { _host.Media.Changed -= OnMedia; _settle.Stop(); } }

    private void OnMedia() => _host.Ui(OnMediaUi);

    private void OnMediaUi()
    {
        var state = _host.Media.State;
        var track = state is null ? null : new TrackKey(state.Title, state.Artist, state.Album, TimeSpan.FromSeconds(Math.Round(state.Duration.TotalSeconds)));
        if (track == _track) return;
        _track = track;
        _request++;
        _settle.Stop();
        if (track is null || !track.IsUsable) { Set(track is null ? LyricsStatus.NoPlayer : LyricsStatus.NotFound, null); return; }
        // Ohne gemeldete Position ließe sich kein Text synchron zeigen.
        if (track.Duration <= TimeSpan.Zero) { Set(LyricsStatus.NoPosition, null); return; }
        if (_known.TryGetValue(track.CacheName, out var known)) { Set(known.Status, known.Lyrics); return; }
        Set(LyricsStatus.Searching, null);
        _settle.Start(); // Beim schnellen Durchschalten wird nicht jeder Titel abgefragt.
    }

    /// <summary>Sucht erneut, zum Beispiel nach geänderten Einstellungen.</summary>
    public void Retry() { _known.Clear(); _track = null; if (_users > 0) OnMediaUi(); }

    private void Set(LyricsStatus status, SyncedLyrics? lyrics) { (Status, Lyrics) = (status, lyrics); Changed?.Invoke(); }

    private async Task LookUpAsync()
    {
        if (_track is not { } track) return;
        var request = _request;
        var settings = _host.Settings.Current.Lyrics;
        var folder = settings.Folder.Length > 0 ? settings.Folder : VortexPaths.Lyrics;
        var online = settings.Online;
        (LyricsStatus Status, SyncedLyrics? Lyrics) result;
        var keep = true;
        try
        {
            result = await Task.Run(async () =>
            {
                if (FromFolder(folder, track) is { } own) return (LyricsStatus.Synced, own);
                if (FromCache(track) is { } cached) return (LyricsStatus.Synced, cached);
                return online ? await FromLrcLibAsync(track) : (LyricsStatus.OnlineOff, (SyncedLyrics?)null);
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Warn("Lyrics: " + ex.Message);
            (result, keep) = ((LyricsStatus.Offline, null), false);
        }
        catch (Exception ex) { Log.Error("Lyrics", ex); (result, keep) = ((LyricsStatus.NotFound, null), false); }
        if (keep && result.Status != LyricsStatus.OnlineOff) _known[track.CacheName] = result;
        if (request == _request) Set(result.Status, result.Lyrics);
    }

    private static SyncedLyrics? FromFolder(string folder, TrackKey track)
    {
        if (!Directory.Exists(folder)) return null;
        string title = TrackKey.Normalize(TrackKey.Clean(track.Title)), artist = TrackKey.Normalize(track.Artist);
        if (title.Length == 0) return null;
        SyncedLyrics? byTitle = null;
        foreach (var file in Directory.EnumerateFiles(folder, "*.lrc", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).Take(20_000))
        {
            var name = TrackKey.Normalize(Path.GetFileNameWithoutExtension(file));
            // Auch "03 Interpret - Titel" soll passen, aber kein Titel, der nur zufällig ähnlich beginnt.
            var full = artist.Length > 0 && (name.EndsWith(artist + title, StringComparison.Ordinal) || name.EndsWith(title + artist, StringComparison.Ordinal));
            if (!full && name != title) continue;
            var lyrics = SyncedLyrics.Parse(File.ReadAllText(file), "Eigene Datei");
            if (full && lyrics is not null) return lyrics;
            byTitle ??= lyrics;
        }
        return byTitle;
    }

    private static string CacheFile(TrackKey track) => Path.Combine(VortexPaths.Data, "cache", "lyrics", track.CacheName + ".lrc");

    private static SyncedLyrics? FromCache(TrackKey track)
    {
        var file = CacheFile(track);
        return File.Exists(file) ? SyncedLyrics.Parse(File.ReadAllText(file), "lrclib.net") : null;
    }

    private async Task<(LyricsStatus, SyncedLyrics?)> FromLrcLibAsync(TrackKey track)
    {
        _http ??= new HttpClient(new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30), AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "desktop-lyrics-widget/1.0" } },
        };
        LrcLib.Answer? answer = null;
        using (var response = await _http.GetAsync(LrcLib.GetUri(track)))
        {
            if (response.IsSuccessStatusCode) answer = LrcLib.ParseOne(await response.Content.ReadAsStringAsync());
            else if (response.StatusCode != HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
        }
        if (answer?.Synced is null && answer?.Instrumental != true)
        {
            using var response = await _http.GetAsync(LrcLib.SearchUri(track));
            response.EnsureSuccessStatusCode();
            answer = LrcLib.ParseSearch(await response.Content.ReadAsStringAsync(), track) ?? answer;
        }
        if (SyncedLyrics.Parse(answer?.Synced, "lrclib.net") is { } lyrics)
        {
            var file = CacheFile(track);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, answer!.Synced);
            return (LyricsStatus.Synced, lyrics);
        }
        return (answer is null ? LyricsStatus.NotFound : answer.Instrumental ? LyricsStatus.Instrumental : answer.HasPlain ? LyricsStatus.PlainOnly : LyricsStatus.NotFound, null);
    }

    /// <summary>Fragt vor der ersten Übertragung nach und nennt genau, was gesendet wird.</summary>
    public bool AskForOnline()
    {
        if (!VxDialog.Confirm("Liedtexte online suchen?", $"Zu jedem Titel, der bei sichtbarem Lyrics-Widget läuft, fragt VortexUI die offene Datenbank lrclib.net. Übertragen werden Titel, Interpret, Album und Länge, dazu wie bei jedem Abruf deine IP-Adresse. Gefundene Texte bleiben auf diesem {Os.Machine} gespeichert.\n\nEigene .lrc-Dateien funktionieren auch ohne diese Suche.", "Erlauben")) return false;
        _host.Settings.Update(SettingsSection.None, s => s.Lyrics.Online = true);
        Retry();
        return true;
    }
}
