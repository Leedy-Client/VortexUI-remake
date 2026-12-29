using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>
/// Dock eines Monitors: Symbole wachsen unter dem Zeiger in einer Welle, hüpfen beim Start und rücken zur Seite, wenn etwas dazukommt.
/// Das Fenster reicht über die ganze Bildschirmkante, sichtbar ist nur die Leiste darin. Gerechnet wird nur, solange sich etwas bewegt.
/// Einordnung und Platzbedarf im System stehen je Betriebssystem in DockPlatform.cs.
/// </summary>
public sealed partial class DockWindow : Window
{
    private enum Part { Start, App, Line, Downloads, Trash }

    private sealed class Tile
    {
        public required string Key { get; init; }
        public required Part Part { get; init; }
        public BarItem? Item { get; set; }
        /// <summary>Der Trennstrich hat keine Schaltfläche, er wird nur gezeichnet.</summary>
        public Button? Button { get; set; }
        public Image? Image { get; set; }
        public string IconKey { get; set; } = "";
        public MatrixTransform Place { get; } = new();
        /// <summary>Breite in Ruhe.</summary>
        public double Slot { get; set; }
        public double From { get; set; }
        public double To { get; set; }
        /// <summary>0 beim Erscheinen, 1 wenn der Platz ganz geöffnet ist.</summary>
        public double Grow { get; set; }
        /// <summary>Restweg nach dem Umsortieren.</summary>
        public double Slide { get; set; }
        /// <summary>1 = Laufanzeige als Strich für das aktive Programm, 0 = Punkt.</summary>
        public double Lit { get; set; }
        public double Hop { get; set; } = -1;
        public double HopEnd { get; set; }
        public double Centre { get; set; }
        public double Scale { get; set; } = 1;
        public bool Leaving { get; set; }
        public bool Pressed { get; set; }
        public bool Flashing { get; set; }
    }

