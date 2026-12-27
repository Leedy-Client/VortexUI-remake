using VortexUI.Core;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace VortexUI.Platform;

public sealed record MediaState(
    string SourceId, string Title, string Artist, string Album, byte[]? Cover, bool IsPlaying,
    TimeSpan Position, TimeSpan Duration, DateTimeOffset PositionTime,
    bool CanPlayPause, bool CanNext, bool CanPrevious, bool CanSeek,
    bool? Shuffle, bool? Repeat, int SourceCount)
{
    /// <summary>Player melden die Position nur gelegentlich. Dazwischen wird bei laufender Wiedergabe hochgerechnet.</summary>
    public TimeSpan CurrentPosition
    {
        get
        {
            var p = IsPlaying ? Position + (DateTimeOffset.UtcNow - PositionTime) : Position;
            return p < TimeSpan.Zero ? TimeSpan.Zero : p > Duration ? Duration : p;
        }
    }

    public string SourceName
    {
        get
        {
            var id = SourceId.ToLowerInvariant();
            foreach (var (key, name) in Known) if (id.Contains(key)) return name;
            return AppCatalog.FindById(SourceId)?.Name ?? Path.GetFileNameWithoutExtension(SourceId.Split('!')[^1]);
        }
    }

    private static readonly (string, string)[] Known =
    [
        ("spotify", "Spotify"), ("chrome", "Chrome"), ("msedge", "Edge"), ("firefox", "Firefox"), ("308046b0af4a39cb", "Firefox"), ("opera", "Opera"),
        ("brave", "Brave"), ("vivaldi", "Vivaldi"), ("zunemusic", "Medienwiedergabe"), ("applemusic", "Apple Music"), ("itunes", "iTunes"), ("vlc", "VLC"),
        ("deezer", "Deezer"), ("tidal", "TIDAL"), ("amazon", "Amazon Music"), ("foobar", "foobar2000"),
    ];
}

/// <summary>Musiksteuerung über die Windows Global System Media Transport Controls (GSMTC).</summary>
public sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string? _preferredSource;
    private string _coverKey = "";
    private byte[]? _cover;
    private readonly SemaphoreSlim _updateGate = new(1, 1);
    private readonly Lock _selectLock = new();

    /// <summary>Null, wenn kein Player aktiv ist.</summary>
    public MediaState? State { get; private set; }
    public bool Available { get; private set; }

    /// <summary>Kommt aus einem Hintergrundthread.</summary>
    public event Action? Changed;

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            Available = true;
            _manager.SessionsChanged += (_, _) => SelectSession();
            _manager.CurrentSessionChanged += (_, _) => SelectSession();
            SelectSession();
        }
        catch (Exception ex) { Log.Error("GSMTC nicht verfügbar", ex); }
    }

    /// <summary>Windows meldet geänderte Player aus mehreren Threads gleichzeitig, daher immer nur eine Auswahl zur Zeit.</summary>
    private void SelectSession()
    {
        lock (_selectLock)
        try
        {
            var sessions = _manager!.GetSessions();
            var next = sessions.FirstOrDefault(s => s.SourceAppUserModelId == _preferredSource)
                       ?? sessions.FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                       ?? _manager.GetCurrentSession() ?? sessions.FirstOrDefault();
            if (_session is not null)
            {
                _session.MediaPropertiesChanged -= OnMedia;
                _session.PlaybackInfoChanged -= OnPlayback;
                _session.TimelinePropertiesChanged -= OnTimeline;
            }
            _session = next;
            if (_session is not null)
            {
                _session.MediaPropertiesChanged += OnMedia;
                _session.PlaybackInfoChanged += OnPlayback;
                _session.TimelinePropertiesChanged += OnTimeline;
            }
        }
        catch (Exception ex) { Log.Warn("Medienquelle: " + ex.Message); }
        _ = UpdateAsync();
    }

    private void OnMedia(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => _ = UpdateAsync();
    private void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) => _ = UpdateAsync();
    private void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => _ = UpdateAsync();

    private async Task UpdateAsync()
    {
        await _updateGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = _session;
            if (session is null) { State = null; return; }
            var media = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            if (media is null || playback is null) { State = null; return; }

            var key = $"{session.SourceAppUserModelId}|{media.Title}|{media.Artist}|{media.AlbumTitle}";
            if (key != _coverKey || _cover is null) { _cover = await ReadCoverAsync(media.Thumbnail).ConfigureAwait(false); _coverKey = key; }

            var controls = playback.Controls;
            State = new MediaState(
                session.SourceAppUserModelId, media.Title ?? "", string.IsNullOrEmpty(media.Artist) ? media.AlbumArtist ?? "" : media.Artist, media.AlbumTitle ?? "", _cover,
                playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                timeline.Position - timeline.StartTime, timeline.EndTime - timeline.StartTime, timeline.LastUpdatedTime,
                controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled, controls.IsNextEnabled, controls.IsPreviousEnabled,
                controls.IsPlaybackPositionEnabled,
                controls.IsShuffleEnabled ? playback.IsShuffleActive ?? false : null,
                controls.IsRepeatEnabled ? playback.AutoRepeatMode is MediaPlaybackAutoRepeatMode.List or MediaPlaybackAutoRepeatMode.Track : null,
                _manager!.GetSessions().Count);
        }
        catch (Exception ex)
        {
            // Der Player wurde mitten in der Abfrage geschlossen.
            Log.Warn("Medienabfrage: " + ex.Message);
            State = null;
        }
        finally
        {
            _updateGate.Release();
            Changed?.Invoke();
        }
    }

    private static async Task<byte[]?> ReadCoverAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null) return null;
        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size is 0 or > 20_000_000) return null;
            using var reader = new DataReader(stream);
            await reader.LoadAsync((uint)stream.Size);
            var bytes = new byte[stream.Size];
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch (Exception) { return null; } // Manche Player liefern ein Cover, das nicht (mehr) lesbar ist.
    }

    private async Task Command(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
    {
        if (_session is not { } session) return;
        try { if (!await command(session).ConfigureAwait(false)) Log.Info("Player hat den Befehl abgelehnt."); }
        catch (Exception ex) { Log.Warn("Medienbefehl: " + ex.Message); }
    }

    public Task PlayPauseAsync() => Command(async s =>
        await s.TryTogglePlayPauseAsync() || (State?.IsPlaying == true ? await s.TryPauseAsync() : await s.TryPlayAsync()));
    public Task NextAsync() => Command(async s => await s.TrySkipNextAsync());
    public Task PreviousAsync() => Command(async s => await s.TrySkipPreviousAsync());
    public Task SeekAsync(TimeSpan position) => Command(async s => await s.TryChangePlaybackPositionAsync(position.Ticks));
    public Task ToggleShuffleAsync() => Command(async s => await s.TryChangeShuffleActiveAsync(State?.Shuffle != true));
    public Task ToggleRepeatAsync() => Command(async s =>
        await s.TryChangeAutoRepeatModeAsync(State?.Repeat == true ? MediaPlaybackAutoRepeatMode.None : MediaPlaybackAutoRepeatMode.List));

    /// <summary>Wechselt zur nächsten Quelle, wenn mehrere Player gleichzeitig aktiv sind.</summary>
    public void NextSource()
    {
        if (_manager is null) return;
        var ids = _manager.GetSessions().Select(s => s.SourceAppUserModelId).ToList();
        if (ids.Count < 2) return;
        _preferredSource = ids[(ids.IndexOf(_session?.SourceAppUserModelId ?? "") + 1) % ids.Count];
        SelectSession();
    }
}
