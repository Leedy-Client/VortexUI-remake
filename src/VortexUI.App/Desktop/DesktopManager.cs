namespace VortexUI.App;

/// <summary>Verwaltet je Monitor ein Desktop-Fenster und verteilt Layout- und Hintergrundänderungen.</summary>
public sealed class DesktopManager
{
    private readonly VortexHost _host;
    private readonly List<DesktopWindow> _windows = [];
    private bool _attached;

    public bool EditMode { get; private set; }
    public IReadOnlyList<DesktopWindow> Windows => _windows;

    public DesktopManager(VortexHost host)
    {
        _host = host;
        host.Wallpaper.Changed += () => { foreach (var w in _windows) w.LoadWallpaper(); };
    }

    public static List<MonitorDevice> EnabledMonitors(VortexHost host)
    {
        var all = Monitors.GetAll();
        var enabled = all.Where(m => m.IsPrimary || !host.Settings.Current.Monitors.Disabled.Contains(m.Key)).ToList();
        return enabled.Count > 0 ? enabled : all;
    }

    /// <summary>Simulierte Monitore für den Vorschaumodus: verkleinerte Fenster statt des ganzen Schirms.</summary>
    private static List<MonitorDevice> PreviewMonitors(int count)
    {
        var real = Monitors.GetAll().First();
        var list = new List<MonitorDevice>();
        for (var i = 0; i < count; i++)
        {
            int w = (int)(1600 * real.Scale) - i * 240, h = (int)(900 * real.Scale) - i * 60, x = real.Bounds.Left + 120 + i * 180, y = real.Bounds.Top + 90 + i * 120;
            list.Add(new MonitorDevice(0, $@"\\.\DISPLAY{i + 1}", $"vorschau-{i + 1}", $"Vorschau {i + 1}", new RECT(x, y, x + w, y + h), new RECT(x, y, x + w, y + h), i == 0, real.Scale));
        }
        return list;
    }

    private int _preview;

    public void Open(int preview = 0)
    {
        if (preview > 0) _preview = preview;
        var old = _windows.ToList();
        _windows.Clear();
        foreach (var monitor in _host.Preview ? PreviewMonitors(_preview) : EnabledMonitors(_host))
        {
            var window = new DesktopWindow(_host, monitor);
            _windows.Add(window);
            window.Present();
        }
        foreach (var window in old) window.CloseForGood(); // Erst danach schließen: Windows blitzt sonst kurz durch.
        if (EditMode) SetEditMode(true);
        if (!_attached)
        {
            _attached = true;
            _host.Windows.Changed += OnWindowsChanged;
            _host.Windows.ForegroundChanged += OnForeground;
        }
    }

    public void Close()
    {
        if (_attached)
        {
            _attached = false;
            _host.Windows.Changed -= OnWindowsChanged;
            _host.Windows.ForegroundChanged -= OnForeground;
        }
        EditMode = false;
        foreach (var window in _windows) window.CloseForGood();
        _windows.Clear();
    }

    public void Refresh(SettingsSection section)
    {
        foreach (var window in _windows)
        {
            if (section.HasFlag(SettingsSection.Layouts)) window.LoadWidgets();
            window.ApplySettings();
        }
    }

    public void SetEditMode(bool on)
    {
        EditMode = on;
        foreach (var window in _windows) window.SetEditMode(on);
        if (on) Focus();
    }

    public void Focus()
    {
        if (_windows.FirstOrDefault() is not { } primary) return;
        WindowActions.ForceForeground(primary.Handle);
        System.Windows.Input.Keyboard.Focus(primary); // Damit Esc ankommt.
    }

    public void ShowToast(string text, double seconds = 1.8)
    {
        foreach (var window in _windows) window.ShowToast(text, seconds);
    }

    public void RaiseAboveShell()
    {
        foreach (var window in _windows) window.RaiseAboveShell();
    }

    private void OnForeground(IntPtr hwnd)
    {
        // Win+D über andere Wege (Geste, Peek) hebt die originale Desktop-Ebene an. VortexUI legt sich wieder darüber.
        if (!_host.Preview && Native.ClassName(hwnd) is "Progman" or "WorkerW") _host.Ui(RaiseAboveShell);
        OnWindowsChanged();
    }

    /// <summary>Ist ein Desktop vollständig verdeckt, ruhen Animationen und Messungen.</summary>
    private void OnWindowsChanged()
    {
        var windows = _host.Windows.Windows;
        _host.Ui(() =>
        {
            var allCovered = _windows.Count > 0;
            foreach (var desktop in _windows)
            {
                if (_host.Preview) { allCovered &= desktop.IsCovered; continue; }
                var covered = windows.Any(w => !w.IsMinimized && Native.MonitorFromWindow(w.Handle, 2) == desktop.Monitor.Handle
                    && (Native.IsZoomed(w.Handle) || WindowActions.IsFullscreen(w.Handle, desktop.Monitor.Bounds)));
                desktop.SetCovered(covered);
                allCovered &= covered;
            }
            _host.Metrics.Paused = allCovered && _host.Settings.Current.Animations.PauseWhenCovered;
            var front = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(front, out var pid);
            _host.Video.SetFullscreen(pid != Environment.ProcessId && Monitors.GetAll().Any(m => WindowActions.IsFullscreen(front, m.Bounds)));
        });
    }

    // ---------------------------------------------------------------- Widgets

    public void AddWidget(string type, DesktopWindow? target = null, IReadOnlyDictionary<string, string>? options = null)
    {
        if (WidgetRegistry.Find(type) is { } info) AddWidget(options is null ? info : info with { Preset = options }, target);
    }

