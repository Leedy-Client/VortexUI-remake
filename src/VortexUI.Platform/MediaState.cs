namespace VortexUI.Platform;

/// <summary>Zustand der Wiedergabe, unabhängig davon, welches System ihn liefert.</summary>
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
