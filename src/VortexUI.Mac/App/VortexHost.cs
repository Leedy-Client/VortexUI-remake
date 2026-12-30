using Avalonia.Threading;

namespace VortexUI.App;

/// <summary>
/// Hält alle Dienste zusammen. Unter macOS verändert VortexUI nichts am System außer dem automatischen Ausblenden des Docks:
/// Eigene Fenster liegen über dem Schreibtisch, beim Beenden ist alles wie vorher. Ein Wächterprozess ist deshalb nicht nötig.
/// </summary>
public sealed class VortexHost
{
    public static VortexHost Current { get; private set; } = null!;

    private readonly VortexApp _app;
    private readonly DispatcherTimer _displayTimer;
    private readonly Hotkeys _hotkeys = new();
    private bool _active, _servicesStarted, _exiting;
    private SettingsWindow? _settingsWindow;
    private BuilderWindow? _builder;
    private StatusIcon? _status;
    private List<IntPtr> _hiddenByUs = [];

    public SettingsService Settings { get; } = new();
    public ThemeService Theme { get; }
    public WallpaperService Wallpaper { get; }
    public IconService Icons { get; } = new();
    public Ticker Ticker { get; } = new();
    public ClipboardService Clips { get; } = new();
    public AudioService Audio { get; private set; } = null!;
    public MediaService Media { get; } = new();
    public MetricsService Metrics { get; } = new();
    public WindowTracker Windows { get; private set; } = null!;
    public VideoService Video { get; }
    public WebService Web { get; } = new();
    public TimerService Timers { get; }
    public LyricsService Lyrics { get; }
    public SteamService Steam { get; }
    public DiscordService Discord { get; }
    public CustomWidgetStore CustomWidgets { get; } = new();
    public BrandService Brand { get; }
    public UpdateService Updates { get; }
    public UsageService Usage { get; }
    public AppearanceService Appearance { get; } = new();
    public DesktopManager Desktop { get; }
    public DockManager Bars { get; }
    public StartMenuWindow? Menu { get; private set; }
    public Dispatcher Dispatcher => Dispatcher.UIThread;
    public bool IsActive => _active;
    /// <summary>Vorschau: Der Desktop läuft in normalen Fenstern, der Schreibtisch bleibt sichtbar.</summary>
    public bool Preview { get; private set; }
    /// <summary>Ob es gerade einen VortexUI-Desktop gibt, echt oder als Vorschau.</summary>
    public bool HasDesktop => _active || Preview;
    private (long Time, bool Value) _reduce = (long.MinValue / 2, false);

    /// <summary>Im Akkubetrieb verzichtet die automatische Qualität auf teure Zierde.</summary>
    public bool ReduceEffects
    {
        get
        {
            if (Settings.Current.Animations.Performance) return true;
            if (Settings.Current.Theme.Glass.Quality != GlassQuality.Auto || !Settings.Current.Animations.PauseOnBattery) return false;
            if (Environment.TickCount64 - _reduce.Time > 15_000) _reduce = (Environment.TickCount64, BatteryState.Read() is { Present: true, OnAc: false });
            return _reduce.Value;
        }
    }

    public bool IsSaving => Settings.Current.Theme.Glass.Quality == GlassQuality.Reduced || ReduceEffects;
    public bool IsEditing => _builder is not null || Desktop.EditMode || _settingsWindow is { IsVisible: true };

    public event Action? ActiveChanged;
    /// <summary>Das Startmenü wurde geöffnet oder geschlossen.</summary>
    public event Action? MenuToggled;
    internal void OnMenuToggled() { if (Menu is { IsOpen: false }) _menuClosed = Environment.TickCount64; MenuToggled?.Invoke(); }
    private long _menuClosed;

    public VortexHost(VortexApp app)
    {
        Current = this;
        _app = app;
        Theme = new ThemeService(Settings, (ResourceDictionary)app.Resources);
        Wallpaper = new WallpaperService(this);
        Video = new VideoService(this);
        Timers = new TimerService(this);
        Lyrics = new LyricsService(this);
        Steam = new SteamService(this);
        Discord = new DiscordService(this);
        Brand = new BrandService(this);
        Updates = new UpdateService(this);
        Usage = new UsageService(this);
        Desktop = new DesktopManager(this);
        Bars = new DockManager(this);
        _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _displayTimer.Tick += (_, _) => OnDisplaysSettled();
        Settings.Changed += OnSettingsChanged;
        Launcher.Failed += (name, message) => Ui(() => VxDialog.Info("Start nicht möglich", $"„{name}“ konnte nicht gestartet werden.\n\n{message}"));
    }

