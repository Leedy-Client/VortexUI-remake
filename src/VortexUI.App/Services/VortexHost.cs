using System.Diagnostics;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>
/// Hält alle Dienste zusammen und steuert das Aktivieren und Zurücknehmen der Desktop-Ersetzung.
/// Reihenfolge ist hier Sicherheit: Wächter starten, Zustand sichern, eigene Oberfläche zeigen, erst dann Windows ausblenden.
/// </summary>
public sealed class VortexHost
{
    public static VortexHost Current { get; private set; } = null!;

    private readonly VortexApp _app;
    private readonly GuardLink _guard = new();
    private readonly DispatcherTimer _heartbeatTimer;
    private readonly DispatcherTimer _displayTimer, _guardTimer;
    private EventWaitHandle? _heartbeat, _showEvent, _activateEvent, _exitEvent;
    private Timer? _enforcer;
    private KeyboardHook? _keyboard;
    private volatile bool _active;
    private volatile bool _emergency;
    private bool _servicesStarted, _exiting;
    private SettingsWindow? _settingsWindow;
    private BuilderWindow? _builder;
    private List<IntPtr> _minimizedByUs = [];

    public SettingsService Settings { get; } = new();
    public ThemeService Theme { get; }
    public WallpaperService Wallpaper { get; }
    public IconService Icons { get; } = new();
    public Ticker Ticker { get; } = new();
    public ClipboardService Clips { get; } = new();
    public HotCorners Corners { get; }
    public AudioService Audio { get; private set; } = null!;
    public MediaService Media { get; } = new();
    public MetricsService Metrics { get; } = new();
    public WindowTracker Windows { get; private set; } = null!;
    public TrayHost? Tray { get; private set; }
    public VideoService Video { get; }
    public WebService Web { get; }
    public TimerService Timers { get; }
    public LyricsService Lyrics { get; }
    public LoopbackService Loopback { get; } = new();
    public SteamService Steam { get; }
    public DiscordService Discord { get; }
    public CustomWidgetStore CustomWidgets { get; } = new();
    public BrandService Brand { get; }
    public UpdateService Updates { get; }
    public UsageService Usage { get; }
    public AppearanceService Appearance { get; }
    public WindowMotionService Motion { get; }
    public DesktopManager Desktop { get; }
    public TaskbarManager Bars { get; }
    public StartMenuWindow? Menu { get; private set; }
    public bool SafeMode { get; private set; }
    public Dispatcher Dispatcher => _app.Dispatcher;
    public bool IsActive => _active;
    /// <summary>Vorschau: Der Desktop läuft in normalen Fenstern, Windows bleibt unverändert. Kein Wächter, keine Hooks.</summary>
    public bool Preview { get; private set; }
    /// <summary>Ob es gerade einen VortexUI-Desktop gibt, echt oder als Vorschau.</summary>
    public bool HasDesktop => _active || Preview;
    private (long Time, bool Value) _reduce = (long.MinValue / 2, false);
    /// <summary>Im Akkubetrieb schaltet die automatische Qualität auf die reduzierte Glasdarstellung.</summary>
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

    /// <summary>Bildschirmfläche unter der oberen Leiste, in DIP.</summary>
    public Box AreaOf(MonitorDevice monitor) =>
        new Box(0, 0, monitor.WidthDip, monitor.HeightDip).Below(Settings.Current.Taskbar.TopBar && (monitor.IsPrimary || Settings.Current.Monitors.TaskbarOnAll) ? Placement.TopBarHeight : 0);

    /// <summary>Teure Zierde wie weichgezeichnete Bühnenbilder entfällt.</summary>
    public bool IsSaving => Settings.Current.Theme.Glass.Quality == GlassQuality.Reduced || ReduceEffects;

    /// <summary>Der Benutzer richtet gerade etwas ein und soll nicht durch einen Neustart unterbrochen werden.</summary>
    public bool IsEditing => _builder is not null || Desktop.EditMode || _settingsWindow is { IsVisible: true };

    public event Action? ActiveChanged;
    /// <summary>Das Startmenü wurde geöffnet oder geschlossen.</summary>
    public event Action? MenuToggled;
    internal void OnMenuToggled() => MenuToggled?.Invoke();

