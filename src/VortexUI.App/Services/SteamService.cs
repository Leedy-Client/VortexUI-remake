using System.Collections.Concurrent;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

public enum SteamArt { Cover, Header, Hero, Logo }

public sealed record SteamSnapshot(string Root, IReadOnlyList<SteamAccount> Accounts, SteamAccount? Account, string? Avatar, IReadOnlyList<SteamGame> Games)
{
    public SteamGame? Find(uint id) => Games.FirstOrDefault(g => g.AppId == id);
    public TimeSpan TotalPlaytime => Games.Aggregate(TimeSpan.Zero, (sum, g) => sum + g.Playtime);
    public TimeSpan RecentPlaytime => Games.Aggregate(TimeSpan.Zero, (sum, g) => sum + g.Playtime2Weeks);
}

/// <summary>
/// Spieldaten aus der lokalen Steam-Installation, ausschließlich lesend. Es gibt keine Anmeldung: Zugangsdaten und
/// Sitzungsschlüssel werden weder gelesen noch gespeichert. Spiele starten über das offizielle steam://-Protokoll.
/// Neu gelesen wird nur, wenn Steam seine Dateien ändert.
/// </summary>
public sealed class SteamService : IDisposable
{
    /// <summary>Für Prüfungen lässt sich ein anderer Schlüssel vorgeben, ohne Steam selbst zu verändern.</summary>
    private static readonly string UserKey = Environment.GetEnvironmentVariable("VORTEXUI_STEAMKEY") is { Length: > 0 } key ? key : @"Software\Valve\Steam";

    private readonly VortexHost _host;
    private readonly DispatcherTimer _reload = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<(uint, SteamArt), string?> _art = new();
    private readonly ConcurrentDictionary<(string, int), Lazy<Task<ImageSource?>>> _images = new();
    private Dictionary<uint, (string Name, string Type)>? _names;
    private RegistryWatch? _registry;
    private int _users;
    private bool _loading, _again;

    /// <summary>Null, solange noch gelesen wird oder Steam nicht installiert ist.</summary>
    public SteamSnapshot? Data { get; private set; }
    public bool Installed { get; private set; } = true;
    public uint RunningId { get; private set; }
    /// <summary>Seit wann das Spiel läuft. Null, wenn es schon vor VortexUI lief.</summary>
    public DateTime? RunningSince { get; private set; }
    public event Action? Changed;

    public SteamService(VortexHost host)
    {
        _host = host;
        _reload.Tick += (_, _) => { _reload.Stop(); _ = LoadAsync(); };
    }

    public static string? FindRoot()
    {
        using var user = Registry.CurrentUser.OpenSubKey(UserKey);
        using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
        var path = user?.GetValue("SteamPath") as string ?? machine?.GetValue("InstallPath") as string;
        return path is not null && Directory.Exists(path) ? Path.GetFullPath(path) : null;
    }

    public void Acquire()
    {
        if (++_users > 1) return;
        _registry = RegistryWatch.TryCreate(UserKey, () => _host.Ui(ReadRunning));
        ReadRunning(first: true);
        _ = LoadAsync();
    }

    public void Release()
    {
        if (--_users > 0) return;
        _registry?.Dispose();
        _registry = null;
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        _reload.Stop();
    }

    private void ReadRunning() => ReadRunning(false);

    private void ReadRunning(bool first)
    {
        using var key = Registry.CurrentUser.OpenSubKey(UserKey);
        var id = key?.GetValue("RunningAppID") is int value ? unchecked((uint)value) : 0;
        if (id == RunningId) return;
        RunningId = id;
        RunningSince = id == 0 || first ? null : DateTime.Now;
        Changed?.Invoke();
        if (!first) { _reload.Stop(); _reload.Start(); } // Nach dem Beenden hat Steam eine neue Spielzeit.
    }

    public void Refresh() => _ = LoadAsync();

    private async Task LoadAsync()
    {
        if (_loading) { _again = true; return; }
        _loading = true;
        try
        {
            var wanted = _host.Settings.Current.Steam.Account;
            var data = await Task.Run(() => Read(wanted));
            Installed = data is not null;
            Data = data;
            if (data is not null) Watch(data);
        }
        catch (Exception ex) { Log.Error("Steam-Daten", ex); }
        finally { _loading = false; }
        Changed?.Invoke();
        if (_again) { _again = false; _reload.Start(); }
    }