    public void Ui(Action action) => Dispatcher.BeginInvoke(action);

    /// <summary>Fläche eines Monitors ohne die Menüleiste von macOS, relativ zu seiner linken oberen Ecke.</summary>
    public Box AreaOf(MonitorDevice m) => new Box(0, 0, m.WidthDip, m.HeightDip).Below(Preview ? 0 : m.Free.Y - m.Origin.Y);

    // ---------------------------------------------------------------- Start

    public void Start(StartOptions options)
    {
        var safe = options.Safe || Settings.Current.Recovery.SafeStartNext || !options.Activate && CrashHistory.ShouldForceSafeMode();
        if (Settings.Current.Recovery.SafeStartNext) Settings.Update(SettingsSection.Recovery, s => s.Recovery.SafeStartNext = false);
        SystemDock.Restore(); // Rest einer abgestürzten Sitzung.
        Theme.Apply();
        Preview = options.Preview > 0;
        var wantsDesktop = !Preview && !safe && !options.NoActivate && (options.Activate || options.Autostart || Settings.Current.General.ActivateOnStart);
        if (Updates.Begin(options, wantsDesktop)) return;
        if (!safe) Usage.Begin();
        if (Preview)
        {
            StartServices();
            Desktop.Open(options.Preview);
            Bars.Open();
            if (options.Page is not null) ShowSettings(options.Page);
            Log.Info("Vorschaumodus, der Schreibtisch bleibt unverändert.");
            return;
        }
        _status = new StatusIcon(this);
        if (safe) ShowSettings("recovery", "Sicherer Startmodus: Der Schreibtisch bleibt unverändert, bis du VortexUI selbst aktivierst.");
        else if (wantsDesktop) Activate();
        else ShowSettings(options.Page);
    }

    private void StartServices()
    {
        if (_servicesStarted) return;
        _servicesStarted = true;
        Audio = new AudioService();
        Windows = new WindowTracker();
        _ = Media.StartAsync();
        Timers.Start();
        Ticker.Tick += Theme.FollowClock;
        _ = AppCatalog.RefreshAsync();
        if (Monitors.Source() is { } screens) screens.Changed += (_, _) => ScheduleDisplayRefresh();
    }

    // ---------------------------------------------------------------- Aktivieren / Zurücknehmen

    public bool Activate()
    {
        if (_active) return true;
        try
        {
            StartServices();
            _active = true;
            if (Settings.Current.Integration.HideSystemDock) SystemDock.Hide();
            Desktop.Open();
            Log.Info("Desktop steht."); // Bleibt der Start hängen, zeigt das Protokoll, wie weit er kam.
            Bars.Open();
            Log.Info("Dock steht.");
            Menu = new StartMenuWindow(this);
            Menu.Prepare();
            ApplyHotkeys();
            Settings.Update(SettingsSection.None, s => s.General.FirstRunDone = true);
            Log.Info("VortexUI ist aktiv.");
            ActiveChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Aktivierung fehlgeschlagen", ex);
            Deactivate();
            VxDialog.Info("Aktivierung fehlgeschlagen", "Der Schreibtisch ist wieder wie vorher.\n\n" + ex.Message);
            return false;
        }
    }

    public void Deactivate()
    {
        if (!_active) return;
        _active = false;
        Safely("Dock von macOS", SystemDock.Restore);
        Safely("Tastenkürzel", () => _hotkeys.SetBindings([]));
        Safely("Startmenü", () => { Menu?.CloseForGood(); Menu = null; });
        Safely("Leiste", Bars.Close);
        Safely("Desktop", Desktop.Close);
        Metrics.Paused = false;
        Log.Info("VortexUI ist inaktiv.");
        ActiveChanged?.Invoke();
    }

    private static void Safely(string what, Action action)
    {
        try { action(); } catch (Exception ex) { Log.Error("Abbau: " + what, ex); }
    }

