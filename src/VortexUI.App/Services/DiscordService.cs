using System.Collections.Concurrent;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;

namespace VortexUI.App;

public enum DiscordState { NotRunning, NotLinked, Connecting, Waiting, Connected }

/// <summary>
/// Der laufende Discord-Anruf. Zwei Stufen: Ohne Verknüpfung nur das, was Windows ohnehin weiß (Lautstärke, Mikrofon in Benutzung).
/// Mit Verknüpfung über die offizielle lokale Schnittstelle auch Teilnehmer, Stummschalten und Auflegen.
/// Zugangsdaten bleiben auf diesem PC, verschlüsselt mit dem Windows-Datenschutz.
/// </summary>
public sealed class DiscordService : IDisposable
{
    private const string TokenAddress = "https://discord.com/api/oauth2/token", Redirect = "http://127.0.0.1";
    private static readonly string[] Scopes = ["rpc", "rpc.voice.read", "rpc.voice.write"];
    private static readonly string BuiltInId = typeof(DiscordService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "DiscordClientId")?.Value ?? "";
    private static readonly byte[] Purpose = "VortexUI.Discord"u8.ToArray();

    private readonly VortexHost _host;
    private readonly ConcurrentDictionary<string, Task<ImageSource?>> _avatars = new();
    private HttpClient? _http;
    private AppMixer? _output, _input;
    private DiscordPipe? _pipe;
    private DiscordTokens? _tokens;
    private CancellationTokenSource? _run;
    private CancellationTokenSource _wake = new();
    private int _users, _watchers;
    private bool _tokensRead, _changedVoice, _linking;
    private bool? _busy;

    public DiscordState State { get; private set; } = DiscordState.NotRunning;
    /// <summary>Letzte Störung in Worten, sonst leer.</summary>
    public string Error { get; private set; } = "";
    public DiscordCall? Call { get; private set; }
    public string Server { get; private set; } = "";
    /// <summary>Beginn des Gesprächs. Null, wenn es schon vorher lief und die Dauer deshalb unbekannt ist.</summary>
    public DateTime? Since { get; private set; }
    public DiscordVoice Voice { get; private set; } = new(false, false);
    public string Me { get; private set; } = "";
    public string MyName { get; private set; } = "";
    public int Ping { get; private set; }
    public HashSet<string> Speaking { get; } = [];
    /// <summary>Ohne Verknüpfung: Discord benutzt gerade das Mikrofon.</summary>
    public bool MicrophoneBusy => _busy == true;

    /// <summary>Alle Ereignisse kommen auf dem Oberflächen-Thread.</summary>
    public event Action? Changed, SpeakingChanged, VolumeChanged;

    public DiscordService(VortexHost host) => _host = host;

    // Nur in der Vorschau: eine nachgestellte Gegenstelle für Tests.
    private string? TestPipe => _host.Preview ? Environment.GetEnvironmentVariable("VORTEXUI_DISCORD_PIPE") : null;
    private string TokenUrl => _host.Preview && Environment.GetEnvironmentVariable("VORTEXUI_DISCORD_TOKEN") is { } test && Uri.TryCreate(test, UriKind.Absolute, out var uri) && uri.IsLoopback ? test : TokenAddress;

    // Im Test darf nie das echte Discord des Benutzers verstellt werden.
    private bool IsDiscord(string name) => TestPipe is null ? DiscordPipe.IsDiscord(name) : name == "Testton";

    public static bool HasBuiltInId => BuiltInId.Length > 0;
    public string ClientId => _host.Settings.Current.Discord.ClientId is { Length: > 0 } own ? own : BuiltInId;
    public bool CanLink => DiscordPerson.IsId(ClientId);
    public bool IsLinked { get { ReadTokens(); return _tokens is { } t && t.ClientId == ClientId; } }

    // ---------------------------------------------------------------- Lebensdauer

    public void Acquire()
    {
        if (++_users > 1 || _run is not null) return;
        _run = new CancellationTokenSource();
        _ = RunAsync(_run.Token);
    }

