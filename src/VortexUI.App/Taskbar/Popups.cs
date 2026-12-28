using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Kleines Glasfenster über der Leiste (Lautstärke, Netzwerk, Kalender …). Schließt sich beim Klick daneben.</summary>
public sealed class FlyoutWindow : Window
{
    private readonly VortexHost _host;
    private readonly TaskbarWindow _bar;
    private readonly WallpaperFrame? _frame;
    private bool _closing, _ready;
    private IntPtr _handle;
    private GlassPanel? _glass;
    private Point _center;
    private Size _size;

    public string Id { get; }

    public FlyoutWindow(string id, VortexHost host, TaskbarWindow bar, WallpaperFrame? frame)
    {
        (Id, _host, _bar, _frame) = (id, host, bar, frame);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Closing += (_, _) => { _closing = true; _host.Windows.ForegroundChanged -= OnForeground; };
        Deactivated += (_, _) => { if (_ready && !_closing) Close(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    public void Present(UIElement content, FrameworkElement anchor)
    {
        var glass = new GlassPanel { Tint = 0.86, Child = new Border { Child = content, Padding = new Thickness(18) } };
        Content = _glass = glass;
        var origin = anchor.TranslatePoint(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2), _bar);
        _center = new Point(_bar.Outer.X + origin.X, _bar.Outer.Y + origin.Y);

        var handle = new WindowInteropHelper(this).EnsureHandle();
        Native.AddExStyle(handle, Native.WS_EX_TOOLWINDOW, Native.WS_EX_APPWINDOW);
        _handle = handle;
        var edge = Fit();
        Show();
        _size = default;
        Fit(); // Erst nach dem Anzeigen steht fest, auf welchem Monitor und in welcher Skalierung das Fenster liegt.
        Anim.FadeIn(glass, 150, edge == DockEdge.Top ? -10 : 10);
        WindowActions.ForceForeground(handle);
        // Beim Holen des Vordergrunds wechselt der Fokus mehrfach. Erst wenn das vorbei ist, bedeutet ein Wechsel "Klick daneben".
        _host.Windows.ForegroundChanged += OnForeground;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _ready = true);
    }

    /// <summary>Kante, an der die Leiste liegt. Bei einer freien Leiste die, zu der sie am ehesten gehört.</summary>
    public static DockEdge SideOf(TaskbarSettings config, Box bar, Box monitor) => config.Edge != DockEdge.Free ? config.Edge
        : config.FreeVertical ? (bar.X > monitor.CenterX ? DockEdge.Right : DockEdge.Left) : bar.Y > monitor.CenterY ? DockEdge.Bottom : DockEdge.Top;

    /// <summary>Passt Größe und Platz an den Inhalt an. Wird auch gerufen, wenn der Inhalt im offenen Zustand wächst oder schrumpft.</summary>
    public DockEdge Fit()
    {
        var config = _host.Settings.Current.Taskbar;
        var b = _bar.Bounds;
        double cx = _center.X, cy = _center.Y;
        const double gap = 10;
        var monitor = new Box(0, 0, _bar.Monitor.WidthDip, _bar.Monitor.HeightDip);
        var edge = SideOf(config, b, monitor);
        if (_glass is not { } glass || _closing) return edge;
        glass.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = glass.DesiredSize;
        if (size == _size) return edge;
        _size = size;
        var box = edge switch
        {
            DockEdge.Top => new Box(cx - size.Width / 2, b.Bottom + gap, size.Width, size.Height),
            DockEdge.Left => new Box(b.Right + gap, cy - size.Height / 2, size.Width, size.Height),
            DockEdge.Right => new Box(b.X - gap - size.Width, cy - size.Height / 2, size.Width, size.Height),
            _ => new Box(cx - size.Width / 2, b.Y - gap - size.Height, size.Width, size.Height),
        };
        box = box.ClampInto(new Box(gap, gap, monitor.Width - 2 * gap, monitor.Height - 2 * gap));
        glass.SetBackdrop(_frame, new Rect(0, 0, monitor.Width, monitor.Height), new Point(box.X, box.Y));
        WindowPlacer.Place(_handle, WindowPlacer.ToPixels(_bar.Monitor, box), Native.HWND_TOPMOST);
        return edge;
    }

    private void OnForeground(IntPtr hwnd) => _host.Ui(() => { if (_ready && !_closing && hwnd != _handle && Native.GetForegroundWindow() != _handle) Close(); });
}

/// <summary>
/// Live-Vorschau offener Fenster. Die Bilder zeichnet der Desktop Window Manager direkt. Das funktioniert nur in
/// Fenstern ohne Alphakanal, daher ist dies ein normales Fenster mit abgerundeten Ecken von Windows 11.
/// </summary>
public sealed class PreviewWindow : Window
{
    private const double CardWidth = 232, ImageHeight = 138, Pad = 10, TitleHeight = 32;

    private readonly VortexHost _host;
    private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(Pad / 2) };
    private readonly List<IntPtr> _thumbs = [];
    private readonly DispatcherTimer _dismiss = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private readonly IntPtr _handle;
    private BarItem? _item;
    private bool _closing;

    public bool IsShown { get; private set; }