    public void Exit()
    {
        if (_exiting) return; // Das Schließen des letzten Fensters ruft Exit erneut auf.
        _exiting = true;
        Updates.ConfirmHealth();
        Safely("Builder", () => _builder?.CloseForGood());
        Safely("Einstellungen", () => _settingsWindow?.CloseForGood());
        Deactivate();
        if (Preview) { Safely("Vorschau", Bars.Close); Safely("Vorschau", Desktop.Close); }
        Safely("Menüleistensymbol", () => _status?.Dispose());
        Safely("Tastenkürzel", _hotkeys.Dispose);
        Safely("Updates", Updates.Dispose);
        Safely("Nutzerzahlen", Usage.Dispose);
        Safely("Timer", Timers.Dispose);
        Safely("Steam", Steam.Dispose);
        Safely("Discord", Discord.Dispose);
        Settings.Dispose();
        Metrics.Dispose();
        if (_servicesStarted) { Safely("Programmliste", Windows.Dispose); Safely("Audio", Audio.Dispose); }
        Log.Info("VortexUI beendet.");
        _app.Shutdown();
    }

    // ---------------------------------------------------------------- Tastatur

    private void ApplyHotkeys()
    {
        var h = Settings.Current.Hotkeys;
        var bindings = new List<(Hotkey, Action)>();
        void Bind(string text, Action action)
        {
            if (Hotkey.TryParse(text, out var key) && key.IsSafeGlobal && bindings.All(b => b.Item1 != key)) bindings.Add((key, () => Ui(action)));
        }
        Bind(h.Emergency, Exit);
        Bind(h.StartMenu, () => ToggleMenu(fromKeyboard: true));
        Bind(h.EditMode, () => Desktop.SetEditMode(!Desktop.EditMode));
        Bind(h.NextLayout, NextLayout);
        Bind(h.NextWallpaper, Wallpaper.Next);
        Bind(h.OpenSettings, () => ShowSettings());
        foreach (var taken in _hotkeys.SetBindings(bindings)) Log.Warn($"Tastenkürzel {taken} belegt schon ein anderes Programm.");
    }

    public void ToggleMenu(bool fromKeyboard = false, IntPtr monitor = 0)
    {
        if (!_active || Menu is null) return;
        if (Menu.IsOpen) Menu.Hide(animated: true);
        // Ein Klick aufs Startsymbol nimmt dem offenen Menü den Fokus und schließt es damit schon. Er soll es nicht gleich wieder öffnen.
        else if (fromKeyboard || Environment.TickCount64 - _menuClosed > 600) Menu.Open(monitor);
    }

    // ---------------------------------------------------------------- Aktionen

    public void NextLayout()
    {
        Settings.UpdateLayouts(l => l.ActiveId = l.Next().Id);
        Desktop.ShowToast($"Layout: {Settings.Layouts.Active.Name}");
    }

    /// <summary>Blendet alle Programme aus und beim zweiten Aufruf wieder ein.</summary>
    public void ToggleShowDesktop()
    {
        if (!_active) return;
        var open = Windows.Windows.Where(w => !w.IsMinimized).Select(w => w.Handle).ToList();
        if (open.Count > 0) { _hiddenByUs = open; foreach (var app in open) WindowActions.Minimize(app); Desktop.Focus(); }
        else { foreach (var app in _hiddenByUs) WindowActions.Activate(app); _hiddenByUs = []; }
        Windows.Poke();
    }

