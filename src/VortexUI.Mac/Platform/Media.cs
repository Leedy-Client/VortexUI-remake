using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Musiksteuerung für Spotify und Apple Music über deren offizielle Skriptschnittstelle. Eine Übersicht aller Player wie unter Windows
/// gibt macOS fremden Programmen nicht mehr. Beim ersten Mal fragt macOS, ob VortexUI den Player steuern darf.
/// </summary>
public sealed class MediaService : IDisposable
{
    /// <summary>
    /// Läuft in einem einzigen Hilfsprozess und schreibt alle zwei Sekunden eine Zeile. Fragt nur Player, die schon laufen, und
    /// endet von selbst, wenn VortexUI weg ist.
    /// </summary>
    private const string Watcher = """
        ObjC.bindFunction('getppid', ['int', []]);
        function read(id, name) {
          try {
            const p = Application(id);
            if (!p.running()) return null;
            const state = p.playerState();
            if (state === 'stopped') return null;
            const t = p.currentTrack, spotify = name === 'Spotify';
            return { id: name, title: t.name(), artist: t.artist(), album: t.album(), playing: state === 'playing', position: p.playerPosition(),
              duration: spotify ? t.duration() / 1000 : t.duration(), cover: spotify ? t.artworkUrl() : '',
              shuffle: spotify ? p.shuffling() : p.shuffleEnabled(), repeat: spotify ? p.repeating() : p.songRepeat() !== 'off' };
          } catch (e) { return null; }
        }
        while ($.getppid() !== 1) {
          console.log(JSON.stringify([read('com.spotify.client', 'Spotify'), read('com.apple.Music', 'AppleMusic')].filter(x => x)));
          delay(2);
        }
        """;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 20_000_000 };
    private readonly Lock _gate = new();
    private Process? _watcher;
    private Action? _changed;
    private string? _preferred;
    private string _coverKey = "";
    private byte[]? _cover;

    /// <summary>Null, wenn kein Player aktiv ist.</summary>
    public MediaState? State { get; private set; }
    public bool Available => true;
    public Task StartAsync() => Task.CompletedTask;

    /// <summary>Kommt aus einem Hintergrundthread. Gefragt wird nur, solange jemand zuhört.</summary>
    public event Action? Changed
    {
        add { lock (_gate) { _changed += value; Watch(); } }
        remove { lock (_gate) { _changed -= value; Watch(); } }
    }

    private void Watch()
    {
        if (!ObjC.Available || _changed is not null == _watcher is not null) return;
        if (_changed is null) { Stop(); return; }
        try
        {
            var process = Process.Start(new ProcessStartInfo("/usr/bin/osascript", ["-l", "JavaScript", "-e", Watcher]) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false })!;
            process.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 1 } line && line[0] == '[') OnLine(line); };
            process.BeginErrorReadLine(); // console.log schreibt auf die Fehlerausgabe.
            _watcher = process;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { Log.Warn("Musiksteuerung: " + ex.Message); }
    }

    private void Stop()
    {
        try { _watcher?.Kill(); } catch (InvalidOperationException) { }
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnLine(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var players = document.RootElement.EnumerateArray().ToList();
            var chosen = players.FirstOrDefault(p => p.Text("id") == _preferred);
            if (chosen.ValueKind != JsonValueKind.Object) chosen = players.FirstOrDefault(p => p.GetProperty("playing").GetBoolean());
            if (chosen.ValueKind != JsonValueKind.Object) chosen = players.FirstOrDefault();
            var before = State;
            State = chosen.ValueKind != JsonValueKind.Object ? null : new MediaState(chosen.Text("id"), chosen.Text("title"), chosen.Text("artist"), chosen.Text("album"), Cover(chosen), chosen.GetProperty("playing").GetBoolean(),
                TimeSpan.FromSeconds(chosen.GetProperty("position").GetDouble()), TimeSpan.FromSeconds(chosen.GetProperty("duration").GetDouble()), DateTimeOffset.UtcNow,
                true, true, true, true, chosen.GetProperty("shuffle").GetBoolean(), chosen.GetProperty("repeat").GetBoolean(), players.Count);
            // Die Position läuft von selbst weiter. Gemeldet wird nur, was sich darüber hinaus ändert.
            var same = before is not null && State is not null && before with { Position = default, PositionTime = default } == State with { Position = default, PositionTime = default }
                && (before.CurrentPosition - State.CurrentPosition).Duration() < TimeSpan.FromSeconds(1.5);
            if (!same && (before is not null || State is not null)) Raise();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException) { Log.Warn("Musikstatus: " + ex.Message); }
    }

    private void Raise()
    {
        Action? changed;
        lock (_gate) changed = _changed;
        changed?.Invoke();
    }

    private byte[]? Cover(JsonElement p)
    {
        var key = $"{p.Text("id")}|{p.Text("title")}|{p.Text("artist")}|{p.Text("album")}";
        if (key == _coverKey) return _cover;
        (_coverKey, _cover) = (key, null);
        var url = p.Text("cover");
        _ = Task.Run(async () =>
        {
            var cover = url.StartsWith("https://", StringComparison.Ordinal) ? await Http.GetByteArrayAsync(url) : AppleCover();
            if (key != _coverKey || cover is null) return;
            _cover = cover;
            if (State is { } state) State = state with { Cover = cover };
            Raise();
        }).ContinueWith(t => Log.Info("Cover: " + t.Exception!.InnerException?.Message), TaskContinuationOptions.OnlyOnFaulted);
        return null;
    }

    /// <summary>AppleScript gibt Bilddaten als "«data JPEG…»" aus, vier Zeichen Art und dann Hexziffern.</summary>
    private static byte[]? AppleCover()
    {
        var text = ObjC.Run("/usr/bin/osascript", ["-e", "tell application id \"com.apple.Music\" to get raw data of artwork 1 of current track"], 8000);
        const string start = "«data ";
        if (text is null || !text.StartsWith(start, StringComparison.Ordinal) || text.IndexOf('»') is not (> 10 and var end)) return null;
        try { return Convert.FromHexString(text.AsSpan(start.Length + 4, end - start.Length - 4)); } catch (FormatException) { return null; }
    }

    private async Task Command(string spotify, string apple)
    {
        if (State is not { } state) return;
        var isSpotify = state.SourceId == "Spotify";
        await Task.Run(() => ObjC.Run("/usr/bin/osascript", ["-e", $"tell application id \"{(isSpotify ? "com.spotify.client" : "com.apple.Music")}\" to {(isSpotify ? spotify : apple)}"], 20_000)).ConfigureAwait(false);
    }

    private Task Command(string both) => Command(both, both);
    public Task PlayPauseAsync() => Command("playpause");
    public Task NextAsync() => Command("next track");
    public Task PreviousAsync() => Command("previous track");
    public Task SeekAsync(TimeSpan position) => Command("set player position to " + position.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture));
    public Task ToggleShuffleAsync() => Command("set shuffling to not shuffling", "set shuffle enabled to not shuffle enabled");
    public Task ToggleRepeatAsync() => Command("set repeating to not repeating", State?.Repeat == true ? "set song repeat to off" : "set song repeat to all");

    /// <summary>Wechselt zwischen Spotify und Apple Music, wenn beide laufen.</summary>
    public void NextSource() { if (State is { SourceCount: > 1 } s) _preferred = s.SourceId == "Spotify" ? "AppleMusic" : "Spotify"; }

    public void Dispose() { lock (_gate) { _changed = null; Stop(); } }
}