    public VortexHost(VortexApp app)
    {
        Current = this;
        _app = app;
        Theme = new ThemeService(Settings, app.Resources);
        Wallpaper = new WallpaperService(this);
        Video = new VideoService(this);
        Web = new WebService(this);
        Timers = new TimerService(this);
        Lyrics = new LyricsService(this);
        Steam = new SteamService(this);
        Discord = new DiscordService(this);
        Brand = new BrandService(this);
        Updates = new UpdateService(this);
        Usage = new UsageService(this);
        Appearance = new AppearanceService(this);
        Desktop = new DesktopManager(this);
        Bars = new TaskbarManager(this);
        Motion = new WindowMotionService(this);
        Corners = new HotCorners(this);
        _heartbeatTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Input, (_, _) => _heartbeat?.Set(), Dispatcher);
        _displayTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Normal, (_, _) => OnDisplaysSettled(), Dispatcher) { IsEnabled = false };
        // Ein Regler ändert Werte im Dutzend, der Wächter soll dafür nur einmal neu starten.
        _guardTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Normal, (_, _) => { _guardTimer!.Stop(); if (_active) _guard.Restart(Settings); }, Dispatcher) { IsEnabled = false };
        Settings.Changed += OnSettingsChanged;
        Launcher.Failed += (name, message) => Ui(() => VxDialog.Info("Start nicht möglich", $"„{name}“ konnte nicht gestartet werden.\n\n{message}"));
    }

    public void Ui(Action action) => Dispatcher.BeginInvoke(action);

    // ---------------------------------------------------------------- Start

    public void Start(StartOptions options)
    {
        var shiftHeld = (Native.GetAsyncKeyState(0x10) & 0x8000) != 0;
        SafeMode = options.Safe || shiftHeld || Settings.Current.Recovery.SafeStartNext || !options.Activate && CrashHistory.ShouldForceSafeMode();
        if (Settings.Current.Recovery.SafeStartNext) Settings.Update(SettingsSection.Recovery, s => s.Recovery.SafeStartNext = false);

        Theme.Apply();
        Task.Run(() => { WindowVeil.RevealStrays(); WindowStyler.RestoreFromJournal(); }); // Reste einer abgestürzten Sitzung, falls der Wächter sie nicht mehr aufräumen konnte.
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Ipc.ShowEvent);
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Ipc.ActivateEvent);
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Ipc.ExitEvent);
        ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => Ui(() => ShowSettings()), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_activateEvent, (_, _) => Ui(() => Activate()), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_exitEvent, (_, _) => { Log.Info("Beenden von außen angefordert."); Ui(Exit); }, null, -1, true);

        var wantsDesktop = options.Preview > 0 || !SafeMode && !options.NoActivate && (options.Activate || options.Autostart || Settings.Current.General.ActivateOnStart);
        Preview = options.Preview > 0;
        if (Updates.Begin(options, wantsDesktop)) return;
        if (!SafeMode) Usage.Begin();

        if (options.Preview > 0)
        {
            StartServices();
            Desktop.Open(options.Preview);
            Bars.Open();
            Appearance.AllowInPreview = options.Designs;
            Appearance.Refresh();
            Motion.Refresh();
            if (options.Page is not null) ShowSettings(options.Page);
            Log.Info("Vorschaumodus, Windows bleibt unverändert.");
            return;
        }
        if (SafeMode)
        {
            Log.Info("Sicherer Startmodus.");
            ShowSettings("recovery", options.Recovered
                ? "VortexUI wurde unerwartet beendet. Deine Windows-Oberfläche wurde wiederhergestellt."
                : "Sicherer Startmodus: Windows bleibt unverändert, bis du VortexUI selbst aktivierst.");
            return;
        }
        if (wantsDesktop) Activate();
        else ShowSettings();
    }

    private void StartServices()
    {
        if (_servicesStarted) return;
        _servicesStarted = true;
        Audio = new AudioService();
        Windows = new WindowTracker();
        Windows.TaskbarShown += () => { if (_active && !_emergency) ExplorerTaskbar.HideWindowsOnly(); };
        _ = Media.StartAsync();
        Timers.Start();
        Ticker.Tick += Theme.FollowClock;
        _ = AppCatalog.RefreshAsync();
        SystemEvents.DisplaySettingsChanged += (_, _) => Ui(ScheduleDisplayRefresh);
    }

    // ---------------------------------------------------------------- Aktivieren / Zurücknehmen

    public bool Activate()
    {
        if (_active) return true;
        if (!ExplorerTaskbar.ExplorerIsShell())
        {
            VxDialog.Info("Aktivierung nicht möglich", "Der Windows-Explorer läuft gerade nicht als Shell. VortexUI braucht ihn als Rückfallebene und bleibt deshalb inaktiv.");
            return false;
        }
        try
        {
            _heartbeat ??= new EventWaitHandle(true, EventResetMode.AutoReset, Ipc.HeartbeatEvent(Environment.ProcessId));
            _heartbeat.Set();
            _heartbeatTimer.Start();
            if (!_guard.Start())
            {
                VxDialog.Info("Aktivierung nicht möglich", "Der Wächter (VortexGuard.exe) konnte nicht gestartet werden. Ohne ihn wäre die automatische Wiederherstellung nicht gesichert, deshalb bleibt Windows unverändert.");
                return false;
            }
            StartServices();
            SessionState.Begin(Environment.ProcessId, ExplorerTaskbar.GetState());
            _emergency = false;
            _active = true;

            Desktop.Open();
            Bars.Open();
            Menu = new StartMenuWindow(this);
            Menu.Prepare();
            ExplorerTaskbar.Hide();
            _enforcer = new Timer(_ => { if (_active && !_emergency) ExplorerTaskbar.HideWindowsOnly(); }, null, 1500, 1500);
            ApplyTray();
            StartKeyboard();
            Settings.Update(SettingsSection.None, s => s.General.FirstRunDone = true);
            Appearance.Refresh();
            Motion.Refresh();
            Corners.Refresh();
            Log.Info("VortexUI ist aktiv.");
            ActiveChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Aktivierung fehlgeschlagen", ex);
            _active = true; // Damit Deactivate auch einen halb aufgebauten Zustand abräumt.
            Deactivate();
            VxDialog.Info("Aktivierung fehlgeschlagen", "Windows wurde wiederhergestellt.\n\n" + ex.Message);
            return false;
        }
    }

    public void Deactivate()
    {
        if (!_active) return;
        _active = false;
        Safely("Tastatur", () => { _keyboard?.Dispose(); _keyboard = null; });
        Safely("Taskleiste", () => ExplorerTaskbar.Restore());
        Safely("Fensterbewegung", Motion.Stop);
        Safely("App-Designs", Appearance.Stop);
        Safely("Enforcer", () => { _enforcer?.Dispose(); _enforcer = null; });
        Safely("Infobereich", () => { Tray?.Dispose(); Tray = null; });
        Safely("Startmenü", () => { Menu?.CloseForGood(); Menu = null; });
        Safely("Leiste", Bars.Close);
        Safely("Desktop", Desktop.Close);
        Metrics.Paused = false;
        Corners.Refresh();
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
        Safely("Builder", () => _builder?.CloseForGood());
        _settingsWindow?.CloseForGood();
        Deactivate();
        if (Preview) { Safely("Vorschau", Bars.Close); Safely("Vorschau", Desktop.Close); }
        _guard.Release();
        Safely("Fensterbewegung", Motion.Stop);
        Safely("App-Designs", Appearance.Stop);
        Safely("Updates", Updates.Dispose);
        Safely("Nutzerzahlen", Usage.Dispose);
        Safely("Timer", Timers.Dispose);
        Safely("Steam", Steam.Dispose);
        Safely("Discord", Discord.Dispose);
        Safely("Visualizer", Loopback.Dispose);
        Settings.Dispose();
        Metrics.Dispose();
        if (_servicesStarted) { Safely("Fensterliste", Windows.Dispose); Safely("Audio", Audio.Dispose); }
        Log.Info("VortexUI beendet.");
        _app.Shutdown();
    }

    /// <summary>
    /// Läuft im Hook-Thread und wartet daher nicht auf die Oberfläche: Taskleiste sofort zurück, dann geordnet
    /// beenden, notfalls nach vier Sekunden hart. Unabhängig davon reagiert auch der Wächter auf dieselbe Taste.
    /// </summary>
    private void Emergency()
    {
        _emergency = true;
        Log.Warn("Notfall-Tastenkombination (VortexUI).");
        ExplorerTaskbar.ShowWindowsOnly();
        Ui(Exit);
        Task.Run(async () =>
        {
            await Task.Delay(4000);
            ExplorerTaskbar.Restore();
            Environment.Exit(0);
        });
    }

    // ---------------------------------------------------------------- Tastatur

    private void StartKeyboard()
    {
        _keyboard = new KeyboardHook
        {
            WinTapped = () => Dispatcher.BeginInvoke(DispatcherPriority.Send, () => ToggleMenu(fromKeyboard: true)),
        };
        ApplyHotkeys();
    }

    private void ApplyHotkeys()
    {
        if (_keyboard is null) return;
        var h = Settings.Current.Hotkeys;
        var bindings = new List<(Hotkey, Action)>();
        void Bind(string text, Action action)
        {
            if (Hotkey.TryParse(text, out var key) && key.IsSafeGlobal && bindings.All(b => b.Item1 != key)) bindings.Add((key, action));
        }
        Bind(h.Emergency, Emergency);
        Bind(h.EditMode, () => Ui(() => Desktop.SetEditMode(!Desktop.EditMode)));
        Bind(h.NextLayout, () => Ui(NextLayout));
        Bind(h.NextWallpaper, () => Ui(() => Wallpaper.Next()));
        Bind(h.OpenSettings, () => Ui(() => ShowSettings()));
        _keyboard.SetBindings(bindings);
        _keyboard.WinTapped = h.WinKeyOpensMenu ? () => Dispatcher.BeginInvoke(DispatcherPriority.Send, () => ToggleMenu(fromKeyboard: true)) : null;
        _keyboard.ShowDesktop = h.WinDShowsDesktop ? () => Ui(ToggleShowDesktop) : null;
        _keyboard.WinDigit = h.WinDigitsLaunchPins ? digit =>
        {
            if (digit > Settings.Current.Taskbar.Pinned.Count) return false;
            Ui(() => Bars.ActivateItem(digit - 1));
            return true;
        } : null;
        _keyboard.AltF4 = Motion.BeforeAltF4;
        _keyboard.InterceptWin = true;
    }

    public void ToggleMenu(bool fromKeyboard = false, IntPtr monitor = 0)
    {
        if (!_active || Menu is null) return;
        if (Menu.IsOpen) Menu.Hide(animated: true);
        else Menu.Open(monitor != 0 ? monitor : 0);
    }

    // ---------------------------------------------------------------- Aktionen

    public void NextLayout()
    {
        Settings.UpdateLayouts(l => l.ActiveId = l.Next().Id);
        Desktop.ShowToast($"Layout: {Settings.Layouts.Active.Name}");
    }

    /// <summary>
    /// Eigenes "Desktop anzeigen". Win+D von Windows würde die originale Desktop-Ebene über den VortexUI-Desktop heben.
    /// </summary>
    public void ToggleShowDesktop()
    {
        if (!_active) return;
        var open = Windows.Windows.Where(w => !w.IsMinimized && Native.IsWindowVisible(w.Handle)).Select(w => w.Handle).ToList();
        if (open.Count > 0)
        {
            _minimizedByUs = open;
            foreach (var hwnd in open) WindowActions.Minimize(hwnd);
            Desktop.Focus();
        }
        else
        {
            for (var i = _minimizedByUs.Count - 1; i >= 0; i--)
                if (Native.IsWindow(_minimizedByUs[i])) Native.ShowWindowAsync(_minimizedByUs[i], Native.SW_RESTORE);
            _minimizedByUs = [];
        }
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
                if (!HasDesktop && _builder is null) Exit(); // Ohne aktiven Desktop gibt es sonst keine sichtbare Oberfläche mehr.
            };
        }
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
            _builder.Closed += (_, _) => { _builder = null; if (!HasDesktop && _settingsWindow is null) Exit(); };
        }
        _builder.Present();
    }

    // ---------------------------------------------------------------- Änderungen

    private void OnSettingsChanged(SettingsSection section)
    {
        if (section.HasFlag(SettingsSection.Theme) || section.HasFlag(SettingsSection.Taskbar)) Theme.Apply();
        if ((section & (SettingsSection.Desktop | SettingsSection.Theme)) != 0) { Wallpaper.Apply(); Video.Update(); }
        if (Preview && (section & (SettingsSection.Layouts | SettingsSection.Desktop | SettingsSection.Animations | SettingsSection.Theme)) != 0) Desktop.Refresh(section);
        if (Preview && (section & (SettingsSection.Taskbar | SettingsSection.Theme)) != 0) Bars.Refresh();
        if ((section & (SettingsSection.Appearance | SettingsSection.Theme)) != 0) Appearance.Refresh();
        if ((section & (SettingsSection.WindowMotion | SettingsSection.Motion | SettingsSection.Animations | SettingsSection.Theme)) != 0) Motion.Refresh();
        if (HasDesktop && section.HasFlag(SettingsSection.Motion) && (section & (SettingsSection.Taskbar | SettingsSection.Theme)) == 0) Bars.RefreshMotion();
        if (!_active) return;
        if (section.HasFlag(SettingsSection.Hotkeys)) ApplyHotkeys();
        if ((section & (SettingsSection.Hotkeys | SettingsSection.Recovery)) != 0) { _guardTimer.Stop(); _guardTimer.Start(); }
        if (section.HasFlag(SettingsSection.Integration)) ApplyTray();
        if (section.HasFlag(SettingsSection.Monitors)) { Desktop.Open(); Bars.Open(); }
        else if ((section & (SettingsSection.Taskbar | SettingsSection.Theme | SettingsSection.Integration)) != 0) Bars.Refresh();
        if ((section & (SettingsSection.Layouts | SettingsSection.Desktop | SettingsSection.Animations | SettingsSection.Theme | SettingsSection.Taskbar)) != 0) Desktop.Refresh(section);
        if ((section & (SettingsSection.StartMenu | SettingsSection.Theme | SettingsSection.Taskbar)) != 0) Menu?.Refresh();
    }

    /// <summary>Farben haben sich ohne Zutun des Benutzers geändert, weil sie dem Hintergrund folgen.</summary>
    public void RefreshTheme()
    {
        Theme.Apply();
        if (HasDesktop) Desktop.Refresh(SettingsSection.Theme);
        if (HasDesktop) Bars.Refresh();
        Appearance.Refresh();
        Motion.Refresh();
        if (_active) Menu?.Refresh();
        _settingsWindow?.RefreshColors();
    }

    private void ApplyTray()
    {
        if (Settings.Current.Integration.TrayIcons && Tray is null)
        {
            Tray = new TrayHost();
            Tray.Start();
            Bars.AttachTray();
        }
        else if (!Settings.Current.Integration.TrayIcons && Tray is not null)
        {
            Tray.Dispose();
            Tray = null;
            Bars.AttachTray();
        }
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

    /// <summary>Explorer wurde neu gestartet: Taskleiste erneut ausblenden, Randreservierung neu anmelden.</summary>
    public void OnExplorerRestarted()
    {
        if (!_active || _emergency) return;
        Log.Info("Explorer wurde neu gestartet.");
        ExplorerTaskbar.Hide();
        Bars.Open();
        Desktop.RaiseAboveShell();
    }
}