    public PreviewWindow(VortexHost host)
    {
        _host = host;
        Title = "VortexUI Vorschau";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = _panel;
        _handle = new WindowInteropHelper(this).EnsureHandle();
        Native.AddExStyle(_handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, Native.WS_EX_APPWINDOW);
        var round = 2;
        Native.DwmSetWindowAttribute(_handle, 33 /* CORNER_PREFERENCE */, ref round, 4);
        _dismiss.Tick += (_, _) => { if (!IsMouseOver) Dismiss(); else _dismiss.Stop(); };
        MouseLeave += (_, _) => DismissSoon();
        MouseEnter += (_, _) => _dismiss.Stop();
    }

    public void Present(AppButton anchor, BarItem item, TaskbarWindow bar)
    {
        _dismiss.Stop();
        if (item.Windows.Count == 0) { Dismiss(); return; }
        ClearThumbs();
        _item = item;
        Background = ThemeService.Solid(ThemeService.Mix(_host.Theme.Panel, _host.Theme.Accent, 0.07));
        var accent = _host.Theme.Accent;
        var border = accent.R | accent.G << 8 | accent.B << 16;
        Native.DwmSetWindowAttribute(_handle, 34 /* BORDER_COLOR */, ref border, 4);

        var monitor = new Box(0, 0, bar.Monitor.WidthDip, bar.Monitor.HeightDip);
        var windows = item.Windows.Take(Math.Max(1, (int)((monitor.Width - 60) / (CardWidth + Pad)))).ToList();
        _panel.Children.Clear();
        foreach (var w in windows) _panel.Children.Add(Card(w));
        double width = windows.Count * (CardWidth + Pad) + Pad, height = TitleHeight + ImageHeight + 2 * Pad;

        var origin = anchor.TranslatePoint(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2), bar);
        var b = bar.Bounds;
        double cx = bar.Outer.X + origin.X, cy = bar.Outer.Y + origin.Y;
        double gap = BarMotionDriver.Active ? 15 : 8; // Platz für die Wölbung unter dem Symbol
        var box = (FlyoutWindow.SideOf(_host.Settings.Current.Taskbar, b, monitor) switch
        {
            DockEdge.Top => new Box(cx - width / 2, b.Bottom + gap, width, height),
            DockEdge.Left => new Box(b.Right + gap, cy - height / 2, width, height),
            DockEdge.Right => new Box(b.X - gap - width, cy - height / 2, width, height),
            _ => new Box(cx - width / 2, b.Y - gap - height, width, height),
        }).ClampInto(new Box(8, 8, monitor.Width - 16, monitor.Height - 16));

        WindowPlacer.Place(_handle, WindowPlacer.ToPixels(bar.Monitor, box), Native.HWND_TOPMOST);
        if (!IsShown) { Show(); IsShown = true; }
        WindowPlacer.Place(_handle, WindowPlacer.ToPixels(bar.Monitor, box), Native.HWND_TOPMOST);

        var scale = bar.Monitor.Scale;
        for (var i = 0; i < windows.Count; i++)
        {
            if (Native.DwmRegisterThumbnail(_handle, windows[i].Handle, out var thumb) != 0) continue;
            _thumbs.Add(thumb);
            Native.DwmQueryThumbnailSourceSize(thumb, out var source);
            if (source.Width <= 0 || source.Height <= 0) continue;
            double areaW = CardWidth - 12, fit = Math.Min(areaW / source.Width, ImageHeight / source.Height);
            double w = source.Width * fit, h = source.Height * fit;
            double x = Pad + i * (CardWidth + Pad) + 6 + (areaW - w) / 2, y = Pad + TitleHeight + (ImageHeight - h) / 2 - 4;
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = 0x1 | 0x4 | 0x8, opacity = 255, fVisible = true,
                rcDestination = new RECT((int)(x * scale), (int)(y * scale), (int)((x + w) * scale), (int)((y + h) * scale)),
            };
            Native.DwmUpdateThumbnailProperties(thumb, ref props);
        }
    }

    private Border Card(AppWindow window)
    {
        var title = Ui.Text(window.Title, 12);
        title.Margin = new Thickness(10, 0, 4, 0);
        var head = new DockPanel { Height = TitleHeight - 4, VerticalAlignment = VerticalAlignment.Top };
        var close = Ui.Icon("\uE711", () => _host.Motion.Close(window.Handle), "Schließen", 10, 26);
        close.Focusable = false;
        head.Children.Add(close.Dock(Dock.Right));
        head.Children.Add(title);
        var card = new Border { Width = CardWidth, Height = TitleHeight + ImageHeight, Margin = new Thickness(Pad / 2), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Child = head, Cursor = Cursors.Hand };
        card.MouseEnter += (_, _) => card.Res(Border.BackgroundProperty, "HoverBrush");
        card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
        card.MouseLeftButtonUp += (_, _) => { Dismiss(); _host.Motion.Activate(window.Handle); };
        card.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) _host.Motion.Close(window.Handle); };
        return card;
    }

    /// <summary>Schließt die Vorschau, wenn eines der gezeigten Fenster inzwischen weg ist.</summary>
    public void Validate()
    {
        if (IsShown && _item is not null && _item.Windows.Any(w => !Native.IsWindow(w.Handle))) Dismiss();
    }

    public void DismissSoon() { if (IsShown) { _dismiss.Stop(); _dismiss.Start(); } }

    public void Dismiss()
    {
        _dismiss.Stop();
        if (!IsShown) return;
        IsShown = false;
        ClearThumbs();
        if (!_closing) Hide();
    }

    private void ClearThumbs()
    {
        foreach (var thumb in _thumbs) Native.DwmUnregisterThumbnail(thumb);
        _thumbs.Clear();
    }

    public void CloseForGood() { _closing = true; Dismiss(); Close(); }
}
