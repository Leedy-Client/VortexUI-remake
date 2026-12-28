using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Die VortexUI-Taskleiste eines Monitors.</summary>
public sealed class TaskbarWindow : Window
{
    private const int AppBarMessage = 0x400 + 211;

    private readonly VortexHost _host;
    private readonly GlassPanel _glass = new() { IsBar = true };
    private readonly TranslateTransform _slide = new();
    private readonly DispatcherTimer _autoHide = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _status = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    private readonly Dictionary<string, AppButton> _buttons = [];
    private StackPanel _items = new();
    private StackPanel _tray = new();
    private TextBlock? _time, _date;
    private Button? _volume, _network, _battery;
    private FlyoutWindow? _flyout;
    private WallpaperFrame? _frame;
    private BrandButton? _start;
    private Box _box;
    private bool _closing, _registered, _hidden, _fullscreen;
    private double _reserved = -1;
    private DockEdge _reservedEdge;
    private long _outsideSince, _lastReposition;
    private Point _dragStart;
    private bool _movingBar;

    public MonitorDevice Monitor { get; }
    public IntPtr Handle { get; private set; }
    public Box Bounds => _box;
    /// <summary>Das Fenster selbst. Es reicht zur Bildschirmmitte hin über die Leiste hinaus, damit sie sich wölben kann.</summary>
    public Box Outer => new(_box.X - _glass.Room.Left, _box.Y - _glass.Room.Top, _box.Width + _glass.Room.Left + _glass.Room.Right, _box.Height + _glass.Room.Top + _glass.Room.Bottom);
    /// <summary>Lage der Leiste im Fenster.</summary>
    public Rect Body => new(_glass.Room.Left, _glass.Room.Top, Math.Max(0, _glass.ActualWidth - _glass.Room.Left - _glass.Room.Right), Math.Max(0, _glass.ActualHeight - _glass.Room.Top - _glass.Room.Bottom));
    public bool IsVertical => Placement.IsVertical(Config);
    /// <summary>Abstand zweier Symbole entlang der Leiste.</summary>
    public double TileSize => Config.Size - 6;
    public BarMotionDriver Motion { get; }
    private TaskbarSettings Config => _host.Settings.Current.Taskbar;
    private Box MonitorBox => new(0, 0, Monitor.WidthDip, Monitor.HeightDip);

    public TaskbarWindow(VortexHost host, MonitorDevice monitor)
    {
        (_host, Monitor) = (host, monitor);
        Title = "VortexUI Taskleiste";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = !host.Preview;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.Bounds.Left; Top = monitor.Bounds.Top;
        _glass.RenderTransform = _slide;
        Content = _glass;
        Motion = new BarMotionDriver(host, this, _glass);
        MouseRightButtonUp += (_, e) => { if (!e.Handled) { e.Handled = true; OpenMenu(CreateMenu(), _glass); } };
        _autoHide.Tick += (_, _) => CheckAutoHide();
        _status.Tick += (_, _) => UpdateStatus();
        _glass.MouseLeftButtonDown += BeginMove;
        _glass.MouseMove += ContinueMove;
        _glass.MouseLeftButtonUp += (_, _) => { if (_movingBar) { _movingBar = false; _glass.ReleaseMouseCapture(); _host.Settings.SaveSoon(); } };
    }

    public void Present()
    {
        Handle = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(Handle)!.AddHook(Hook);
        Native.AddExStyle(Handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, Native.WS_EX_APPWINDOW);
        Rebuild();
        Show();
        ApplyPosition();
        _host.Ticker.Tick += OnTick;
        _host.Audio.Changed += OnAudio;
        _host.Wallpaper.Changed += LoadBackdrop;
        _host.MenuToggled += OnMenuToggled;
        _status.Start();
        LoadBackdrop();
        PlayIntro();
    }

    private void OnMenuToggled() { if (_start is not null) _start.IsOpen = _host.Menu?.IsOpen == true; }

    private void PlayIntro()
    {
        if (!Anim.Enabled) return;
        var (property, from) = Offset();
        Anim.To(_slide, property, 0, 420, from: from);
    }

