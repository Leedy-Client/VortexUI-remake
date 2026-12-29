namespace VortexUI.App;

/// <summary>Verwaltet je Bildschirm ein Dock und führt angeheftete mit laufenden Programmen zusammen. Gegenstück: Taskbar/TaskbarManager.cs.</summary>
public sealed class DockManager(VortexHost host)
{
    private readonly List<DockWindow> _docks = [];
    private bool _attached;

    public List<BarItem> Items { get; private set; } = [];

    public void Open()
    {
        foreach (var dock in _docks) dock.CloseForGood();
        _docks.Clear();
        UpdateItems();
        foreach (var monitor in (host.Preview ? host.Desktop.Windows.Select(w => w.Monitor).ToList() : DesktopManager.EnabledMonitors(host)).Where(m => m.IsPrimary || host.Settings.Current.Monitors.TaskbarOnAll))
        {
            var dock = new DockWindow(host, monitor);
            if (host.Preview) dock.Owner = host.Desktop.Windows.First(w => w.Monitor == monitor);
            _docks.Add(dock);
            dock.Present();
        }
        if (_attached) return;
        _attached = true;
        host.Windows.Changed += OnWindowsChanged;
        host.Windows.ForegroundChanged += OnForeground;
        AppCatalog.Updated += OnCatalog;
        if (AppCatalog.Apps.Count > 0) OnCatalog();
    }

    public void Close()
    {
        if (_attached)
        {
            _attached = false;
            host.Windows.Changed -= OnWindowsChanged;
            host.Windows.ForegroundChanged -= OnForeground;
            AppCatalog.Updated -= OnCatalog;
        }
        foreach (var dock in _docks) dock.CloseForGood();
        _docks.Clear();
    }

    public void Refresh()
    {
        UpdateItems();
        foreach (var dock in _docks) dock.Rebuild();
    }

    private void OnForeground(IntPtr app) => host.Ui(() => { foreach (var dock in _docks) dock.UpdateStates(); });

    private void OnWindowsChanged() => host.Ui(() =>
    {
        UpdateItems();
        foreach (var dock in _docks) dock.UpdateItems();
    });

    private void OnCatalog() => host.Ui(() =>
    {
        Pins.EnsureDefaults(host.Settings);
        UpdateItems();
        foreach (var dock in _docks) dock.UpdateItems();
    });

    private void UpdateItems() => Items = BarItem.Merge(host.Settings.Current.Taskbar.Pinned, [.. host.Windows.Windows]);

    public void Show(AppWindow app) { WindowActions.Activate(app.Handle); host.Windows.Poke(); }
    public void CloseWindow(AppWindow app) { WindowActions.Close(app.Handle); host.Windows.Poke(); }

    /// <summary>Wie im Dock von macOS holt ein Klick das Programm nach vorn. Ist es schon vorn, blendet er es aus.</summary>
    public void Activate(BarItem item)
    {
        if (item.Windows.FirstOrDefault() is not { } app) { Launch(item); return; }
        if (app.Handle == host.Windows.Foreground && !app.IsMinimized) WindowActions.Minimize(app.Handle);
        // „open“ öffnet zusätzlich ein Fenster, wenn das Programm gerade keines hat.
        else if (item.AppId is { } id) Launcher.StartId(id, item.Name);
        else WindowActions.Activate(app.Handle);
        host.Windows.Poke();
    }

    public void Launch(BarItem item, bool asAdmin = false)
    {
        if ((item.AppId ?? item.Windows.FirstOrDefault()?.ExePath) is not { } id) return;
        foreach (var dock in _docks) dock.Bounce(item.Key);
        Launcher.StartId(id, item.Name);
        host.Windows.Poke();
    }

    public void MovePin(PinnedApp pin, PinnedApp target)
    {
        var pins = host.Settings.Current.Taskbar.Pinned;
        int from = pins.IndexOf(pin), to = pins.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return;
        host.Settings.Update(SettingsSection.None, _ => { pins.RemoveAt(from); pins.Insert(to, pin); });
        UpdateItems();
        foreach (var dock in _docks) dock.UpdateItems();
    }
}

/// <summary>Einbindung des Docks in macOS.</summary>
public sealed partial class DockWindow
{
    private bool _through;

    private void Attach() => WindowLayer.Bar(Handle);
    private void Detach() { }
    /// <summary>macOS lässt keine fremde Leiste Platz reservieren. Hier bleibt nur, die Ebene zu bekräftigen, falls Avalonia sie beim Zeigen ändert.</summary>
    private void Reserve() => WindowLayer.Bar(Handle);
    /// <summary>Über Vollbildprogrammen liegt die Fensterebene des Docks von selbst nicht.</summary>
    private void CheckFullscreen() { }
    private bool WantsAttention(BarItem item) => false;

    private void OpenMenu(ContextMenu menu, FrameworkElement owner)
    {
        _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        Ui.OpenMenu(menu, owner);
    }

    partial void LetThrough(bool through)
    {
        if (_through == through || _dragged is not null) return;
        _through = through;
        WindowLayer.IgnoreMouse(Handle, through);
        if (!through) return;
        // Ab jetzt meldet macOS dem Dock keine Maus mehr, auch nicht, dass sie es verlassen hat.
        _over = false;
        foreach (var tile in _tiles) tile.Pressed = false;
        Run();
    }
}

public enum BrandState { Live, Normal, Hover, Active }

/// <summary>Vorschau des Startsymbols in den Einstellungen. Im Dock zeichnet es <see cref="DockWindow"/>.</summary>
public sealed class BrandButton : Grid
{
    public BrandButton(VortexHost host, double barSize, BrandState state)
    {
        var brand = host.Settings.Current.Taskbar.Brand;
        Width = Height = Math.Max(20, barSize - 10);
        IsHitTestVisible = false;
        void Surface(string color, string standard, bool visible)
        {
            if (!visible) return;
            var plate = new Border { CornerRadius = new CornerRadius(Math.Min(brand.Radius, Width / 2)) };
            if (color.Length > 0) plate.Background = ThemeService.Solid(ThemeService.WithAlpha(ThemeService.Parse(color, host.Theme.Accent), (byte)Math.Round(brand.PlateOpacity * 255)));
            else plate.SetResourceReference(Border.BackgroundProperty, standard);
            Children.Add(plate);
        }
        Surface(brand.PlateColor, "AccentSoftBrush", brand.Plate);
        Surface(brand.HoverColor, "HoverBrush", state == BrandState.Hover);
        Surface(brand.ActiveColor, "PressedBrush", state == BrandState.Active);
        Children.Add(host.Brand.Element(brand, Math.Min(barSize * brand.Scale, Width)));
    }
}
