namespace VortexUI.App;

/// <summary>Eine Schaltfläche der Leiste: angeheftetes Programm, laufende Fenster oder beides.</summary>
public sealed class BarItem
{
    public required string Key { get; init; }
    public PinnedApp? Pin { get; init; }
    public List<AppWindow> Windows { get; } = [];

    public string? AppId => Pin?.Id ?? (Windows.Count > 0 ? AppCatalog.FindFor(Windows[0])?.Id : null);
    public string Name => Pin?.Name ?? (Windows.Count > 0 ? AppCatalog.FindFor(Windows[0])?.Name ?? FileName(Windows[0]) : "");

    private static string FileName(AppWindow w)
    {
        try { if (w.ExePath is { } path && System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } text) return text; }
        catch (IOException) { }
        return w.ExePath is { } exe ? Path.GetFileNameWithoutExtension(exe) : w.Title;
    }
}

/// <summary>Verwaltet je Monitor eine Leiste und führt angeheftete Programme mit offenen Fenstern zusammen.</summary>
public sealed class TaskbarManager
{
    private readonly VortexHost _host;
    private readonly List<TaskbarWindow> _bars = [];
    private bool _attached;

    public List<BarItem> Items { get; private set; } = [];
    public PreviewWindow? Preview { get; private set; }

    public TaskbarManager(VortexHost host) => _host = host;

    public void Open()
    {
        foreach (var bar in _bars) bar.CloseForGood();
        _bars.Clear();
        Preview ??= new PreviewWindow(_host);
        UpdateItems();
        foreach (var monitor in (_host.Preview ? _host.Desktop.Windows.Select(w => w.Monitor).ToList() : DesktopManager.EnabledMonitors(_host)).Where(m => m.IsPrimary || _host.Settings.Current.Monitors.TaskbarOnAll))
        {
            var bar = new TaskbarWindow(_host, monitor);
            if (_host.Preview) bar.Owner = _host.Desktop.Windows.First(w => w.Monitor == monitor);
            _bars.Add(bar);
            bar.Present();
        }
        AttachTray();
        if (_attached) return;
        _attached = true;
        _host.Windows.Changed += OnWindowsChanged;
        _host.Windows.ForegroundChanged += OnForeground;
        AppCatalog.Updated += OnCatalog;
        if (AppCatalog.Apps.Count > 0) OnCatalog();
    }

    public void Close()
    {
        if (_attached)
        {
            _attached = false;
            _host.Windows.Changed -= OnWindowsChanged;
            _host.Windows.ForegroundChanged -= OnForeground;
            AppCatalog.Updated -= OnCatalog;
        }
        Preview?.CloseForGood();
        Preview = null;
        foreach (var bar in _bars) bar.CloseForGood();
        _bars.Clear();
    }

    public void Refresh()
    {
        UpdateItems();
        foreach (var bar in _bars) bar.Rebuild();
    }

    /// <summary>Wo welches Symbol liegt, für die Fensterbewegung.</summary>
    public IReadOnlyList<WindowMotionService.BarMap> CreateMaps() => [.. _bars.Select(b => b.CreateMap()).OfType<WindowMotionService.BarMap>()];

    public void Pulse(string key, bool opening) { foreach (var bar in _bars) bar.Pulse(key, opening); }

    public void RefreshMotion() { foreach (var bar in _bars) bar.RefreshMotion(); }

    private TrayHost? _tray;

    public void AttachTray()
    {
        if (_tray is not null) _tray.Changed -= OnTray;
        _tray = _host.Tray;
        if (_tray is not null) _tray.Changed += OnTray;
        foreach (var bar in _bars) bar.UpdateTray();
    }

    private void OnTray() => _host.Ui(() => { foreach (var bar in _bars) bar.UpdateTray(); });
    private void OnForeground(IntPtr hwnd) => _host.Ui(() => { foreach (var bar in _bars) bar.UpdateStates(); });

    private void OnWindowsChanged() => _host.Ui(() =>
    {
        UpdateItems();
        foreach (var bar in _bars) bar.UpdateItems();
        Preview?.Validate();
    });

    private void OnCatalog() => _host.Ui(() =>
    {
        Pins.EnsureDefaults(_host.Settings);
        UpdateItems();
        foreach (var bar in _bars) bar.UpdateItems();
    });

    private void UpdateItems()
    {
        var items = _host.Settings.Current.Taskbar.Pinned.Select(p => new BarItem { Key = "pin:" + p.Id, Pin = p }).ToList();
        var windows = _host.Windows.Windows.ToList();
        // Ein Fenster, das gerade in sein Symbol zurückkehrt, behält es bis zur Ankunft.
        var before = Items.SelectMany(i => i.Windows).ToList();
        for (var i = 0; i < before.Count; i++)
        {
            if (!_host.Motion.IsLeaving(before[i].Handle) || windows.Exists(w => w.Handle == before[i].Handle)) continue;
            var next = before.Skip(i + 1).Select(b => windows.FindIndex(w => w.Handle == b.Handle)).FirstOrDefault(at => at >= 0, windows.Count);
            windows.Insert(next, before[i]);
        }
        foreach (var window in windows)
        {
            var target = items.Find(i => i.Pin is not null && AppCatalog.Matches(i.Pin.Id, window)) ?? items.Find(i => i.Pin is null && i.Key == window.GroupKey);
            if (target is null) items.Add(target = new BarItem { Key = window.GroupKey });
            target.Windows.Add(window);
        }
        Items = items;
    }