    private SteamSnapshot? Read(string wanted)
    {
        if (FindRoot() is not { } root) return null;
        static string? Text(string file) { try { return File.Exists(file) ? File.ReadAllText(file) : null; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; } }
        static T Try<T>(string what, T fallback, Func<T> read)
        {
            // Steam ändert seine Dateiformate ohne Ankündigung. Fällt eine Quelle aus, bleibt der Rest nutzbar.
            try { return read(); }
            catch (Exception ex) { Log.Warn($"Steam, {what}: {ex.Message}"); return fallback; }
        }

        var accounts = Try("Konten", [], () => Text(Path.Combine(root, "config", "loginusers.vdf")) is { } t ? SteamFiles.Accounts(t) : []);
        using var active = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
        var activeId = active?.GetValue("ActiveUser") is int a and not 0 ? unchecked((uint)a).ToString() : null;
        var account = accounts.FirstOrDefault(x => x.SteamId == wanted) ?? accounts.FirstOrDefault(x => x.AccountId == activeId) ?? accounts.FirstOrDefault();

        var folders = Try("Bibliotheksordner", [], () => Text(Path.Combine(root, "steamapps", "libraryfolders.vdf")) is { } t ? SteamFiles.LibraryFolders(t) : []);
        var games = new Dictionary<uint, SteamGame>();
        foreach (var folder in folders.Append(root).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(folder, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                if (Text(file) is { } acf && Try("Manifest", null, () => SteamFiles.Manifest(acf)) is { } game && !SteamFiles.IsTool(game.AppId)) games[game.AppId] = game;
        }

        var user = account is null ? null : Path.Combine(root, "userdata", account.AccountId);
        if (user is not null)
        {
            _names ??= Try("Spielnamen", new Dictionary<uint, (string, string)>(), () => ReadNames(root));
            var times = Try("Spielzeiten", [], () => Text(Path.Combine(user, "config", "localconfig.vdf")) is { } t ? SteamFiles.Playtimes(t) : new Dictionary<uint, SteamGame>());
            foreach (var (id, time) in times)
            {
                if (SteamFiles.IsTool(id)) continue;
                if (games.TryGetValue(id, out var game)) games[id] = game with { Playtime = time.Playtime, Playtime2Weeks = time.Playtime2Weeks, LastPlayed = time.LastPlayed ?? game.LastPlayed };
                // Ohne Namen, Art oder Bild ist ein Eintrag für niemanden erkennbar und bleibt weg.
                else if (_names.TryGetValue(id, out var known) && known.Type is "game" or "demo" or "application" or "") games[id] = time with { Name = known.Name };
            }
            var progress = Try("Erfolge", new Dictionary<uint, SteamAchievements>(), () => Text(Path.Combine(user, "config", "librarycache", "achievement_progress.json")) is { } t ? SteamFiles.AchievementProgress(t) : []);
            var stats = Path.Combine(root, "appcache", "stats");
            foreach (var id in games.Keys.ToList())
            {
                var found = progress.GetValueOrDefault(id);
                if (found is null)
                {
                    string schema = Path.Combine(stats, $"UserGameStatsSchema_{id}.bin"), own = Path.Combine(stats, $"UserGameStats_{account!.AccountId}_{id}.bin");
                    if (File.Exists(schema) && File.Exists(own)) found = Try("Erfolge", null, () => SteamFiles.Achievements(File.ReadAllBytes(schema), File.ReadAllBytes(own)));
                }
                if (found is not null) games[id] = games[id] with { Achievements = found };
            }
            foreach (var (id, game) in games.ToList()) if (game.Name.Length == 0) games[id] = game with { Name = _names.TryGetValue(id, out var n) ? n.Name : $"App {id}" };
        }
        var avatar = account is null ? null : Path.Combine(root, "config", "avatarcache", account.SteamId + ".png");
        return new(root, accounts, account, File.Exists(avatar) ? avatar : null, [.. games.Values.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)]);
    }

    private static Dictionary<uint, (string, string)> ReadNames(string root)
    {
        var result = new Dictionary<uint, (string, string)>();
        var folder = Path.Combine(root, "appcache", "appinfo");
        if (!Directory.Exists(folder)) return result;
        foreach (var file in Directory.EnumerateFiles(folder, "appinfo_*.vdf"))
        {
            try { foreach (var (id, name) in SteamFiles.AppNames(File.ReadAllBytes(file))) result[id] = name; }
            catch (IOException) { } // Steam schreibt gerade.
        }
        return result;
    }

