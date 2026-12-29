namespace VortexUI.App;

/// <summary>Verwaltet je Monitor eine Leiste und führt angeheftete Programme mit offenen Fenstern zusammen.</summary>
public sealed class TaskbarManager
{
    private readonly VortexHost _host;
    private readonly List<IBar> _bars = [];
    private (BarKind, bool) _shape;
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
        var config = _host.Settings.Current.Taskbar;
        _shape = (config.Kind, config.TopBar);
        foreach (var monitor in (_host.Preview ? _host.Desktop.Windows.Select(w => w.Monitor).ToList() : DesktopManager.EnabledMonitors(_host)).Where(m => m.IsPrimary || _host.Settings.Current.Monitors.TaskbarOnAll))
        {
            // Die obere Leiste zuerst: Sie meldet ihren Platz an, bevor die andere darunter anfängt.
            Window[] bars = [.. config.TopBar ? [new TaskbarWindow(_host, monitor, top: true)] : Array.Empty<Window>(), config.Kind == BarKind.Dock ? new DockWindow(_host, monitor) : new TaskbarWindow(_host, monitor)];
            foreach (var bar in bars)
            {
                if (_host.Preview) bar.Owner = _host.Desktop.Windows.First(w => w.Monitor == monitor);
                _bars.Add((IBar)bar);
                ((IBar)bar).Present();
            }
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
        var config = _host.Settings.Current.Taskbar;
        if (_bars.Count > 0 && _shape != (config.Kind, config.TopBar)) { Open(); return; }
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
        var windows = _host.Windows.Windows.ToList();
        // Ein Fenster, das gerade in sein Symbol zurückkehrt, behält es bis zur Ankunft.
        var before = Items.SelectMany(i => i.Windows).ToList();
        for (var i = 0; i < before.Count; i++)
        {
            if (!_host.Motion.IsLeaving(before[i].Handle) || windows.Exists(w => w.Handle == before[i].Handle)) continue;
            var next = before.Skip(i + 1).Select(b => windows.FindIndex(w => w.Handle == b.Handle)).FirstOrDefault(at => at >= 0, windows.Count);
            windows.Insert(next, before[i]);
        }
        Items = BarItem.Merge(_host.Settings.Current.Taskbar.Pinned, windows);
    }

    public void Show(AppWindow window) => _host.Motion.Activate(window.Handle);
    public void CloseWindow(AppWindow window) => _host.Motion.Close(window.Handle);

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
        foreach (var bar in _bars) bar.Launching(item.Key);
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