    public void Release()
    {
        // Trennt sich die App, die stummgeschaltet hat, setzt Discord das zurück. Deshalb bleibt die Verbindung dann bestehen.
        if (--_users > 0 || _changedVoice && _pipe is not null) return;
        Stop();
    }

    private void Stop()
    {
        _run?.Cancel();
        _run = null;
        _pipe?.Dispose();
        _pipe = null;
        _changedVoice = false;
        Forget();
        State = DiscordState.NotRunning;
    }

    public void Dispose() { Stop(); _output?.Dispose(); _input?.Dispose(); _http?.Dispose(); }

    /// <summary>Lautstärke und Mikrofon über Windows verfolgen, solange ein Widget zu sehen ist.</summary>
    public void Watch()
    {
        if (++_watchers > 1) return;
        _output = new AppMixer(only: IsDiscord, meters: false);
        _output.Changed += () => _host.Ui(() => VolumeChanged?.Invoke());
        _output.Start(wait: false);
        _input = new AppMixer(capture: true, only: IsDiscord, meters: false);
        _input.Changed += () => _host.Ui(ReadMicrophone);
        _input.Start(wait: false);
    }

    public void Unwatch()
    {
        if (--_watchers > 0) return;
        _output?.Dispose();
        _input?.Dispose();
        (_output, _input, _busy) = (null, null, null);
    }

    private void ReadMicrophone()
    {
        var busy = _input?.Apps.Any(a => a.Playing) == true;
        if (busy == _busy) return;
        if (Call is null && State != DiscordState.Connected) Since = busy && _busy is not null ? DateTime.Now : null;
        _busy = busy;
        Changed?.Invoke();
    }

    /// <summary>Lautstärke von Discord in Windows. Null, solange Discord noch keinen Ton ausgegeben hat.</summary>
    public (double Level, bool Muted)? Volume => _output?.Apps is { Count: > 0 } apps ? (apps.Max(a => a.Level), apps.All(a => a.Muted)) : null;
    public void SetVolume(double level) { foreach (var app in _output?.Apps ?? []) _output!.SetLevel(app.Key, level); }
    public void SetVolumeMuted(bool muted) { foreach (var app in _output?.Apps ?? []) _output!.SetMuted(app.Key, muted); }

    // ---------------------------------------------------------------- Verbindung