    private void Watch(SteamSnapshot data)
    {
        if (_watchers.Count > 0 || _users == 0) return;
        void Add(string? folder, string filter)
        {
            if (folder is null || !Directory.Exists(folder)) return;
            try
            {
                var watcher = new FileSystemWatcher(folder, filter) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName, EnableRaisingEvents = true };
                void On(object s, FileSystemEventArgs e) => _host.Ui(() => { _reload.Stop(); _reload.Start(); });
                watcher.Changed += On; watcher.Created += On; watcher.Deleted += On; watcher.Renamed += (s, e) => On(s, e);
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException) { Log.Warn("Steam-Überwachung: " + ex.Message); }
        }
        Add(Path.Combine(data.Root, "steamapps"), "appmanifest_*.acf");
        if (data.Account is not null) Add(Path.Combine(data.Root, "userdata", data.Account.AccountId, "config"), "localconfig.vdf");
        Add(Path.Combine(data.Root, "config"), "loginusers.vdf");
    }

    /// <summary>Nach einem Kontowechsel gehören Spielzeiten und Überwachung zu einem anderen Ordner.</summary>
    public void SelectAccount(string steamId)
    {
        _host.Settings.Update(SettingsSection.None, s => s.Steam.Account = steamId);
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        Refresh();
    }

    // ---------------------------------------------------------------- Bilder

    private string? FindArt(uint id, SteamArt art) => _art.GetOrAdd((id, art), key =>
    {
        if (Data?.Root is not { } root) return null;
        var cache = Path.Combine(root, "appcache", "librarycache");
        string[] names = key.Item2 switch
        {
            SteamArt.Cover => ["library_600x900.jpg", "library_600x900_2x.jpg", "library_capsule.jpg", "library_capsule_2x.jpg"],
            SteamArt.Header => ["library_header.jpg", "header.jpg", "library_header_2x.jpg"],
            SteamArt.Hero => ["library_hero.jpg", "library_hero_2x.jpg"],
            _ => ["logo.png", "logo_2x.png"],
        };
        // Neue Ablage: ein Ordner je Spiel, Dateien teils in Unterordnern. Alte Ablage: alles flach mit Nummer davor.
        var folder = Path.Combine(cache, id.ToString());
        try
        {
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : [];
            foreach (var name in names)
            {
                if (files.FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
                if (File.Exists(Path.Combine(cache, $"{id}_{name}"))) return Path.Combine(cache, $"{id}_{name}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    });

    public bool HasArt(uint id, SteamArt art) => FindArt(id, art) is not null;

    public Task<ImageSource?> ArtAsync(uint id, SteamArt art, int width) => Task.Run(() => FindArt(id, art) is { } file ? LoadAsync(file, width) : Task.FromResult<ImageSource?>(null));

    private Task<ImageSource?> LoadAsync(string file, int width)
    {
        if (_images.Count > 400) _images.Clear();
        return _images.GetOrAdd((file, width), key => new(() => Task.Run(() => IconService.LoadFile(key.Item1, key.Item2)))).Value;
    }

    // ---------------------------------------------------------------- Aktionen

    public void Launch(SteamGame game)
    {
        _host.Desktop.ShowToast(game.Installed ? $"{game.Name} wird gestartet …" : $"{game.Name} ist nicht installiert. Steam öffnet die Installation.", 3);
        Launcher.Open(game.Installed ? $"steam://rungameid/{game.AppId}" : $"steam://install/{game.AppId}", game.Name);
    }

    public bool IsFavorite(uint id) => _host.Settings.Current.Steam.Favorites.Contains(id);

    public void ToggleFavorite(uint id)
    {
        _host.Settings.Update(SettingsSection.None, s => { if (!s.Steam.Favorites.Remove(id)) s.Steam.Favorites.Add(id); });
        Changed?.Invoke();
    }

    public ContextMenu GameMenu(SteamGame game)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem(game.Installed ? "Spielen" : "Installieren", game.Installed ? "\uE768" : "\uE896", () => Launch(game)));
        menu.Items.Add(Ui.MenuItem(IsFavorite(game.AppId) ? "Aus Favoriten entfernen" : "Zu Favoriten", IsFavorite(game.AppId) ? "\uE735" : "\uE734", () => ToggleFavorite(game.AppId)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("In der Steam-Bibliothek zeigen", "\uE8F1", () => Launcher.Open($"steam://nav/games/details/{game.AppId}", "Steam")));
        menu.Items.Add(Ui.MenuItem("Shopseite öffnen", "\uE719", () => Launcher.Open($"steam://store/{game.AppId}", "Steam")));
        return menu;
    }

    public static string Hours(TimeSpan time) => time.TotalMinutes < 1 ? "0 Min" : time.TotalMinutes < 60 ? $"{time.TotalMinutes:0} Min" : time.TotalHours < 100 ? $"{time.TotalHours:0.#} Std" : $"{time.TotalHours:N0} Std";

    public static string Ago(DateTime? time)
    {
        if (time is not { } t) return "Noch nicht gespielt";
        var days = (DateTime.Today - t.Date).Days;
        return days <= 0 ? "Heute gespielt" : days == 1 ? "Gestern gespielt" : days < 14 ? $"Vor {days} Tagen gespielt" : $"Zuletzt {t:d. MMMM yyyy}";
    }

    public void Dispose() { _users = 1; Release(); }
}