    private readonly VortexHost _host;
    private readonly GlassPanel _glass = new() { IsBar = true };
    private readonly Marks _marks;
    private readonly Canvas _stage = new();
    private readonly TextBlock _nameText = Ui.Text("", 12.5);
    private readonly Border _name;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(Os.IsMac ? 60 : 120) };
    private List<Tile> _tiles = [];
    private WallpaperFrame? _frame;
    private Tile? _hovered, _dragged;
    private Box _outer;
    private double _icon, _origin, _length, _pointer, _down, _presence, _named, _away = 1;
    private bool _closing, _running, _over, _hidden, _fullscreen, _dragging, _suppress, _menuOpen;
    private long _outside;
    private TimeSpan _last;

    public MonitorDevice Monitor { get; }
    public IntPtr Handle { get; private set; }
    private TaskbarSettings Config => _host.Settings.Current.Taskbar;
    private bool Moves => Config.Dock.Animate;
    private bool IsVertical => Placement.IsVertical(Config);
    /// <summary>Abstand der Symbole zur Außenkante der Leiste. Darin sitzt die Laufanzeige.</summary>
    private double Pad => Math.Round(Config.Size * 0.13);
    private double Along => IsVertical ? _outer.Height : _outer.Width;

    public DockWindow(VortexHost host, MonitorDevice monitor)
    {
        (_host, Monitor) = (host, monitor);
        Title = "VortexUI Dock";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = !host.Preview;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (monitor.Bounds.Left / monitor.Scale, monitor.Bounds.Top / monitor.Scale);
        _marks = new Marks(this) { IsHitTestVisible = false };
        _nameText.MaxWidth = 220;
        _name = new Border { Child = _nameText, Padding = new Thickness(11, 5, 11, 6), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), IsHitTestVisible = false, Opacity = 0 }
            .Res(Border.BackgroundProperty, "PopupBrush").Res(Border.BorderBrushProperty, "StrokeBrush");
        _stage.Children.Add(_name);
        var root = new Grid { Children = { _glass, _marks, _stage } };
        Content = root;
        root.MouseMove += (_, e) => Follow(e);
        root.MouseLeave += (_, _) => { _over = false; foreach (var tile in _tiles) tile.Pressed = false; Run(); };
        root.MouseRightButtonUp += (_, e) => { if (!e.Handled) { e.Handled = true; OpenMenu(BarMenus.Bar(_host), _glass); } };
        root.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _down = Position(e);
            (_dragging, _suppress, _dragged) = (false, false, TileAt(_down));
            if (_dragged is not null) _dragged.Pressed = true;
            Run();
        };
        root.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (_dragged is not null) _dragged.Pressed = false;
            (_suppress, _dragging, _dragged) = (_dragging, false, null);
            Run();
        };
        _watch.Tick += (_, _) => Watch();
    }

    public void Present()
    {
        Handle = new WindowInteropHelper(this).EnsureHandle();
        Attach();
        Rebuild();
        Show();
        ApplyPosition();
        _host.Ticker.Tick += OnTick;
        _host.Wallpaper.Changed += LoadBackdrop;
        _host.MenuToggled += Run;
        LoadBackdrop();
        if (!Moves) _away = 0;
        Run();
    }

    public void CloseForGood()
    {
        if (_closing) return;
        _closing = true;
        _host.Ticker.Tick -= OnTick;
        _host.Wallpaper.Changed -= LoadBackdrop;
        _host.MenuToggled -= Run;
        _watch.Stop();
        if (_running) CompositionTarget.Rendering -= OnFrame;
        Detach();
        Close();
    }

    // ---------------------------------------------------------------- Aufbau

    public void Rebuild()
    {
        var c = Config;
        _glass.Radius = c.Margin < 1 ? 0 : Math.Min(_host.Settings.Current.Theme.CornerRadius, c.Size / 2);
        _glass.Backdrop = c.Style is BarStyle.Glass or BarStyle.Neon;
        _glass.ShowBorder = c.Style != BarStyle.Minimal;
        _glass.ShowGlow = c.Style is BarStyle.Glass or BarStyle.Neon;
        _glass.Neon = c.Style == BarStyle.Neon;
        _glass.Tint = c.Style == BarStyle.Minimal ? 0.012 : Math.Max(0.012, c.Opacity); // Ein Hauch Deckkraft hält die Fläche anklickbar.
        _icon = 0; // Neu messen und alle Inhalte neu anlegen.
        UpdateItems();
        _watch.IsEnabled = c.AutoHide || Os.IsMac;
        if (!c.AutoHide) _hidden = false;
        ApplyPosition();
        Run();
    }

    public void UpdateItems()
    {
        var c = Config;
        var wanted = new List<(string Key, Part Part, BarItem? Item)> { ("start", Part.Start, null) };
        wanted.AddRange(_host.Bars.Items.Where(i => i.Pin is not null || c.Dock.ShowRunning).Select(i => (i.Key, Part.App, (BarItem?)i)));
        if (c.Dock.ShowPlaces) wanted.AddRange([("line", Part.Line, null), ("downloads", Part.Downloads, null), ("trash", Part.Trash, null)]);

        var before = _tiles.ToDictionary(t => t, t => Middle(t));
        var next = new List<Tile>();
        foreach (var (key, part, item) in wanted)
        {
            var tile = _tiles.Find(t => t.Key == key) ?? new Tile { Key = key, Part = part, Grow = _tiles.Count > 0 && Moves ? 0 : 1 };
            (tile.Item, tile.Leaving) = (item, false);
            if (item?.Windows.Count > 0 && tile.Hop >= 0 && !tile.Flashing) tile.HopEnd = Math.Min(tile.HopEnd, (Math.Floor(tile.Hop / DockWave.HopTime) + 1) * DockWave.HopTime); // Es läuft: den Hüpfer noch zu Ende bringen.
            next.Add(tile);
        }
        foreach (var gone in _tiles.Where(t => !next.Contains(t)).ToList())
        {
            gone.Leaving = true;
            next.Insert(Math.Min(_tiles.IndexOf(gone), next.Count), gone);
        }
        _tiles = next;
        Measure();
        Settle();
        if (Moves) foreach (var tile in _tiles) if (before.TryGetValue(tile, out var old)) tile.Slide += old - Middle(tile);
        UpdateStates();
    }

    private static double Middle(Tile t) => (t.From + t.To) / 2;

    /// <summary>Symbolgröße aus der Leistenhöhe. Passt nicht alles in die Breite, schrumpft alles gemeinsam.</summary>
    private void Measure()
    {
        var full = Config.Size - 2 * Pad;
        var area = _host.AreaOf(Monitor);
        var room = (IsVertical ? area.Height : area.Width) - 2 * Config.Margin - 2 * Pad;
        var icon = Math.Floor(Math.Min(full, room / Math.Max(1, _tiles.Where(t => !t.Leaving).Sum(t => Slot(t, 1)))));
        var changed = icon != _icon;
        _icon = icon;
        foreach (var tile in _tiles)
        {
            tile.Slot = Slot(tile, icon);
            if (tile.Part == Part.Line) continue;
            if (tile.Button is null) Create(tile);
            if (changed || tile.Button!.Content is null) Fill(tile);
            if (tile.Part == Part.App) LoadIcon(tile);
        }
    }

    private static double Slot(Tile tile, double icon) => icon * (tile.Part == Part.Line ? 0.42 : 1.16);

    private void Create(Tile tile)
    {
        var button = tile.Button = new Button { RenderTransform = tile.Place, RenderTransformOrigin = Paint.Origin(0, 0) };
        button.SetResourceReference(StyleProperty, "BareButton");
        button.Click += (_, _) => { if (!_suppress) Open(tile); _suppress = false; };
        button.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(MenuFor(tile), button); };
        button.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && tile.Item is { } item) { e.Handled = true; _host.Bars.Launch(item); } };
        _stage.Children.Insert(0, button);
    }

    private void Fill(Tile tile)
    {
        var button = tile.Button!;
        (button.Width, button.Height) = IsVertical ? (Config.Size, tile.Slot) : (tile.Slot, Config.Size);
        FrameworkElement content;
        switch (tile.Part)
        {
            case Part.App:
                tile.Image = new Image { Stretch = Stretch.Uniform, Source = tile.Image?.Source };
                RenderOptions.SetBitmapScalingMode(tile.Image, BitmapScalingMode.HighQuality);
                content = tile.Image;
                break;
            case Part.Start: content = _host.Brand.Element(Config.Brand, _icon); break;
            default: content = Plate(tile.Part == Part.Trash ? "\uE74D" : "\uE896"); break;
        }
        (content.Width, content.Height) = (_icon, _icon);
        (content.HorizontalAlignment, content.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        button.Content = content;
        System.Windows.Automation.AutomationProperties.SetName(button, NameOf(tile));
    }

    /// <summary>Eigene Kachel für Orte. Programmsymbole bringt das System mit, für diese hier zeichnet VortexUI selbst.</summary>
    private Border Plate(string glyph) =>
        new Border { CornerRadius = new CornerRadius(_icon * 0.24), BorderThickness = new Thickness(1), Child = Ui.Glyph(glyph, Math.Round(_icon * 0.5)) }
            .Res(Border.BackgroundProperty, "PressedBrush").Res(Border.BorderBrushProperty, "StrokeBrush");

    private async void LoadIcon(Tile tile)
    {
        var item = tile.Item!;
        var window = item.Windows.FirstOrDefault();
        var key = $"{item.AppId}|{item.Pin?.CustomIcon}|{(item.AppId is null ? window?.Handle : 0)}";
        if (key == tile.IconKey) return;
        tile.IconKey = key;
        var source = await _host.Icons.ForAppAsync(item.AppId, item.Pin?.CustomIcon, window, 128);
        if (key == tile.IconKey && tile.Image is { } image) image.Source = source ?? image.Source ?? IconService.Fallback;
    }

    private static string NameOf(Tile tile) => tile.Part switch { Part.Start => "Startmenü", Part.App => tile.Item!.Name, Part.Downloads => "Downloads", Part.Trash => "Papierkorb", _ => "" };

    // ---------------------------------------------------------------- Bedienung

    private double Position(MouseEventArgs e) { var p = e.GetPosition(_stage); return (IsVertical ? p.Y : p.X) - _origin; }

    /// <summary>Die Welle lässt die Stelle unter dem Zeiger stehen. Deshalb gilt für Treffer einfach die Aufteilung in Ruhe.</summary>
    private Tile? TileAt(double along) => _tiles.Find(t => along >= t.From && along < t.To);

    private void Follow(MouseEventArgs e)
    {
        (_pointer, _over) = (Position(e), true);
        _hovered = TileAt(_pointer);
        if (_dragged?.Item?.Pin is { } pin && e.LeftButton == MouseButtonState.Pressed)
        {
            if (Math.Abs(_pointer - _down) > 9) _dragging = true;
            if (_dragging && _hovered?.Item?.Pin is { } target && target != pin) _host.Bars.MovePin(pin, target);
        }
        Run();
    }

    private void Open(Tile tile)
    {
        if (tile.Part != Part.Start) _host.Menu?.Hide(true);
        switch (tile.Part)
        {
            case Part.Start: _host.ToggleMenu(monitor: Monitor.Handle); break;
            case Part.App when Keyboard.Modifiers == ModifierKeys.Shift: _host.Bars.Launch(tile.Item!); break;
            case Part.App: _host.Bars.Activate(tile.Item!); break;
            case Part.Downloads: Launcher.Open(SystemLinks.Downloads, "Downloads"); break;
            case Part.Trash: Launcher.Open("shell:RecycleBinFolder", "Papierkorb"); break;
        }
    }

    private ContextMenu MenuFor(Tile tile)
    {
        if (tile.Part == Part.App) return BarMenus.App(_host, tile.Item!);
        if (tile.Part == Part.Start) return BarMenus.Start(_host);
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem("Öffnen", "\uE838", () => Open(tile)));
        if (tile.Part == Part.Trash)
        {
            menu.Items.Add(Ui.MenuItem("Papierkorb leeren …", "\uE74D", () =>
            {
                if (VxDialog.Confirm("Papierkorb leeren?", "Alles darin wird endgültig gelöscht und lässt sich nicht zurückholen.", "Leeren", danger: true)) RecycleBin.Empty();
            }));
            return menu;
        }
        try
        {
            var files = new DirectoryInfo(Launcher.ToPath(SystemLinks.Downloads)).EnumerateFiles().Where(f => !f.Attributes.HasFlag(FileAttributes.Hidden) && f.Name[0] != '.').OrderByDescending(f => f.LastWriteTimeUtc).Take(8).ToList();
            if (files.Count > 0) menu.Items.Add(new Separator());
            foreach (var file in files) menu.Items.Add(Ui.MenuItem(file.Name.Length > 48 ? file.Name[..47] + "…" : file.Name, "\uE8A5", () => Launcher.Open(file.FullName, file.Name)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Downloads: " + ex.Message); }
        return menu;
    }

    /// <summary>Lässt das Symbol hüpfen, bis das Programm läuft, höchstens acht Sekunden.</summary>
    public void Bounce(string key, double seconds = 8)
    {
        if (!Moves || !Config.Dock.Bounce || _tiles.Find(t => t.Key == key) is not { Hop: < 0 } tile) return;
        (tile.Hop, tile.HopEnd) = (0, Math.Ceiling(seconds / DockWave.HopTime) * DockWave.HopTime);
        Run();
    }

    public void UpdateStates()
    {
        foreach (var tile in _tiles)
        {
            var flashing = tile.Item is { } item && WantsAttention(item);
            if (flashing && !tile.Flashing) Bounce(tile.Key, DockWave.HopTime * 3);
            tile.Flashing = flashing;
        }
        CheckFullscreen();
        Run();
    }

    // ---------------------------------------------------------------- Lage

    public void ApplyPosition()
    {
        if (_closing || Handle == 0) return;
        if (!_host.Preview) Reserve();
        var c = Config;
        var area = _host.AreaOf(Monitor);
        // Platz für Welle, Name und Hüpfer. An den Seiten steht der Name neben dem Symbol.
        var depth = c.Margin + c.Size + Math.Ceiling(Math.Max(_icon * (c.Dock.Magnify - 1) + (IsVertical ? _nameText.MaxWidth + 40 : 48), _icon * 0.65 + 8));
        _outer = c.Edge switch
        {
            DockEdge.Top => new(area.X, area.Y, area.Width, depth), DockEdge.Left => new(area.X, area.Y, depth, area.Height),
            DockEdge.Right => new(area.Right - depth, area.Y, depth, area.Height), _ => new(area.X, area.Bottom - depth, area.Width, depth),
        };
        WindowPlacer.Place(Handle, WindowPlacer.ToPixels(Monitor, _outer), _host.Preview ? Native.HWND_TOP : Native.HWND_TOPMOST);
        UpdateBackdrop();
        Settle();
    }

    private async void LoadBackdrop()
    {
        var frame = await _host.Wallpaper.GetAsync(Monitor);
        if (_closing || frame is null) return;
        _frame = frame;
        UpdateBackdrop();
    }

    private void UpdateBackdrop() => _glass.SetBackdrop(_frame, new Rect(0, 0, Monitor.WidthDip, Monitor.HeightDip), new Point(_outer.X, _outer.Y));

    private void OnTick() => CheckFullscreen();

    /// <summary>Bei Spielen und Vollbildvideos verschwindet das Dock ganz.</summary>
    private void SetFullscreen(bool on)
    {
        if (_fullscreen == on || _closing) return;
        _fullscreen = on;
        if (on) { Hide(); return; }
        Show();
        ApplyPosition();
    }

    private void Watch()
    {
        if (Monitor.Cursor() is not { } cursor) return;
        var area = _host.AreaOf(Monitor);
        var (x, y) = cursor;
        var inside = x >= 0 && y >= 0 && x <= Monitor.WidthDip && y <= Monitor.HeightDip;
        var depth = Config.Edge switch { DockEdge.Top => y - area.Y, DockEdge.Left => x - area.X, DockEdge.Right => area.Right - x, _ => area.Bottom - y };
        var along = (IsVertical ? y - _outer.Y : x - _outer.X) - _origin;
        var wave = new DockWave(_pointer, _icon, Config.Dock.Magnify, _presence);
        var over = inside && !_hidden && along >= wave.At(0) - Pad && along <= wave.At(_length) + Pad && depth <= Config.Margin + Config.Size + _icon * (Config.Dock.Magnify - 1) * _presence;
        LetThrough(!over);
        if (!Config.AutoHide) return;
        if (_hidden) { if (inside && (Config.Edge == DockEdge.Top ? y : depth) < 2 && !_fullscreen) (_hidden, _outside) = (false, 0); }
        else if (over || _menuOpen || _host.Menu?.IsOpen == true) _outside = 0;
        else if (_outside == 0) _outside = Environment.TickCount64;
        else if (Environment.TickCount64 - _outside > 650) _hidden = true;
        else return;
        Run();
    }

    /// <summary>Alles steht wieder still.</summary>
    partial void OnMoved();
    /// <summary>Klicks neben der Leiste gehören dem Fenster darunter.</summary>
    partial void LetThrough(bool through);

    // ---------------------------------------------------------------- Bewegung

    private void Run()
    {
        if (_running || _closing) return;
        (_running, _last) = (true, TimeSpan.Zero);
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        var seconds = _last == TimeSpan.Zero ? 1.0 / 60 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        if (Step(seconds) || _closing) return;
        _running = false;
        CompositionTarget.Rendering -= OnFrame;
        OnMoved();
    }

    /// <summary>Rechnet einen Augenblick weiter. Falsch, sobald alles stillsteht.</summary>
    private bool Step(double seconds)
    {
        var moves = false;
        double Ease(double value, double target, double speed = 16, double close = 0.002)
        {
            if (Moves) value += (target - value) * (1 - Math.Exp(-speed * seconds)); else value = target;
            if (Math.Abs(target - value) <= close) return target;
            moves = true;
            return value;
        }

        _presence = Ease(_presence, _over && Moves ? 1 : 0);
        _named = Ease(_named, _over && !_dragging && _host.Menu is not { IsOpen: true } && Config.Dock.ShowNames && _hovered is { Part: not Part.Line } ? 1 : 0, 22);
        _away = Ease(_away, _hidden ? 1 : 0, 11);
        foreach (var tile in _tiles)
        {
            tile.Grow = Ease(tile.Grow, tile.Leaving ? 0 : 1, 12);
            tile.Slide = Ease(tile.Slide, 0, 14, 0.2);
            tile.Lit = Ease(tile.Lit, tile.Item is { } item && IsFront(item) ? 1 : 0);
            if (tile.Hop < 0) continue;
            tile.Hop += seconds;
            if (tile.Hop >= tile.HopEnd) tile.Hop = -1; else moves = true;
        }
        foreach (var gone in _tiles.Where(t => t is { Leaving: true, Grow: 0 }).ToList())
        {
            _tiles.Remove(gone);
            if (gone.Button is { } button) _stage.Children.Remove(button);
        }
        Settle();
        return moves;
    }

    private bool IsFront(BarItem item) => item.Windows.Any(w => w.Handle == _host.Windows.Foreground && !w.IsMinimized);

    /// <summary>Überträgt den gerechneten Zustand auf Leiste, Symbole und Namen.</summary>
    private void Settle()
    {
        double at = 0;
        foreach (var tile in _tiles) (tile.From, tile.To) = (at, at += tile.Slot * tile.Grow);
        if (_outer.Width < 1) { _length = at; return; }
        var c = Config;
        // Wird die Leiste länger oder kürzer, wandert ihr Anfang. Der Zeiger steht still, also wandert seine Stelle mit.
        var origin = (Along - at) / 2;
        (_pointer, _length, _origin) = (_pointer + _origin - origin, at, origin);
        var wave = new DockWave(_pointer, _icon, c.Dock.Magnify, _presence);
        double low = _origin + wave.At(0) - Pad, high = _origin + wave.At(at) + Pad, edge = c.Margin - _away * (c.Margin + c.Size + 6);
        var (w, h) = (_outer.Width, _outer.Height);
        _glass.Room = c.Edge switch
        {
            DockEdge.Top => new(low, edge, w - high, h - edge - c.Size), DockEdge.Left => new(edge, low, w - edge - c.Size, h - high),
            DockEdge.Right => new(w - edge - c.Size, low, edge, h - high), _ => new(low, h - edge - c.Size, w - high, edge),
        };
        _glass.InvalidateVisual();
        foreach (var tile in _tiles)
        {
            double a = wave.At(tile.From), b = wave.At(tile.To);
            tile.Scale = tile.Slot > 0 ? (b - a) / tile.Slot : 0;
            tile.Centre = _origin + (a + b) / 2 + tile.Slide;
            if (tile.Button is not { } button) continue;
            var s = tile.Scale;
            // Die Fußpunkte aller Symbole bleiben auf einer Linie, gewachsen wird zur Bildschirmmitte.
            double along = tile.Centre - tile.Slot * s / 2, foot = edge + Pad * (1 - s) + (tile.Hop < 0 ? 0 : 0.6 * _icon * DockWave.Hop(tile.Hop));
            tile.Place.Matrix = c.Edge switch
            {
                DockEdge.Top => new(s, 0, 0, s, along, foot), DockEdge.Left => new(s, 0, 0, s, foot, along),
                DockEdge.Right => new(s, 0, 0, s, w - foot - c.Size * s, along), _ => new(s, 0, 0, s, along, h - foot - c.Size * s),
            };
            button.Opacity = tile.Grow * (tile.Pressed ? 0.7 : 1);
        }
        PlaceName(edge, w, h);
        _marks.InvalidateVisual();
    }

    private void PlaceName(double edge, double w, double h)
    {
        _name.Opacity = _named;
        if (_named == 0 || _hovered is not { Part: not Part.Line } tile) return;
        var text = NameOf(tile);
        if (_nameText.Text != text) _nameText.Text = text;
        _name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _name.DesiredSize;
        var far = edge + Pad + _icon * tile.Scale + 10 + 4 * _named;
        double along = tile.Centre - (IsVertical ? size.Height : size.Width) / 2;
        along = Math.Clamp(along, 4, Math.Max(4, Along - (IsVertical ? size.Height : size.Width) - 4));
        var (x, y) = Config.Edge switch { DockEdge.Top => (along, far), DockEdge.Left => (far, along), DockEdge.Right => (w - far - size.Width, along), _ => (along, h - far - size.Height) };
        Canvas.SetLeft(_name, Math.Round(x));
        Canvas.SetTop(_name, Math.Round(y));
    }

    /// <summary>Trennstrich und Laufanzeigen.</summary>
    private sealed class Marks(DockWindow dock) : Drawn
    {
        protected override void OnRender(DrawingContext dc)
        {
            var c = dock.Config;
            double w = dock._outer.Width, h = dock._outer.Height, edge = c.Margin - dock._away * (c.Margin + c.Size + 6);
            // macOS zeichnet ohne Grafikkarte nur geänderte Stellen neu und vergaß dabei Symbole. Die Fläche über das ganze Fenster erzwingt ein vollständiges Bild.
            if (Os.IsMac) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            // Rechteck aus Lage entlang der Kante und Abstand zu ihr.
            Rect At(double centre, double length, double from, double thick) => c.Edge switch
            {
                DockEdge.Top => new(centre - length / 2, edge + from, length, thick), DockEdge.Left => new(edge + from, centre - length / 2, thick, length),
                DockEdge.Right => new(w - edge - from - thick, centre - length / 2, thick, length), _ => new(centre - length / 2, h - edge - from - thick, length, thick),
            };
            foreach (var tile in dock._tiles)
            {
                if (tile.Part == Part.Line) { dc.DrawRectangle(this.Brush("TrackBrush"), null, At(tile.Centre, 1.4, c.Size * 0.24, c.Size * 0.52)); continue; }
                if (tile is not { Item.Windows.Count: > 0 } && !(tile.Part == Part.Start && dock._host.Menu?.IsOpen == true)) continue;
                var dot = Math.Max(3, dock.Pad * 0.5);
                dc.DrawRoundedRectangle(this.Brush(tile.Lit > 0.5 ? "AccentBrightBrush" : "TextDimBrush"), null, At(tile.Centre, dot + tile.Lit * dot * 2, (dock.Pad - dot) / 2, dot), dot / 2, dot / 2);
            }
        }
    }
}