    private async Task RunAsync(CancellationToken stop)
    {
        var pause = 3;
        while (!stop.IsCancellationRequested)
        {
            var wait = 4;
            try
            {
                if (!await Task.Run(() => DiscordPipe.IsAvailable(TestPipe), stop)) Set(DiscordState.NotRunning);
                else if (_linking) wait = 1;
                else if (!CanLink || !IsLinked) Set(DiscordState.NotLinked);
                else
                {
                    if (State != DiscordState.Connected) Set(DiscordState.Connecting);
                    await SessionAsync(stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (ObjectDisposedException) { wait = 1; } // Von uns selbst getrennt.
            catch (Exception ex) when (Explain(ex) is { } message)
            {
                Log.Warn("Discord: " + message);
                if (State == DiscordState.Connected) pause = 3;
                (Error, wait) = (message, pause);
                pause = Math.Min(pause * 2, 60);
                Set(IsLinked ? DiscordState.Connecting : DiscordState.NotLinked);
            }
            catch (Exception ex) { Log.Error("Discord", ex); (Error, wait) = ("Unerwarteter Fehler. Einzelheiten stehen im Protokoll.", 60); Set(DiscordState.Connecting); }
            try { using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, _wake.Token); await Task.Delay(TimeSpan.FromSeconds(wait), both.Token); }
            catch (OperationCanceledException) { if (_wake.IsCancellationRequested) _wake = new CancellationTokenSource(); }
        }
    }

    private async Task SessionAsync(CancellationToken stop)
    {
        if (_tokens!.NeedsRefresh(DateTime.UtcNow)) await RefreshAsync(stop);
        var pipe = await DiscordPipe.ConnectAsync(TestPipe, stop) ?? throw new IOException("Discord nimmt gerade keine Verbindung an.");
        try
        {
            await pipe.HandshakeAsync(_tokens.ClientId, stop);
            await SignInAsync(pipe, stop);
            await FollowAsync(pipe, stop);
        }
        finally { pipe.Dispose(); if (_pipe == pipe) _pipe = null; Forget(); }
    }

    private async Task SignInAsync(DiscordPipe pipe, CancellationToken stop)
    {
        try { Welcome(await pipe.RequestAsync("AUTHENTICATE", new { access_token = _tokens!.Access }, token: stop)); }
        catch (DiscordException ex) when (ex.Code is DiscordException.NotAuthenticated or DiscordException.InvalidToken)
        {
            await RefreshAsync(stop);
            Welcome(await pipe.RequestAsync("AUTHENTICATE", new { access_token = _tokens!.Access }, token: stop));
        }
    }

    private void Welcome(JsonElement answer)
    {
        if (!answer.Child("user", out var user)) return;
        Me = user.Text("id");
        MyName = user.Text("global_name") is { Length: > 0 } name ? name : user.Text("username");
    }

    /// <summary>Verfolgt den Anruf, bis Discord endet. Ereignisse werden der Reihe nach verarbeitet.</summary>
    private async Task FollowAsync(DiscordPipe pipe, CancellationToken stop)
    {
        var events = Channel.CreateUnbounded<(string Name, JsonElement Data)>();
        pipe.Event += (name, data) => events.Writer.TryWrite((name, data));
        _ = pipe.Closed.ContinueWith(_ => events.Writer.TryComplete(), TaskScheduler.Default);
        foreach (var evt in new[] { "VOICE_CHANNEL_SELECT", "VOICE_SETTINGS_UPDATE", "VOICE_CONNECTION_STATUS" }) await pipe.RequestAsync("SUBSCRIBE", null, evt, token: stop);
        Voice = DiscordVoice.Parse(await pipe.RequestAsync("GET_VOICE_SETTINGS", token: stop));
        _pipe = pipe;
        Error = "";
        await LoadCallAsync(pipe, witnessed: false, stop);
        Set(DiscordState.Connected);
        Log.Info("Discord verbunden.");
        await foreach (var (name, data) in events.Reader.ReadAllAsync(stop))
        {
            try { await HandleAsync(pipe, name, data, stop); }
            catch (Exception ex) when (ex is DiscordException or TimeoutException) { Log.Warn($"Discord {name}: {ex.Message}"); }
        }
        throw await pipe.Closed;
    }

    private async Task HandleAsync(DiscordPipe pipe, string name, JsonElement data, CancellationToken stop)
    {
        switch (name)
        {
            case "VOICE_CHANNEL_SELECT":
                if (data.Text("channel_id") == (Call?.ChannelId ?? "")) return;
                await LoadCallAsync(pipe, witnessed: true, stop);
                break;
            case "VOICE_STATE_CREATE" or "VOICE_STATE_UPDATE":
                if (Call is null || DiscordPerson.Parse(data) is not { } person) return;
                Call = Call.With(person);
                break;
            case "VOICE_STATE_DELETE":
                if (Call is null || DiscordPerson.Parse(data) is not { } gone) return;
                Call = Call.Without(gone.Id);
                Speaking.Remove(gone.Id);
                break;
            case "SPEAKING_START" or "SPEAKING_STOP":
                var id = data.Text("user_id");
                if (name == "SPEAKING_START" ? Speaking.Add(id) : Speaking.Remove(id)) SpeakingChanged?.Invoke();
                return;
            case "VOICE_SETTINGS_UPDATE":
                var voice = DiscordVoice.Parse(data);
                if (voice == Voice) return;
                Voice = voice;
                break;
            case "VOICE_CONNECTION_STATUS":
                var ping = (int)Math.Round(data.Number("average_ping"));
                if (ping == Ping) return;
                Ping = ping;
                break;
            default: return;
        }
        Changed?.Invoke();
    }

    private static readonly string[] CallEvents = ["VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP"];

    /// <param name="witnessed">Der Beitritt ist gerade erst passiert, der Beginn des Gesprächs also bekannt.</param>
    private async Task LoadCallAsync(DiscordPipe pipe, bool witnessed, CancellationToken stop)
    {
        var old = Call?.ChannelId;
        var call = DiscordCall.Parse(await pipe.RequestAsync("GET_SELECTED_VOICE_CHANNEL", token: stop));
        if (old is not null && old != call?.ChannelId)
            foreach (var evt in CallEvents) try { await pipe.RequestAsync("UNSUBSCRIBE", new { channel_id = old }, evt, token: stop); } catch (DiscordException) { } // Kanal inzwischen gelöscht.
        if (call is not null && old != call.ChannelId)
        {
            foreach (var evt in CallEvents) await pipe.RequestAsync("SUBSCRIBE", new { channel_id = call.ChannelId }, evt, token: stop);
            // Zwischen Abfrage und Anmeldung kann jemand gekommen oder gegangen sein.
            call = DiscordCall.Parse(await pipe.RequestAsync("GET_SELECTED_VOICE_CHANNEL", token: stop));
        }
        var server = "";
        if (call is { GuildId.Length: > 0 })
            try { server = (await pipe.RequestAsync("GET_GUILD", new { guild_id = call.GuildId }, token: stop)).Text("name"); }
            catch (Exception ex) when (ex is DiscordException or TimeoutException) { Log.Info("Discord-Server: " + ex.Message); }
        Speaking.Clear();
        (Call, Server, Ping) = (call, server, call is null ? 0 : Ping);
        if (call is null) Since = null; else if (call.ChannelId != old) Since = witnessed ? DateTime.Now : null;
    }

    private void Forget()
    {
        Speaking.Clear();
        (Call, Server, Since, Ping) = (null, "", null, 0);
    }

    private void Set(DiscordState state)
    {
        if (state != DiscordState.Connected && Call is not null) Forget();
        if (State == state && state is not DiscordState.Connected && Error.Length == 0) return;
        State = state;
        if (state is DiscordState.NotRunning) Error = "";
        Changed?.Invoke();
    }

    private void Wake() => _wake.Cancel();

    /// <summary>Nach einer geänderten Anwendungs-ID: Der bisherige Zugang gehört zur alten.</summary>
    public void Restart()
    {
        _changedVoice = false;
        Error = "";
        _pipe?.Dispose();
        Wake();
        Changed?.Invoke();
    }

    private static string? Explain(Exception ex) => ex switch
    {
        DiscordException { Code: DiscordException.InvalidClientId } => "Discord kennt diese Anwendungs-ID nicht.",
        DiscordException { Code: < 1000 } login => "Die Anmeldung bei Discord ist fehlgeschlagen: " + login.Message,
        DiscordException other => "Discord meldet: " + other.Message,
        TimeoutException or TaskCanceledException => "Discord antwortet nicht.",
        HttpRequestException => "Die Anmeldung bei Discord ist gerade nicht erreichbar.",
        IOException or InvalidDataException or JsonException => ex.Message,
        _ => null,
    };

    // ---------------------------------------------------------------- Bedienen

    private async Task<bool> SendAsync(Func<DiscordPipe, Task> action)
    {
        if (_pipe is not { } pipe) return false;
        try { await action(pipe); Error = ""; return true; }
        catch (Exception ex) when (Explain(ex) is { } message) { Error = message; Log.Warn("Discord: " + message); Changed?.Invoke(); return false; }
    }

    private Task SetVoiceAsync(object args) => SendAsync(async pipe =>
    {
        _changedVoice = true;
        Voice = DiscordVoice.Parse(await pipe.RequestAsync("SET_VOICE_SETTINGS", args));
        Changed?.Invoke();
    });

    public Task ToggleMuteAsync() => SetVoiceAsync(new { mute = !Voice.Mute });
    public Task ToggleDeafAsync() => SetVoiceAsync(new { deaf = !Voice.Deaf });

    public Task HangUpAsync() => SendAsync(async pipe =>
    {
        await pipe.RequestAsync("SELECT_VOICE_CHANNEL", new { channel_id = (string?)null });
        Forget();
        Changed?.Invoke();
    });

    /// <summary>Wie laut du eine Person hörst, 0 bis 200 %. Ändert nichts für die anderen.</summary>
    public Task SetPersonVolumeAsync(string id, double volume) => SendAsync(async pipe =>
    {
        await pipe.RequestAsync("SET_USER_VOICE_SETTINGS", new { user_id = id, volume = Math.Clamp(Math.Round(volume), 0, 200) });
        Update(id, p => p with { Volume = Math.Round(volume) });
    });

    public Task SetPersonMutedAsync(string id, bool muted) => SendAsync(async pipe =>
    {
        await pipe.RequestAsync("SET_USER_VOICE_SETTINGS", new { user_id = id, mute = muted });
        Update(id, p => p with { MutedByMe = muted });
    });

    private void Update(string id, Func<DiscordPerson, DiscordPerson> change)
    {
        if (Call?.People.FirstOrDefault(p => p.Id == id) is not { } person) return;
        Call = Call.With(change(person));
        Changed?.Invoke();
    }

    public static void OpenDiscord() => Launcher.Open("discord://-/", "Discord");

    // ---------------------------------------------------------------- Verknüpfen

    /// <summary>Erklärt, was passiert, und lässt den Benutzer dann in Discord selbst zustimmen.</summary>
    public async Task LinkAsync()
    {
        if (_linking) return;
        if (!CanLink) { _host.ShowSettings("services"); return; }
        if (!VxDialog.Confirm("Mit Discord verbinden?",
            $"Discord fragt dich gleich in seinem eigenen Fenster, ob VortexUI deinen Anruf sehen und steuern darf. Dein Passwort bekommt VortexUI dabei nie.\n\nDanach zeigt das Widget Kanal, Teilnehmer und wer gerade spricht, und du kannst stummschalten und auflegen. Nachrichten liest VortexUI nicht. Profilbilder lädt es von Discords Server. {Os.Pick("Der Zugang bleibt verschlüsselt auf diesem PC", "Der Zugang bleibt in deinem Benutzerordner auf diesem Mac")}, trennen kannst du ihn jederzeit.", "Weiter zu Discord")) return;
        _linking = true;
        Error = "";
        State = DiscordState.Waiting;
        Changed?.Invoke();
        var id = ClientId;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var pipe = await DiscordPipe.ConnectAsync(TestPipe, limit.Token) ?? throw new IOException("Discord läuft nicht. Öffne es und versuche es noch einmal.");
            await pipe.HandshakeAsync(id, limit.Token);
            var verifier = Pkce.CreateVerifier();
            var answer = await pipe.RequestAsync("AUTHORIZE", new { client_id = id, scopes = Scopes, code_challenge = Pkce.Challenge(verifier), code_challenge_method = "S256" }, timeout: TimeSpan.FromMinutes(5), token: limit.Token);
            Keep(await ExchangeAsync(id, new() { ["grant_type"] = "authorization_code", ["code"] = answer.Text("code"), ["redirect_uri"] = Redirect, ["code_verifier"] = verifier }, limit.Token));
            Log.Info("Discord verknüpft.");
            State = DiscordState.Connecting;
        }
        catch (DiscordException ex) when (ex.Code >= 1000 && ex.Code != DiscordException.InvalidClientId)
        {
            Log.Warn($"Discord-Verknüpfung: {ex.Code} {ex.Message}");
            (State, Error) = (DiscordState.NotLinked, "Discord hat die Verbindung nicht erlaubt. Entweder wurde abgelehnt, oder dein Konto ist noch nicht als Tester eingeladen.");
        }
        catch (Exception ex) when (Explain(ex) is { } message) { Log.Warn("Discord-Verknüpfung: " + message); (State, Error) = (DiscordState.NotLinked, message); }
        finally { _linking = false; }
        Changed?.Invoke();
        Wake();
    }

    /// <summary>Löscht den Zugang hier und macht ihn bei Discord ungültig.</summary>
    public async Task UnlinkAsync()
    {
        ReadTokens();
        var old = _tokens;
        _tokens = null;
        try { File.Delete(VortexPaths.Discord); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Discord-Zugang löschen: " + ex.Message); }
        _changedVoice = false;
        _pipe?.Dispose();
        _avatars.Clear();
        (Error, Me, MyName) = ("", "", "");
        Forget();
        State = DiscordState.NotLinked;
        Changed?.Invoke();
        Wake();
        if (old is null) return;
        try { using var response = await Http.PostAsync(TokenUrl + "/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = old.ClientId, ["token"] = old.Access })); if (!response.IsSuccessStatusCode) Log.Warn($"Discord-Zugang widerrufen: {(int)response.StatusCode}"); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Log.Warn("Discord-Zugang widerrufen: " + ex.Message); }
    }

    private HttpClient Http => _http ??= new HttpClient(new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15), DefaultRequestHeaders = { { "User-Agent", "desktop-voice-widget/1.0" } } };

    private async Task<DiscordTokens> ExchangeAsync(string id, Dictionary<string, string> form, CancellationToken token)
    {
        form["client_id"] = id;
        using var response = await Http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), token);
        var text = await response.Content.ReadAsStringAsync(token);
        if (response.IsSuccessStatusCode) return DiscordTokens.Parse(text, id, DateTime.UtcNow);
        if ((int)response.StatusCode is >= 500 or 429) throw new HttpRequestException($"Status {(int)response.StatusCode}");
        string reason;
        try { using var json = JsonDocument.Parse(text); reason = $"{json.RootElement.Text("error")} {json.RootElement.Text("error_description")}".Trim(); } catch (JsonException) { reason = $"Status {(int)response.StatusCode}"; }
        throw new DiscordException((int)response.StatusCode, reason);
    }

    private async Task RefreshAsync(CancellationToken stop)
    {
        try { Keep(await ExchangeAsync(_tokens!.ClientId, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = _tokens.Refresh }, stop)); }
        catch (DiscordException ex)
        {
            // Zugang in Discord entfernt oder abgelaufen: Nur ein neues Verknüpfen hilft, Wiederholen nicht.
            Log.Warn("Discord-Zugang gilt nicht mehr: " + ex.Message);
            _tokens = null;
            try { File.Delete(VortexPaths.Discord); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw new IOException("Der Zugang zu Discord ist abgelaufen. Bitte verbinde das Widget noch einmal.");
        }
    }

    private void Keep(DiscordTokens tokens)
    {
        (_tokens, _tokensRead) = (tokens, true);
        try
        {
            Directory.CreateDirectory(VortexPaths.Data);
            File.WriteAllBytes(VortexPaths.Discord, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(tokens), Purpose, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { Log.Warn("Discord-Zugang speichern: " + ex.Message); }
    }

    private void ReadTokens()
    {
        if (_tokensRead) return;
        _tokensRead = true;
        if (!File.Exists(VortexPaths.Discord)) return;
        try { _tokens = JsonSerializer.Deserialize<DiscordTokens>(ProtectedData.Unprotect(File.ReadAllBytes(VortexPaths.Discord), Purpose, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { Log.Warn("Discord-Zugang ist unlesbar, bitte neu verbinden: " + ex.Message); }
    }

    // ---------------------------------------------------------------- Profilbilder

    public Task<ImageSource?> AvatarAsync(DiscordPerson person) => person.AvatarUrl is { } url ? _avatars.GetOrAdd(url, LoadAvatarAsync) : Task.FromResult<ImageSource?>(null);

    private async Task<ImageSource?> LoadAvatarAsync(string url)
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 2_000_000) return null;
            var data = await response.Content.ReadAsByteArrayAsync();
            return IconService.FromBytes(data, 64);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { _avatars.TryRemove(url, out _); return null; }
    }
}