    /// <summary>Verschiebung, die die Leiste vollständig hinter ihre Bildschirmkante schiebt.</summary>
    private (DependencyProperty Property, double Value) Offset()
    {
        var distance = Config.Size + Config.Margin + 4;
        return Config.Edge switch
        {
            DockEdge.Top => (TranslateTransform.YProperty, -distance),
            DockEdge.Left => (TranslateTransform.XProperty, -distance),
            DockEdge.Right => (TranslateTransform.XProperty, distance),
            _ => (TranslateTransform.YProperty, distance),
        };
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)Native.WM_MOUSEACTIVATE) { handled = true; return 3; } // MA_NOACTIVATE: das aktive Fenster behält den Fokus.
        if (msg == AppBarMessage && !_closing)
        {
            // ABN_POSCHANGED. Gedrosselt, damit sich Leisten auf mehreren Monitoren nicht gegenseitig endlos anstoßen.
            if (wParam == 1 && _reserved > 0 && Environment.TickCount64 - _lastReposition > 2000)
            {
                _lastReposition = Environment.TickCount64;
                _reserved = -1;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, ApplyPosition);
            }
            if (wParam == 2) SetFullscreen(lParam != 0); // ABN_FULLSCREENAPP
        }
        return 0;
    }

    // ---------------------------------------------------------------- Aufbau

    /// <summary>Platz für die Wölbung. Ohne Hover-Animationen ist das Fenster genau so groß wie die Leiste.</summary>
    private Thickness WantedRoom()
    {
        if (!BarMotionDriver.Active) return default;
        const double room = BarMotionDriver.Headroom;
        return Config.Edge switch
        {
            DockEdge.Top => new(0, 0, 0, room), DockEdge.Left => new(0, 0, room, 0), DockEdge.Right => new(room, 0, 0, 0), DockEdge.Bottom => new(0, room, 0, 0),
            _ => Config.FreeVertical ? new(0, 0, room, 0) : new(0, room, 0, 0),
        };
    }

    /// <summary>Regler der Hover-Animationen: Die Leiste bleibt stehen und führt die Änderung kurz vor.</summary>
    public void RefreshMotion()
    {
        if (WantedRoom() != _glass.Room) { Rebuild(); return; }
        Motion.Demo();
    }

    public void Rebuild()
    {
        var c = Config;
        var vertical = Placement.IsVertical(c);
        var room = _glass.Room = WantedRoom();
        _glass.Inward = room.Bottom > 0 ? new(0, 1) : room.Right > 0 ? new(1, 0) : room.Left > 0 ? new(-1, 0) : new(0, -1);
        Motion.Reset();
        var orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        _flyout?.Close();
        _buttons.Clear();
        _items = new StackPanel { Orientation = orientation };
        _tray = new StackPanel { Orientation = orientation, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        _glass.Radius = c.Margin < 1 && c.Edge != DockEdge.Free ? 0 : Math.Min(_host.Settings.Current.Theme.CornerRadius, c.Size / 2);
        _glass.Backdrop = c.Style is BarStyle.Glass or BarStyle.Neon;
        _glass.ShowBorder = c.Style != BarStyle.Minimal;
        _glass.ShowGlow = c.Style is BarStyle.Glass or BarStyle.Neon;
        _glass.Neon = c.Style == BarStyle.Neon;
        _glass.Tint = c.Style == BarStyle.Minimal ? 0.012 : Math.Max(0.012, c.Opacity); // Ein Hauch Deckkraft hält die Fläche anklickbar.
        _glass.InvalidateVisual();

        var start = StartButton(vertical);
        var status = Status(vertical);
        var apps = new ScrollViewer
        {
            Content = _items, Focusable = false,
            HorizontalScrollBarVisibility = vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled,
            // Der Rollbereich schneidet an seinem Rand ab. Damit angehobene Symbole ganz bleiben, reicht er bis in den freien Platz.
            Margin = new Thickness(-room.Left, -room.Top, -room.Right, -room.Bottom),
        };
        _items.Margin = room;
        apps.ScrollChanged += (_, _) => _host.Motion.PublishSoon();
        apps.PreviewMouseWheel += (_, e) =>
        {
            if (vertical) apps.ScrollToVerticalOffset(apps.VerticalOffset - e.Delta * 0.5); else apps.ScrollToHorizontalOffset(apps.HorizontalOffset - e.Delta * 0.5);
        };

        var grid = new Grid();
        void Define(GridLength length) { if (vertical) grid.RowDefinitions.Add(new RowDefinition { Height = length }); else grid.ColumnDefinitions.Add(new ColumnDefinition { Width = length }); }
        void Put(UIElement e, int i) { if (vertical) Grid.SetRow(e, i); else Grid.SetColumn(e, i); grid.Children.Add(e); }
        if (c.Alignment == BarAlignment.Center && !c.FitToContent && c.Edge != DockEdge.Free)
        {
            // Äußere Spalten gleich breit, damit die Symbole wirklich in der Bildschirmmitte sitzen.
            Define(Ui.Star); Define(Ui.Auto); Define(Ui.Star);
            var center = new DockPanel();
            center.Children.Add(start.Dock(vertical ? Dock.Top : Dock.Left));
            center.Children.Add(apps);
            Put(center, 1);
            if (vertical) status.VerticalAlignment = VerticalAlignment.Bottom; else status.HorizontalAlignment = HorizontalAlignment.Right;
            Put(status, 2);
        }
        else
        {
            Define(Ui.Auto); Define(Ui.Star); Define(Ui.Auto);
            Put(start, 0); Put(apps, 1); Put(status, 2);
        }
        _glass.Child = new Border { Child = grid, Margin = room, Padding = vertical ? new Thickness(0, 4, 0, 4) : new Thickness(4, 0, 4, 0) };

        UpdateItems();
        UpdateTray();
        UpdateClock();
        UpdateStatus();
        _autoHide.IsEnabled = c.AutoHide;
        if (!c.AutoHide || _hidden && c.Edge != _hiddenEdge) Reveal();
        if (IsLoaded) ApplyPosition();
    }

    private FrameworkElement StartButton(bool vertical)
    {
        var brand = Config.Brand;
        var button = _start = new BrandButton(_host, Config.Size) { IsOpen = _host.Menu?.IsOpen == true };
        button.Click += (_, _) => _host.ToggleMenu(monitor: Monitor.Handle);
        button.Margin = vertical ? new Thickness(5, brand.Before, 5, brand.After) : new Thickness(brand.Before, 5, brand.After, 5);
        button.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(SystemMenu(), button); };
        button.MouseEnter += (_, e) => Motion.Enter(button, e.GetPosition(button));
        button.MouseMove += (_, e) => Motion.Move(button, e.GetPosition(button));
        button.MouseLeave += (_, _) => Motion.Leave(button);
        return button;
    }

    /// <summary>Ersatz für das Win+X-Menü.</summary>
    private ContextMenu SystemMenu()
    {
        var menu = new ContextMenu();
        foreach (var link in SystemLinks.Main) menu.Items.Add(Ui.MenuItem(link.Name, link.Glyph, link.Open));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Originales Startmenü", "\uE71D", () => KeyboardHook.SendWinCombo()));
        menu.Items.Add(Ui.MenuItem("VortexUI beenden", "\uE7E8", _host.Exit));
        return menu;
    }

    private StackPanel Status(bool vertical)
    {
        var c = Config;
        var panel = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
        Button Small(string glyph, string tip, Action click)
        {
            var b = Ui.Icon(glyph, click, tip, 15, 34);
            b.Focusable = false;
            b.VerticalAlignment = VerticalAlignment.Center;
            b.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(b);
            return b;
        }

        if (c.ShowTray) panel.Children.Add(_tray);
        _network = _volume = _battery = null;
        if (c.ShowNetwork) { _network = Small("\uE839", "Netzwerk", () => { }); _network.Click += (_, _) => Toggle("network", _network!, NetworkFlyout); }
        if (c.ShowVolume)
        {
            _volume = Small("\uE767", "Lautstärke", () => { });
            _volume.Click += (_, _) => Toggle("volume", _volume!, VolumeFlyout);
            _volume.PreviewMouseWheel += (_, e) => { _host.Audio.SetLevel(_host.Audio.State.Level + Math.Sign(e.Delta) * 0.02); e.Handled = true; };
            _volume.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { _host.Audio.ToggleMute(); e.Handled = true; } };
        }
        if (c.ShowBattery && BatteryState.Read().Present) { _battery = Small("\uE83F", "Akku", () => { }); _battery.Click += (_, _) => Toggle("battery", _battery!, BatteryFlyout); }

        _time = _date = null;
        if (c.ShowClock)
        {
            _time = Ui.Text("", vertical ? 12.5 : 13.5, weight: FontWeights.SemiBold);
            _date = Ui.Text("", 11, "TextDimBrush");
            _time.HorizontalAlignment = _date.HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            var content = c.Size < 44 && !vertical ? Ui.Row(8, _date, _time) : Ui.Column(0, _time, _date);
            var clock = Ui.Button(content, () => { }, "GhostButton");
            clock.Padding = vertical ? new Thickness(2, 5, 2, 5) : new Thickness(10, 0, 10, 0);
            clock.Margin = vertical ? new Thickness(4, 2, 4, 2) : new Thickness(2, 5, 2, 5);
            clock.Focusable = false;
            System.Windows.Automation.AutomationProperties.SetName(clock, "Uhr und Kalender");
            clock.Click += (_, _) => Toggle("calendar", clock, CalendarFlyout);
            panel.Children.Add(clock);
        }
        if (c.ShowNotifications) Small("\uEA8F", "Benachrichtigungen und Schnelleinstellungen von Windows", () => { _flyout?.Close(); Launcher.Open("ms-actioncenter:"); })
            .MouseRightButtonUp += (_, e) => { e.Handled = true; Launcher.Open("ms-actioncenter:controlcenter/&showFooter=true"); };

        var peek = new Border { Background = Brushes.Transparent, ToolTip = "Desktop anzeigen (Win+D)", Cursor = Cursors.Hand, Child = new Border { CornerRadius = new CornerRadius(1) }.Res(Border.BackgroundProperty, "TrackBrush") };
        if (vertical) { peek.Height = 12; peek.Padding = new Thickness(16, 5, 16, 5); } else { peek.Width = 12; peek.Padding = new Thickness(5, 16, 5, 16); }
        peek.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.ToggleShowDesktop(); };
        panel.Children.Add(peek);
        return panel;
    }

    private ContextMenu CreateMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem("Task-Manager", "\uE9D9", SystemLinks.TaskManager.Open));
        menu.Items.Add(Ui.MenuItem("Desktop anzeigen", "\uE7C4", _host.ToggleShowDesktop, "Win+D"));
        var position = Ui.MenuItem("Position", "\uE90E", null);
        foreach (var (edge, name) in new[] { (DockEdge.Bottom, "Unten"), (DockEdge.Top, "Oben"), (DockEdge.Left, "Links"), (DockEdge.Right, "Rechts"), (DockEdge.Free, "Frei") })
        {
            var item = Ui.MenuItem(name, null, () => _host.Settings.Update(SettingsSection.Taskbar, s => s.Taskbar.Edge = edge));
            item.IsChecked = Config.Edge == edge;
            position.Items.Add(item);
        }
        menu.Items.Add(position);
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Taskleisten-Einstellungen", "\uE713", () => _host.ShowSettings("taskbar")));
        menu.Items.Add(Ui.MenuItem("VortexUI beenden", "\uE7E8", _host.Exit));
        return menu;
    }

    public void OpenMenu(ContextMenu menu, FrameworkElement owner)
    {
        _flyout?.Close();
        // Für die Dauer des Menüs aktivierbar machen, sonst schließt es bei Klicks in andere Fenster nicht.
        Native.AddExStyle(Handle, 0, Native.WS_EX_NOACTIVATE);
        menu.Closed += (_, _) => Native.AddExStyle(Handle, Native.WS_EX_NOACTIVATE);
        Ui.OpenMenu(menu, owner);
    }

    // ---------------------------------------------------------------- Position

    public void ApplyPosition()
    {
        if (_closing || Handle == 0) return;
        if (!_host.Preview) ApplyReservation(); // Die Vorschau verändert den Arbeitsbereich von Windows nicht.
        double length = 0;
        if (Config.FitToContent || Config.Edge == DockEdge.Free)
        {
            _glass.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            length = Placement.IsVertical(Config) ? _glass.Child.DesiredSize.Height : _glass.Child.DesiredSize.Width;
            length = Math.Ceiling(length) + 2;
        }
        _box = Placement.Taskbar(Config, MonitorBox, length);
        WindowPlacer.Place(Handle, WindowPlacer.ToPixels(Monitor, Outer), _host.Preview ? Native.HWND_TOP : Native.HWND_TOPMOST);
        UpdateBackdrop();
        _host.Motion.PublishSoon();
    }

    /// <summary>Meldet die Leiste als AppBar an. Dadurch lassen maximierte Fenster den Platz frei, genau wie bei der originalen Leiste.</summary>
    private void ApplyReservation()
    {
        var thickness = Placement.ReservedThickness(Config);
        if (!_registered)
        {
            var add = Data();
            add.uCallbackMessage = AppBarMessage;
            _registered = Native.SHAppBarMessage(Native.ABM_NEW, ref add) != 0;
            if (!_registered) { Log.Warn("AppBar-Anmeldung wurde abgelehnt."); return; }
        }
        if (Math.Abs(thickness - _reserved) < 0.1 && Config.Edge == _reservedEdge) return;
        if (_reserved > 0 && thickness <= 0)
        {
            Unregister(); // Reservierung aufheben und nur für Vollbild-Meldungen neu anmelden.
            ApplyReservation();
            return;
        }
        (_reserved, _reservedEdge) = (thickness, Config.Edge);
        if (thickness <= 0) return;
        var px = (int)Math.Round(thickness * Monitor.Scale);
        var m = Monitor.Bounds;
        var data = Data();
        data.uEdge = Config.Edge switch { DockEdge.Left => 0u, DockEdge.Top => 1u, DockEdge.Right => 2u, _ => 3u };
        data.rc = Config.Edge switch
        {
            DockEdge.Left => new RECT(m.Left, m.Top, m.Left + px, m.Bottom),
            DockEdge.Top => new RECT(m.Left, m.Top, m.Right, m.Top + px),
            DockEdge.Right => new RECT(m.Right - px, m.Top, m.Right, m.Bottom),
            _ => new RECT(m.Left, m.Bottom - px, m.Right, m.Bottom),
        };
        Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);
    }

    private APPBARDATA Data() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = Handle };

    private void Unregister()
    {
        if (!_registered) return;
        var data = Data();
        Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
        (_registered, _reserved) = (false, -1);
    }

    private async void LoadBackdrop()
    {
        var frame = await _host.Wallpaper.GetAsync(Monitor);
        if (_closing || frame is null) return;
        _frame = frame;
        UpdateBackdrop();
    }

    private void UpdateBackdrop() => _glass.SetBackdrop(_frame, new Rect(0, 0, MonitorBox.Width, MonitorBox.Height), new Point(Outer.X, Outer.Y));

    private void BeginMove(object sender, MouseButtonEventArgs e)
    {
        _host.Menu?.Hide(true);
        _flyout?.Close();
        if (Config.Edge != DockEdge.Free) return;
        _dragStart = e.GetPosition(this) - new Vector(_glass.Room.Left, _glass.Room.Top);
        _movingBar = _glass.CaptureMouse();
    }

    private void ContinueMove(object sender, MouseEventArgs e)
    {
        if (!_movingBar || !Native.GetCursorPos(out var p)) return;
        Config.FreeX = Math.Clamp((p.X - Monitor.Bounds.Left) / Monitor.Scale - _dragStart.X, 0, MonitorBox.Width - _box.Width);
        Config.FreeY = Math.Clamp((p.Y - Monitor.Bounds.Top) / Monitor.Scale - _dragStart.Y, 0, MonitorBox.Height - _box.Height);
        ApplyPosition();
    }

    // ---------------------------------------------------------------- Inhalte

    public AppButton? ButtonAt(Point point) =>
        _items.Children.OfType<AppButton>().FirstOrDefault(b => new Rect(b.TranslatePoint(new Point(), this), b.RenderSize).Contains(point));

    public void UpdateItems()
    {
        var items = _host.Bars.Items;
        foreach (var gone in _buttons.Keys.Where(k => items.All(i => i.Key != k)).ToList())
        {
            _items.Children.Remove(_buttons[gone]);
            _buttons.Remove(gone);
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (_buttons.TryGetValue(items[i].Key, out var button)) button.Update(items[i]);
            else
            {
                _buttons[items[i].Key] = button = new AppButton(_host, this, items[i]);
                if (IsLoaded) Anim.FadeIn(button, 220, 12);
            }
            var at = _items.Children.IndexOf(button);
            if (at == i) continue;
            if (at >= 0) _items.Children.RemoveAt(at);
            _items.Children.Insert(Math.Min(i, _items.Children.Count), button);
        }
        Motion.Attach(_items.Children.OfType<IMotionTile>().Concat(_start is null ? [] : [_start]));
        if (IsLoaded && (Config.FitToContent || Config.Edge == DockEdge.Free)) ApplyPosition();
        _host.Motion.PublishSoon();
    }

    /// <summary>Lage aller Symbole in Bildschirmpunkten. Null, solange die Leiste nicht steht oder im Vollbild verborgen ist.</summary>
    public WindowMotionService.BarMap? CreateMap()
    {
        if (_closing || !IsLoaded || !IsVisible || _box.Width <= 0) return null;
        // Eine automatisch ausgeblendete Leiste liegt hinter der Bildschirmkante. Dorthin geht dann auch die Bewegung.
        var away = new Vector();
        if (_hidden) { var (property, distance) = Offset(); away = property == TranslateTransform.XProperty ? new(distance, 0) : new(0, distance); }
        RECT Pixels(Rect r)
        {
            r.Offset(away);
            double x = Monitor.Bounds.Left + (Outer.X + r.X) * Monitor.Scale, y = Monitor.Bounds.Top + (Outer.Y + r.Y) * Monitor.Scale;
            return new RECT((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + r.Width * Monitor.Scale), (int)Math.Round(y + r.Height * Monitor.Scale));
        }
        var body = Body;
        var origin = _items.TranslatePoint(new Point(), _glass);
        var spots = new List<WindowMotionService.Spot>();
        var last = new Rect(origin.X, body.Y, 0, body.Height);
        foreach (var (key, button) in _buttons.OrderBy(b => _items.Children.IndexOf(b.Value)))
        {
            var at = VisualTreeHelper.GetOffset(button); // Ohne Hover-Verschiebung.
            var rect = new Rect(origin.X + at.X, origin.Y + at.Y, button.ActualWidth, button.ActualHeight);
            last = rect;
            // Aus dem sichtbaren Teil gerollte Symbole: Die Bewegung endet am Rand der Leiste.
            rect.X = Math.Clamp(rect.X, body.X, Math.Max(body.X, body.Right - rect.Width));
            rect.Y = Math.Clamp(rect.Y, body.Y, Math.Max(body.Y, body.Bottom - rect.Height));
            // Auf dem Symbol selbst enden, nicht auf der ganzen Schaltfläche mit Beschriftung.
            var size = Config.Size * Config.IconScale;
            var icon = new Rect(rect.X + (rect.Width > rect.Height * 1.5 ? 10 : (rect.Width - size) / 2), rect.Y + (rect.Height - size) / 2, size, size);
            spots.Add(new(key, button.Item.Pin?.Id, [.. button.Item.Windows.Select(w => w.Handle)], Pixels(icon)));
        }
        var half = Config.Size * Config.IconScale / 2;
        var next = IsVertical ? new Point(body.X + body.Width / 2, last.Bottom + TileSize / 2) : new Point(last.Right + TileSize / 2, body.Y + body.Height / 2);
        next = new Point(Math.Clamp(next.X, body.X + half, Math.Max(body.X + half, body.Right - half)), Math.Clamp(next.Y, body.Y + half, Math.Max(body.Y + half, body.Bottom - half)));
        var side = _glass.Inward switch { { Y: > 0 } => MotionSide.Top, { X: > 0 } => MotionSide.Left, { X: < 0 } => MotionSide.Right, _ => MotionSide.Bottom };
        return new(Monitor.Handle, Monitor.IsPrimary, Topmost ? Handle : 0, Pixels(body), side, spots, Pixels(new Rect(next.X - half, next.Y - half, half * 2, half * 2)));
    }

    public void Pulse(string key, bool opening) { if (_buttons.TryGetValue(key, out var button)) button.Pulse(opening); }

    public void UpdateStates()
    {
        foreach (var button in _buttons.Values) button.UpdateState();
        CheckFullscreen();
    }

    public void UpdateTray()
    {
        _tray.Children.Clear();
        if (!Config.ShowTray || _host.Tray is not { } tray) return;
        var icons = tray.Snapshot();
        const int visible = 5;
        if (icons.Count > visible)
        {
            var more = Ui.Icon(Config.Edge == DockEdge.Top ? "\uE70D" : "\uE70E", () => { }, "Weitere Symbole", 10, 28);
            more.Focusable = false;
            more.Click += (_, _) => Toggle("tray", more, () =>
            {
                var panel = new WrapPanel { MaxWidth = 220 };
                foreach (var icon in tray.Snapshot().SkipLast(visible)) panel.Children.Add(TrayButton(icon, 40));
                return panel;
            });
            _tray.Children.Add(more);
        }
        foreach (var icon in icons.TakeLast(visible)) _tray.Children.Add(TrayButton(icon, 28));
    }

    private static Border TrayButton(TrayIcon icon, double box)
    {
        var image = new Image { Width = 17, Height = 17, Source = IconService.FromHandle(icon.Icon), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var button = new Border { Width = box, Height = box, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, Child = image, ToolTip = icon.Tip.Length > 0 ? icon.Tip : null };
        void Send(uint message)
        {
            Point a = button.PointToScreen(new Point()), b = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
            icon.ScreenRect = new RECT((int)a.X, (int)a.Y, (int)b.X, (int)b.Y);
            Native.GetCursorPos(out var p);
            TrayHost.SendMouse(icon, message, p.X, p.Y);
        }
        button.MouseEnter += (_, _) => { button.Res(Border.BackgroundProperty, "HoverBrush"); Send(Native.WM_MOUSEMOVE); };
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
        button.MouseLeftButtonDown += (_, e) => { e.Handled = true; Send(e.ClickCount == 2 ? Native.WM_LBUTTONDBLCLK : Native.WM_LBUTTONDOWN); };
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; Send(Native.WM_LBUTTONUP); };
        button.MouseRightButtonDown += (_, e) => { e.Handled = true; Send(Native.WM_RBUTTONDOWN); };
        button.MouseRightButtonUp += (_, e) => { e.Handled = true; Send(Native.WM_RBUTTONUP); };
        return button;
    }

    private void OnTick()
    {
        UpdateClock();
        CheckFullscreen();
    }

    private void UpdateClock()
    {
        if (_time is null || _date is null) return;
        var now = DateTime.Now;
        var culture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var vertical = Placement.IsVertical(Config);
        var time = now.ToString(Config.ShowSeconds && !vertical ? "HH:mm:ss" : "HH:mm", culture);
        if (_time.Text != time) _time.Text = time;
        var date = now.ToString(vertical ? "dd.MM." : "ddd, d. MMM", culture);
        if (_date.Text == date) return;
        _date.Text = date;
        _date.ToolTip = now.ToString("D", culture);
    }

    private void OnAudio() => _host.Ui(UpdateVolume);

    private void UpdateVolume()
    {
        if (_volume is null) return;
        var s = _host.Audio.State;
        _volume.Content = VolumeControl.Glyph(s);
        _volume.ToolTip = !s.Available ? "Kein Ausgabegerät" : $"{s.Device}: {(s.Muted ? "stumm" : $"{Math.Round(s.Level * 100)} %")}";
    }

    private async void UpdateStatus()
    {
        UpdateVolume();
        if (_battery is not null)
        {
            var b = BatteryState.Read();
            _battery.Content = BatteryWidget.Glyph(b);
            _battery.ToolTip = $"{b.Percent} % · {BatteryWidget.Describe(b)}";
        }
        if (_network is not { } button) return;
        var n = await Task.Run(NetworkState.Read);
        button.Content = NetworkWidget.Glyph(n);
        button.ToolTip = $"{n.Name} · {NetworkWidget.Describe(n)}";
    }

    // ---------------------------------------------------------------- Ausklappmenüs

    private void Toggle(string id, FrameworkElement anchor, Func<UIElement> content)
    {
        var same = _flyout?.Id == id;
        _flyout?.Close();
        if (same) return;
        _host.Menu?.Hide(true);
        var flyout = new FlyoutWindow(id, _host, this, _frame);
        _flyout = flyout;
        flyout.Closed += (_, _) => { if (_flyout == flyout) _flyout = null; };
        flyout.Present(content(), anchor);
    }

    private UIElement VolumeFlyout()
    {
        var control = new VolumeControl { Width = 320 };
        control.Loaded += (_, _) => control.Start(_host);
        control.Unloaded += (_, _) => control.Stop();
        var apps = new MixerControl { Width = 372, MaxListHeight = Math.Clamp(Monitor.HeightDip * 0.42, 150, 420) };
        apps.Resized += () => _flyout?.Fit();
        apps.Begin(_host);
        apps.Unloaded += (_, _) => apps.End();
        control.Width = apps.Width;
        return Ui.Column(12, control, apps, Links(("Soundeinstellungen", "ms-settings:sound"), ("Lautstärkemixer", "ms-settings:apps-volume")));
    }

    private UIElement NetworkFlyout()
    {
        var n = NetworkState.Read();
        var text = Ui.Column(2, Ui.Text(n.Name, 16, weight: FontWeights.SemiBold, display: true), Ui.Text(NetworkWidget.Describe(n), 12.5, "TextDimBrush"));
        return Ui.Column(16, Ui.Row(16, Ui.Glyph(NetworkWidget.Glyph(n), 26, "AccentBrightBrush"), text),
            Links(("WLAN-Netze anzeigen", "ms-availablenetworks:"), ("Netzwerkeinstellungen", "ms-settings:network-status")));
    }

    private UIElement BatteryFlyout()
    {
        var b = BatteryState.Read();
        var text = Ui.Column(2, Ui.Text($"{b.Percent} %", 20, weight: FontWeights.SemiBold), Ui.Text(BatteryWidget.Describe(b), 12.5, "TextDimBrush"));
        return Ui.Column(16, Ui.Row(16, Ui.Glyph(BatteryWidget.Glyph(b), 28, "AccentBrightBrush"), text), Links(("Energieoptionen", "ms-settings:powersleep")));
    }

    private UIElement CalendarFlyout()
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var head = Ui.Column(0, Ui.Text(DateTime.Now.ToString("HH:mm", culture), 34, weight: FontWeights.SemiBold), Ui.Text(DateTime.Now.ToString("D", culture), 13.5, "TextDimBrush"));
        return Ui.Column(14, head, new CalendarView { Width = 310, Height = 290 }, Links(("Datum und Uhrzeit", "ms-settings:dateandtime")));
    }

    private UIElement Links(params (string Name, string Target)[] links) => Ui.Row(8, links.Select(l => (UIElement)Ui.Button(l.Name, () => { _flyout?.Close(); Launcher.Open(l.Target, l.Name); })).ToArray());

    // ---------------------------------------------------------------- Automatisch ausblenden, Vollbild

    private DockEdge _hiddenEdge;

    private void CheckAutoHide()
    {
        if (!Native.GetCursorPos(out var p) || Config.Edge == DockEdge.Free) return;
        var x = (p.X - Monitor.Bounds.Left) / Monitor.Scale;
        var y = (p.Y - Monitor.Bounds.Top) / Monitor.Scale;
        var inside = x >= 0 && y >= 0 && x <= MonitorBox.Width && y <= MonitorBox.Height;
        var atEdge = inside && Config.Edge switch { DockEdge.Top => y < 2, DockEdge.Left => x < 2, DockEdge.Right => x > MonitorBox.Width - 3, _ => y > MonitorBox.Height - 3 };
        var pad = Config.Margin + 6;
        var over = x >= _box.X - pad && x <= _box.Right + pad && y >= _box.Y - pad && y <= _box.Bottom + pad;
        if (_hidden) { if (atEdge && !_fullscreen) Reveal(); return; }
        if (over || _flyout is not null || _host.Menu?.IsOpen == true || _host.Bars.Preview?.IsShown == true) { _outsideSince = 0; return; }
        var now = Environment.TickCount64;
        if (_outsideSince == 0) _outsideSince = now;
        if (now - _outsideSince < 650) return;
        (_hidden, _hiddenEdge) = (true, Config.Edge);
        var (property, distance) = Offset();
        Anim.To(_slide, property, distance, 260);
        _host.Motion.PublishSoon();
    }

    private void Reveal()
    {
        if (_hidden) _host.Motion.PublishSoon();
        _hidden = false;
        _outsideSince = 0;
        Anim.To(_slide, TranslateTransform.XProperty, 0, 260);
        Anim.To(_slide, TranslateTransform.YProperty, 0, 260);
    }

    private void CheckFullscreen()
    {
        var hwnd = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        SetFullscreen(pid != Environment.ProcessId && Native.MonitorFromWindow(hwnd, 2) == Monitor.Handle && WindowActions.IsFullscreen(hwnd, Monitor.Bounds));
    }

    /// <summary>Bei Spielen und Vollbildvideos verschwindet die Leiste ganz.</summary>
    private void SetFullscreen(bool on)
    {
        if (_fullscreen == on || _closing) return;
        _fullscreen = on;
        _host.Motion.PublishSoon();
        if (on) { _flyout?.Close(); Hide(); return; }
        Show();
        ApplyPosition();
    }

    public void CloseForGood()
    {
        if (_closing) return;
        _closing = true;
        _host.Ticker.Tick -= OnTick;
        _host.Audio.Changed -= OnAudio;
        _host.Wallpaper.Changed -= LoadBackdrop;
        _host.MenuToggled -= OnMenuToggled;
        Motion.Reset();
        _autoHide.Stop();
        _status.Stop();
        _flyout?.Close();
        Unregister();
        Close();
    }
}