    public void ShowSettings(string? page = null, string? notice = null)
    {
        Menu?.Hide(animated: false);
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                UpdateSwitcher();
                if (!HasDesktop && _builder is null) Exit(); // Ohne aktiven Desktop gibt es sonst keine sichtbare Oberfläche mehr.
            };
        }
        UpdateSwitcher();
        _settingsWindow.Navigate(page, notice);
        _settingsWindow.Present();
    }

    /// <summary>Öffnet den Widget-Builder. Ein schon offenes Widget wird vorher geschlossen, mit Rückfrage bei Änderungen.</summary>
    public void OpenBuilder(CustomWidget widget, bool isNew = false)
    {
        Menu?.Hide(animated: false);
        if (_builder is not null && (isNew || _builder.Widget.Id != widget.Id)) { _builder.Close(); if (_builder is not null) return; }
        if (_builder is null)
        {
            _builder = new BuilderWindow(this, widget, isNew);
            _builder.Closed += (_, _) => { _builder = null; UpdateSwitcher(); if (!HasDesktop && _settingsWindow is null) Exit(); };
        }
        UpdateSwitcher();
        _builder.Present();
    }

    /// <summary>
    /// Solange ein normales Fenster offen ist, gehört VortexUI in die Programmumschaltung. Der Desktop allein hat dort nichts zu suchen.
    /// Der Umweg über Ui ist nötig: Beim Start setzt Avalonia die Einstellung noch einmal selbst und würde das Fenster dabei verstecken.
    /// </summary>
    private void UpdateSwitcher() => Ui(() => { if (!_exiting) WindowLayer.ShowInSwitcher(_settingsWindow is not null || _builder is not null); });

    // ---------------------------------------------------------------- Änderungen

    private void OnSettingsChanged(SettingsSection section)
    {
        if (section.HasFlag(SettingsSection.Theme) || section.HasFlag(SettingsSection.Taskbar)) Theme.Apply();
        if ((section & (SettingsSection.Desktop | SettingsSection.Theme)) != 0) { Wallpaper.Apply(); Video.Update(); }
        if (!HasDesktop) return;
        if (_active && section.HasFlag(SettingsSection.Hotkeys)) ApplyHotkeys();
        if (_active && section.HasFlag(SettingsSection.Integration)) { if (Settings.Current.Integration.HideSystemDock) SystemDock.Hide(); else SystemDock.Restore(); }
        if (_active && section.HasFlag(SettingsSection.Monitors)) { Desktop.Open(); Bars.Open(); }
        else if ((section & (SettingsSection.Taskbar | SettingsSection.Theme | SettingsSection.Integration | SettingsSection.Animations)) != 0) Bars.Refresh();
        if ((section & (SettingsSection.Layouts | SettingsSection.Desktop | SettingsSection.Animations | SettingsSection.Theme | SettingsSection.Taskbar)) != 0) Desktop.Refresh(section);
        if ((section & (SettingsSection.StartMenu | SettingsSection.Theme | SettingsSection.Taskbar)) != 0) Menu?.Refresh();
    }

    /// <summary>Farben haben sich ohne Zutun des Benutzers geändert, weil sie dem Hintergrund folgen.</summary>
    public void RefreshTheme()
    {
        Theme.Apply();
        if (HasDesktop) { Desktop.Refresh(SettingsSection.Theme); Bars.Refresh(); }
        Menu?.Refresh();
        _settingsWindow?.RefreshColors();
    }

    public void ScheduleDisplayRefresh() { _displayTimer.Stop(); _displayTimer.Start(); }

    private void OnDisplaysSettled()
    {
        _displayTimer.Stop();
        if (!_active) return;
        Log.Info("Monitorkonfiguration geändert.");
        Wallpaper.Apply(force: true);
        Desktop.Open();
        Bars.Open();
        Menu?.Hide(animated: false);
    }
}

/// <summary>Symbol rechts in der Menüleiste. Ohne Dock-Symbol ist es der feste Weg zu den Einstellungen und zum Beenden.</summary>
public sealed class StatusIcon : IDisposable
{
    private readonly Avalonia.Controls.TrayIcon _icon;
    private readonly NativeMenuItem _toggle;
    private readonly VortexHost _host;

    public StatusIcon(VortexHost host)
    {
        _host = host;
        _toggle = Item("", () => { if (host.IsActive) { host.Deactivate(); host.ShowSettings(); } else host.Activate(); });
        var menu = new NativeMenu();
        foreach (var item in new[] { _toggle, Item("Desktop bearbeiten", () => { if (host.Activate()) host.Desktop.SetEditMode(!host.Desktop.EditMode); }), Item("Einstellungen", () => host.ShowSettings()) }) menu.Add(item);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("VortexUI beenden", host.Exit));
        _icon = new() { ToolTipText = "VortexUI", Menu = menu, IsVisible = true, Icon = new WindowIcon(Path.Combine(AppFiles.Assets, "Mac", "menueleiste.png")) };
        MacOSProperties.SetIsTemplateIcon(_icon, true);
        host.ActiveChanged += Update;
        Update();
    }

    private void Update() => _toggle.Header = _host.IsActive ? "Zu macOS zurückkehren" : "VortexUI aktivieren";

    /// <param name="key">Taste, die zusammen mit Cmd denselben Befehl auslöst.</param>
    public static NativeMenuItem Item(string text, Action click, Avalonia.Input.Key? key = null)
    {
        var item = new NativeMenuItem(text) { Gesture = key is { } k ? new Avalonia.Input.KeyGesture(k, Avalonia.Input.KeyModifiers.Meta) : null };
        item.Click += (_, _) => click();
        return item;
    }

    public void Dispose() { _host.ActiveChanged -= Update; _icon.Dispose(); }
}