    public void AddWidget(WidgetInfo info, DesktopWindow? target = null)
    {
        var window = target ?? _windows.FirstOrDefault();
        var key = window is null || window.Monitor.IsPrimary ? WidgetInstance.PrimaryMonitor : window.Monitor.Key;
        double w = window?.Monitor.WidthDip ?? 2560, h = window?.Monitor.HeightDip ?? 1440;
        var area = Placement.FreeArea(_host.Settings.Current.Taskbar, new Box(0, 0, w, h));
        var occupied = _host.Settings.Layouts.Active.Widgets.Where(x => x.Visible && x.Monitor == key).ToList();
        var spot = LayoutMath.FindFreeSpot(info.Width, info.Height, LayoutMath.Arrange(occupied, w, h, area), area);
        _host.Settings.UpdateLayouts(l => l.Active.Widgets.Add(new WidgetInstance
        {
            Type = info.Type, Monitor = key, X = spot.X, Y = spot.Y, Width = info.Width, Height = info.Height, RefWidth = w, RefHeight = h,
            Options = info.Preset is null ? [] : new(info.Preset),
        }));
    }

    public void RemoveWidget(WidgetInstance instance, bool ask = true)
    {
        var name = WidgetRegistry.For(_host, instance)?.Name ?? "Widget";
        var hasContent = instance.Options.GetValueOrDefault("text") is { Length: > 0 } || instance.Options.GetValueOrDefault("items") is { Length: > 2 };
        if (ask && hasContent && !VxDialog.Confirm($"{name} entfernen?", "Der gespeicherte Inhalt dieses Widgets geht dabei verloren. Ausblenden behält ihn.", "Entfernen", danger: true)) return;
        _host.Settings.UpdateLayouts(l => l.Active.Widgets.RemoveAll(w => w.Id == instance.Id));
        // Ein dupliziertes Layout teilt sich den Timer, dann bleibt er bestehen.
        var timer = instance.Options.GetValueOrDefault("timer");
        if (timer is not null && _host.Settings.Layouts.Layouts.SelectMany(l => l.Widgets).All(w => w.Options.GetValueOrDefault("timer") != timer)) _host.Timers.Remove(timer);
    }

    public WidgetHost? FindHost(string id) => _windows.Select(w => w.FindWidget(id)).FirstOrDefault(w => w is not null);

    public void SetVisible(WidgetInstance instance, bool visible) => _host.Settings.UpdateLayouts(_ => instance.Visible = visible);

    // ---------------------------------------------------------------- Layouts

    public void SwitchLayout(string id) => _host.Settings.UpdateLayouts(l => l.ActiveId = id);

    public void NewLayout(bool duplicate)
    {
        var active = _host.Settings.Layouts.Active;
        var name = VxDialog.Prompt(duplicate ? "Layout duplizieren" : "Neues Layout", "Wie soll das Layout heißen?", duplicate ? active.Name + " Kopie" : "Mein Layout");
        if (name is null) return;
        _host.Settings.UpdateLayouts(l =>
        {
            var layout = duplicate ? active.Duplicate(name) : new DesktopLayout { Name = name };
            l.Layouts.Add(layout);
            l.ActiveId = layout.Id;
        });
        if (!duplicate && _host.HasDesktop) SetEditMode(true);
    }

    public void RenameLayout(DesktopLayout layout)
    {
        if (VxDialog.Prompt("Layout umbenennen", "Neuer Name:", layout.Name) is { } name) _host.Settings.UpdateLayouts(_ => layout.Name = name);
    }

    public void DeleteLayout(DesktopLayout layout)
    {
        if (_host.Settings.Layouts.Layouts.Count < 2) { VxDialog.Info("Nicht möglich", "Mindestens ein Layout muss bestehen bleiben."); return; }
        if (!VxDialog.Confirm("Layout löschen?", $"„{layout.Name}“ und seine {layout.Widgets.Count} Widgets werden gelöscht.", "Löschen", danger: true)) return;
        _host.Settings.UpdateLayouts(l => l.Layouts.Remove(layout));
    }

    public IEnumerable<MenuItem> LayoutMenu()
    {
        var layouts = _host.Settings.Layouts;
        foreach (var layout in layouts.Layouts)
        {
            var item = Ui.MenuItem(layout.Name, null, () => SwitchLayout(layout.Id));
            item.IsChecked = layout.Id == layouts.ActiveId;
            yield return item;
        }
        yield return Ui.MenuItem("Neues leeres Layout …", "\uE710", () => NewLayout(false));
        yield return Ui.MenuItem("Aktuelles duplizieren …", "\uE8C8", () => NewLayout(true));
        yield return Ui.MenuItem("Umbenennen …", "\uE8AC", () => RenameLayout(layouts.Active));
        yield return Ui.MenuItem("Aktuelles löschen …", "\uE74D", () => DeleteLayout(layouts.Active), enabled: layouts.Layouts.Count > 1);
    }

    public IEnumerable<MenuItem> AddWidgetMenu(DesktopWindow? target) =>
        WidgetRegistry.Library(_host).GroupBy(info => info.Category).OrderBy(g => g.Key).Select(group =>
        {
            var item = Ui.MenuItem(WidgetRegistry.CategoryName(group.Key), WidgetRegistry.CategoryGlyph(group.Key), null);
            foreach (var info in group) item.Items.Add(Ui.MenuItem(info.Name, info.Glyph, () => AddWidget(info, target)));
            return item;
        }).Append(Ui.MenuItem("Bibliothek und Suche …", "\uE721", () => _host.ShowSettings("widgets")));
}