    /// <summary>Win+1 … Win+9</summary>
    public void ActivateItem(int index)
    {
        if (index < Items.Count) Activate(Items[index]);
    }

    public void Activate(BarItem item)
    {
        Preview?.Dismiss();
        if (item.Windows.Count == 0) { Launch(item); return; }
        var foreground = Native.GetForegroundWindow();
        var current = item.Windows.FindIndex(w => w.Handle == foreground);
        if (item.Windows.Count == 1)
        {
            if (current == 0 && !item.Windows[0].IsMinimized) _host.Motion.Minimize(foreground);
            else _host.Motion.Activate(item.Windows[0].Handle);
            return;
        }
        _host.Motion.Activate(item.Windows[(current + 1) % item.Windows.Count].Handle);
    }

    public void Launch(BarItem item, bool asAdmin = false)
    {
        var id = item.AppId ?? item.Windows.FirstOrDefault()?.ExePath;
        if (id is null) return;
        // Windows lässt neue Fenster nur nach vorn, wenn der startende Prozess selbst vorn ist (wichtig bei Win+Zahl).
        _host.Desktop.Focus();
        Native.AllowSetForegroundWindow(uint.MaxValue);
        _host.Motion.Launching(item.Key);
        Launcher.StartId(id, item.Name, asAdmin);
    }

    public void MovePin(PinnedApp pin, PinnedApp target)
    {
        var pins = _host.Settings.Current.Taskbar.Pinned;
        int from = pins.IndexOf(pin), to = pins.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return;
        _host.Settings.Update(SettingsSection.None, _ => { pins.RemoveAt(from); pins.Insert(to, pin); });
        UpdateItems();
        foreach (var bar in _bars) bar.UpdateItems();
    }
}

/// <summary>Anheften in Leiste und Startmenü. Listen ändern sich nur in Update, weil im Hintergrund gespeichert wird.</summary>
public static class Pins
{
    private static readonly string[] BarDefaults = ["Explorer", "Datei-Explorer", "File Explorer", "Google Chrome", "Firefox", "Microsoft Edge", "Spotify", "Discord", "Steam"];
    private static readonly string[] MenuDefaults =
    [
        "Explorer", "Datei-Explorer", "File Explorer", "Google Chrome", "Firefox", "Opera GX Browser", "Microsoft Edge", "Discord", "Spotify", "Steam", "WhatsApp", "Telegram Desktop", "Visual Studio Code",
        "Notepad++", "Epic Games Launcher", "OBS Studio", "Einstellungen", "Settings", "Rechner", "Calculator", "Paint", "Editor", "Notepad", "Fotos", "Photos", "Microsoft Store", "Terminal", "Snipping Tool",
    ];

    /// <summary>Füllt beim ersten Start mit Programmen, die wirklich installiert sind.</summary>
    public static void EnsureDefaults(SettingsService settings)
    {
        if (AppCatalog.Apps.Count == 0) return;
        if (!settings.Current.Taskbar.PinsInitialized)
        {
            settings.Update(SettingsSection.None, s => (s.Taskbar.PinsInitialized, s.Taskbar.Pinned) = (true, Pick(BarDefaults, 6)));
        }
        if (!settings.Current.StartMenu.PinsInitialized)
        {
            settings.Update(SettingsSection.None, s => (s.StartMenu.PinsInitialized, s.StartMenu.Pinned) = (true, Pick(MenuDefaults, 15)));
        }
    }

    private static List<PinnedApp> Pick(string[] names, int max) => names
        .Select(n => AppCatalog.Apps.FirstOrDefault(a => a.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
        .Where(a => a is not null).DistinctBy(a => a!.Id).Take(max).Select(a => new PinnedApp { Id = a!.Id, Name = a.Name }).ToList();

    public static bool Contains(List<PinnedApp> list, string id) => list.Any(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static void Toggle(SettingsService settings, SettingsSection section, List<PinnedApp> list, string id, string name)
    {
        settings.Update(section, _ => { if (list.RemoveAll(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) == 0) list.Add(new PinnedApp { Id = id, Name = name }); });
    }

    public static void Shift(SettingsService settings, SettingsSection section, List<PinnedApp> list, PinnedApp pin, int by)
    {
        var index = list.IndexOf(pin);
        if (index < 0 || index + by < 0 || index + by >= list.Count) return;
        settings.Update(section, _ => { list.RemoveAt(index); list.Insert(index + by, pin); });
    }
}