/// <summary>Startet den Wächterprozess und ersetzt ihn, falls er selbst beendet wird.</summary>
public sealed class GuardLink
{
    private Process? _process;
    private bool _released;
    private readonly Queue<DateTime> _restarts = new();

    public bool Start()
    {
        if (_process is { HasExited: false }) return true;
        try
        {
            var exe = AppFiles.PrepareGuard();
            _process = Process.Start(new ProcessStartInfo(exe, ["--guard", "--pid", $"{Environment.ProcessId}", "--app", Environment.ProcessPath!]) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
            if (_process is null) return false;
            _process.EnableRaisingEvents = true;
            _process.Exited += OnExited;
            return !_process.WaitForExit(250);
        }
        catch (Exception ex) { Log.Error("Wächter konnte nicht gestartet werden", ex); return false; }
    }

    private void OnExited(object? sender, EventArgs e)
    {
        if (_released || sender != _process) return;
        var now = DateTime.UtcNow;
        _restarts.Enqueue(now);
        while (now - _restarts.Peek() > TimeSpan.FromMinutes(1)) _restarts.Dequeue();
        if (_restarts.Count <= 3) { Log.Warn("Wächter wurde beendet und wird neu gestartet."); Start(); return; }
        Log.Error("Wächter lässt sich nicht halten, VortexUI nimmt die Desktop-Ersetzung zurück.");
        VortexHost.Current.Ui(() =>
        {
            VortexHost.Current.Deactivate();
            VortexHost.Current.ShowSettings("recovery", "Der Wächterprozess wurde mehrfach beendet. Windows wurde vorsorglich wiederhergestellt.");
        });
    }

    /// <summary>Der Wächter liest Notfalltaste und Zeitlimits beim Start, neue Werte brauchen daher einen neuen Prozess.</summary>
    public void Restart(SettingsService settings)
    {
        settings.Flush();
        var old = _process;
        _process = null;
        try { old?.Kill(); old?.WaitForExit(1000); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        Start();
    }

    /// <summary>Der Wächter beendet sich selbst, sobald VortexUI weg ist, und prüft dabei noch einmal die Taskleiste.</summary>
    public void Release() => _released = true;
}
