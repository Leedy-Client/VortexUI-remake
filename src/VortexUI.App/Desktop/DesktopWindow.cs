using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shapes;

namespace VortexUI.App;

/// <summary>
/// Der VortexUI-Desktop eines Monitors: ein randloses Fenster, das fest am unteren Ende der Fensterreihenfolge liegt,
/// direkt über dem Windows-Desktop. Es taucht nicht in Alt+Tab auf und lässt sich nicht minimieren.
/// </summary>
public sealed partial class DesktopWindow : Window
{
    private readonly VortexHost _host;
    private readonly Image _back = new() { Stretch = Stretch.Fill };
    private readonly Image _front = new() { Stretch = Stretch.Fill, Opacity = 0 };
    private readonly Rectangle _dim = new() { Fill = Brushes.Black, IsHitTestVisible = false };
    private readonly PetalLayer _petals = new();
    private readonly Canvas _canvas = new();
    private readonly Grid _media = new() { IsHitTestVisible = false }, _overlay = new();
    private readonly Canvas _stage = new();
    private VideoLayer? _video;
    private StreamLayer? _stream;
    private readonly Dictionary<string, WidgetHost> _widgets = [];
    private WallpaperFrame? _frame;
    private bool _closing, _covered, _editing, _playerFills;
    public bool IsCovered => _covered;

    public MonitorDevice Monitor { get; }
    public IntPtr Handle { get; private set; }
    public Box Area => new(0, 0, Monitor.WidthDip, Monitor.HeightDip);
    public Box FreeArea => HasTaskbar ? Placement.FreeArea(_host.Settings.Current.Taskbar, _host.AreaOf(Monitor)) : _host.AreaOf(Monitor);
    private bool HasTaskbar => !_host.Preview && (Monitor.IsPrimary || _host.Settings.Current.Monitors.TaskbarOnAll);

    public DesktopWindow(VortexHost host, MonitorDevice monitor)
    {
        _host = host;
        Monitor = monitor;
        Title = "VortexUI Desktop";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = ThemeService.Solid(host.Theme.Panel);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.Bounds.Left; Top = monitor.Bounds.Top; Width = 400; Height = 300;
        RenderOptions.SetBitmapScalingMode(_back, BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(_front, BitmapScalingMode.HighQuality);
        var root = new Grid { Children = { _back, _front, _media, _dim, _petals, _canvas, _stage, _overlay } };
        Content = root;
        if (host.Preview)
        {
            (Title, WindowStyle, ResizeMode, ShowInTaskbar, ShowActivated) = ($"VortexUI Vorschau {monitor.DeviceName[^1]}", WindowStyle.SingleBorderWindow, ResizeMode.CanMinimize, true, false); // Ohne Aktivierung, damit die Vorschau niemandem den Fokus nimmt.
            (root.Width, root.Height, Width, Height, SizeToContent) = (monitor.WidthDip, monitor.HeightDip, double.NaN, double.NaN, SizeToContent.WidthAndHeight); // Avalonia hält an einer festen Breite fest.
            (Left, Top) = (monitor.Bounds.Left / monitor.Scale, monitor.Bounds.Top / monitor.Scale);
            Icon = AppFiles.WindowIcon;
            StateChanged += (_, _) => SetCovered(WindowState == WindowState.Minimized);
        }

        this.MouseRightButtonUp += (_, e) => { if (!e.Handled) OpenContextMenu(); };
        this.MouseLeftButtonDown += (_, _) => { _host.Menu?.Hide(true); Keyboard.Focus(this); };
        this.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _host.Desktop.EditMode) { _host.Desktop.SetEditMode(false); e.Handled = true; } };
    }

    public void Present()
    {
        Handle = new WindowInteropHelper(this).EnsureHandle();
        if (!_host.Preview) Attach();
        LoadWidgets();
        ApplySettings();
        LoadWallpaper();
        Show();
        if (!_host.Preview) Settle();
    }

    // ---------------------------------------------------------------- Hintergrund

    public async void LoadWallpaper()
    {
        ShowMedia();
        var frame = await _host.Wallpaper.GetAsync(Monitor);
        if (_closing || frame is null || frame == _frame) return;
        var first = _frame is null;
        _frame = frame;
        if (first) { _back.Source = frame.Image; }
        else
        {
            _front.Source = frame.Image;
            Anim.To(_front, OpacityProperty, 1, 900, from: 0, done: () =>
            {
                if (_frame != frame) return;
                _back.Source = frame.Image;
                _front.BeginAnimation(OpacityProperty, null);
                _front.Opacity = 0;
                _front.Source = null; // Altes Bild freigeben.
            });
        }
        if (Monitor.IsPrimary && _host.Theme.UsePalette(_host.Settings.Current.Theme.Adaptive.Accent ? frame.Map.ExtractPalette() : null)) _host.RefreshTheme();
        UpdateBackdrops();
    }

    private void UpdateBackdrops()
    {
        foreach (var w in _widgets.Values) w.UpdateBackdrop(_frame, Area, _video?.Live);
    }

    /// <summary>Startet, wechselt oder beendet das Video dieses Monitors.</summary>
    private void ShowMedia()
    {
        var source = _host.Wallpaper.SourceFor(Monitor.Key);
        if (_video is not null && (source.Kind != SourceKind.Video || !source.Path.Equals(_video.Path, StringComparison.OrdinalIgnoreCase)))
        {
            var old = _video;
            _video = null;
            old.LiveChanged -= UpdateBackdrops;
            Anim.To(old, OpacityProperty, 0, 500, done: () => { _media.Children.Remove(old); old.Close(); });
        }
        if (_stream is not null && (source.Kind != SourceKind.Web || source.Path != _stream.Source.Path))
        {
            _stream.Close();
            _media.Children.Remove(_stream);
            _stage.Children.Remove(_stream);
            _stream = null;
        }
        if (source.Kind == SourceKind.Video && _video is null)
        {
            _video = new VideoLayer(_host, Monitor, source.Path);
            _video.LiveChanged += UpdateBackdrops;
            _media.Children.Add(_video);
            _host.Video.SetCovered(_video, _covered);
        }
        if (source.Kind == SourceKind.Web && _stream is null)
        {
            _stream = new StreamLayer(_host, source);
            _stream.SetCovered(_covered);
            if (_stream.IsYouTube) _stage.Children.Add(_stream); else _media.Children.Add(_stream);
        }
        PlaceStream();
        UpdatePetals(); // Hängt davon ab, ob ein Video läuft.
        UpdateBackdrops();
    }

    /// <summary>
    /// YouTube verbietet, den Player zu überdecken. Er bekommt deshalb die größte freie Fläche oder den ganzen Schirm,
    /// dann ohne Widgets, Blütenblätter und Abdunkelung.
    /// </summary>
    private void PlaceStream()
    {
        var player = _stream is { IsYouTube: true } ? _stream : null;
        _playerFills = player is not null && _host.Settings.Current.Desktop.Video.Stream == StreamLayout.Full;
        _canvas.Visibility = _playerFills ? Visibility.Collapsed : Visibility.Visible;
        if (player is null) return;
        var box = _playerFills ? FreeArea : LayoutMath.LargestFree([.. _widgets.Values.Select(w => w.Box)], FreeArea, 16.0 / 9, 20, 356);
        player.Visibility = box is null ? Visibility.Collapsed : Visibility.Visible;
        if (box is not { } b) { _host.Video.Report("Für den YouTube-Player ist zwischen den Widgets kein Platz. Verschiebe Widgets oder wähle „Ganzer Bildschirm“."); return; }
        Canvas.SetLeft(player, b.X); Canvas.SetTop(player, b.Y);
        (player.Width, player.Height) = (b.Width, b.Height);
    }

    public void ApplySettings()
    {
        var s = _host.Settings.Current;
        _dim.Opacity = s.Desktop.Dim;
        _video?.Apply();
        _stream?.Apply();
        _petals.Configure(s.Desktop.PetalCount, _host.Theme.Accent2);
        UpdatePetals();
        foreach (var w in _widgets.Values) { w.ApplyTheme(); w.UpdateBackdrop(_frame, Area, _video?.Live); }
        PlaceWidgets();
        PlaceStream();
        if (Monitor.IsPrimary && _frame is not null && _host.Theme.UsePalette(s.Theme.Adaptive.Accent ? _frame.Map.ExtractPalette() : null)) _host.Ui(_host.RefreshTheme);
    }

    public void SetCovered(bool covered)
    {
        if (_covered == covered) return;
        _covered = covered;
        UpdatePetals();
        if (_video is not null) _host.Video.SetCovered(_video, covered);
        _stream?.SetCovered(covered);
        var pause = covered && _host.Settings.Current.Animations.PauseWhenCovered;
        foreach (var w in _widgets.Values) w.SetCovered(pause);
    }

    private void UpdatePetals()
    {
        var s = _host.Settings.Current;
        var battery = s.Animations.PauseOnBattery && BatteryState.Read() is { Present: true, OnAc: false };
        var saving = (_video is not null || _stream is not null) && s.Desktop.Video.Quality != VideoQuality.Best;
        _petals.SetRunning(s.Desktop.Petals && !_playerFills && !saving && Anim.Enabled && !battery && !(_covered && s.Animations.PauseWhenCovered));
    }

    // ---------------------------------------------------------------- Widgets

    public void LoadWidgets()
    {
        var wanted = _host.Settings.Layouts.Active.Widgets.Where(IsMine).ToList();
        foreach (var gone in _widgets.Where(p => wanted.All(w => w.Id != p.Key || !ReferenceEquals(w, p.Value.Instance))).ToList())
        {
            _widgets.Remove(gone.Key);
            gone.Value.Stop();
            Anim.To(gone.Value, OpacityProperty, 0, 160, done: () => _canvas.Children.Remove(gone.Value));
        }
        foreach (var instance in wanted)
        {
            if (_widgets.ContainsKey(instance.Id) || WidgetRegistry.For(_host, instance) is not { } info) continue;
            try
            {
                var host = new WidgetHost(_host, this, instance, info);
                _widgets[instance.Id] = host;
                _canvas.Children.Add(host);
                PlaceWidgets();
                host.UpdateBackdrop(_frame, Area, _video?.Live);
                host.SetEditMode(_host.Desktop.EditMode);
                host.Start();
                if (_covered) host.SetCovered(_host.Settings.Current.Animations.PauseWhenCovered);
                Anim.FadeIn(host, 260, 14);
            }
            catch (Exception ex) { Log.Error($"Widget {instance.Type}", ex); }
        }
    }

    private void PlaceWidgets()
    {
        var shown = _host.Settings.Layouts.Active.Widgets.Where(w => _widgets.TryGetValue(w.Id, out var h) && ReferenceEquals(h.Instance, w)).ToList();
        foreach (var w in shown)
        {
            if (WidgetRegistry.For(_host, w) is not { } info) continue;
            (w.Width, w.Height) = (Math.Max(w.Width, info.MinWidth), Math.Max(w.Height, info.MinHeight));
        }
        var boxes = LayoutMath.Arrange(shown, Area.Width, Area.Height, FreeArea, _host.Desktop.LeastSize);
        for (var i = 0; i < shown.Count; i++) _widgets[shown[i].Id].Apply(boxes[i]);
    }

    /// <summary>Nach dem Verschieben liegt ein Widget über einem anderen Bildteil.</summary>
    public void WidgetMoved(WidgetHost widget)
    {
        widget.UpdateBackdrop(_frame, Area, _video?.Live);
        PlaceStream();
    }

    private bool IsMine(WidgetInstance w) =>
        w.Visible && (w.Monitor == WidgetInstance.PrimaryMonitor ? Monitor.IsPrimary : w.Monitor == Monitor.Key && !Monitor.IsPrimary
            || w.Monitor == Monitor.Key && Monitor.IsPrimary);

    public WidgetHost? FindWidget(string id) => _widgets.GetValueOrDefault(id);

    public IEnumerable<Box> OtherBoxes(WidgetHost self) => _widgets.Values.Where(w => w != self).Select(w => w.Box);

    public void BringToFront(WidgetHost widget)
    {
        foreach (var w in _widgets.Values) Panel.SetZIndex(w, w == widget ? 1 : 0);
    }

    // ---------------------------------------------------------------- Bearbeitungsmodus, Menüs, Hinweise

    public void SetEditMode(bool on)
    {
        // Beim Bearbeiten liegt der Desktop vorn, sonst verdecken offene Fenster Widgets und Werkzeugleiste. Danach geht er wieder nach unten.
        _editing = on;
        if (!_host.Preview) Lift(on);
        foreach (var w in _widgets.Values) w.SetEditMode(on);
        _overlay.Children.Clear();
        if (!on) return;
        var glass = new GlassPanel { Radius = 16, Tint = 0.8 };
        glass.SetBackdrop(_frame, new Rect(0, 0, Area.Width, Area.Height), new Point(Area.CenterX - 330, FreeArea.Bottom - 90));
        var add = Ui.Button(Ui.Row(8, Ui.Glyph("\uE710", 13), Ui.Text("Widget")), () => { }, "CardButton");
        System.Windows.Automation.AutomationProperties.SetName(add, "Widget hinzufügen");
        add.Click += (_, _) => OpenMenu(add, _host.Desktop.AddWidgetMenu(this));
        var layouts = Ui.Button(Ui.Row(8, Ui.Glyph("\uE80A", 13), Ui.Text("Layouts")), () => { }, "CardButton");
        System.Windows.Automation.AutomationProperties.SetName(layouts, "Layouts");
        layouts.Click += (_, _) => OpenMenu(layouts, _host.Desktop.LayoutMenu());
        var done = Ui.Button("Fertig", () => _host.Desktop.SetEditMode(false), "AccentButton");
        var label = Ui.Column(1, Ui.Text("Desktop bearbeiten", 14, weight: FontWeights.SemiBold), Ui.Text("Ziehen zum Verschieben, Ecke zum Skalieren, Esc beendet", 11.5, "TextDimBrush"));
        glass.Child = new Border { Padding = new Thickness(18, 10, 12, 10), Child = Ui.Row(10, label, new Border { Width = 14 }, add, layouts, done) };
        glass.HorizontalAlignment = HorizontalAlignment.Center;
        glass.VerticalAlignment = VerticalAlignment.Bottom;
        glass.Margin = new Thickness(0, 0, 0, Area.Bottom - FreeArea.Bottom + 24);
        _overlay.Children.Add(glass);
        Anim.FadeIn(glass);
    }

    private static void OpenMenu(FrameworkElement owner, IEnumerable<MenuItem> items)
    {
        var menu = new ContextMenu();
        foreach (var item in items) menu.Items.Add(item);
        Ui.OpenMenu(menu, owner, System.Windows.Controls.Primitives.PlacementMode.Top);
    }

    public void ShowToast(string text, double seconds = 1.8)
    {
        var glass = new GlassPanel { Radius = 18, Tint = 0.85, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 40, 0, 0), IsHitTestVisible = false };
        glass.Child = new Border { Padding = new Thickness(22, 11, 22, 11), Child = new TextBlock { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap, MaxWidth = 640 }.Res(TextBlock.ForegroundProperty, "TextBrush").Res(TextBlock.FontFamilyProperty, "UiTextFont") };
        glass.SetBackdrop(_frame, new Rect(0, 0, Area.Width, Area.Height), new Point(Area.CenterX - 160, 40));
        _overlay.Children.Add(glass);
        Anim.FadeIn(glass);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => { timer.Stop(); Anim.To(glass, OpacityProperty, 0, 260, done: () => _overlay.Children.Remove(glass)); };
        timer.Start();
    }

    private void OpenContextMenu()
    {
        var menu = new ContextMenu();
        var add = Ui.MenuItem("Widget hinzufügen", "\uE710", null);
        foreach (var item in _host.Desktop.AddWidgetMenu(this)) add.Items.Add(item);
        menu.Items.Add(add);
        var hidden = _host.Settings.Layouts.Active.Widgets.Where(w => !w.Visible).ToList();
        if (hidden.Count > 0)
        {
            var show = Ui.MenuItem("Ausgeblendete Widgets", "\uE7B3", null);
            foreach (var w in hidden)
                if (WidgetRegistry.For(_host, w) is { } info) show.Items.Add(Ui.MenuItem(info.Name, info.Glyph, () => _host.Desktop.SetVisible(w, true)));
            menu.Items.Add(show);
        }
        menu.Items.Add(Ui.MenuItem(_host.Desktop.EditMode ? "Bearbeiten beenden" : "Desktop bearbeiten", "\uE70F", () => _host.Desktop.SetEditMode(!_host.Desktop.EditMode)));
        var layouts = Ui.MenuItem("Layouts", "\uE80A", null);
        foreach (var item in _host.Desktop.LayoutMenu()) layouts.Items.Add(item);
        menu.Items.Add(layouts);
        menu.Items.Add(new Separator());
        var wallpaper = Ui.MenuItem("Hintergrund", "\uE91B", null);
        wallpaper.Items.Add(Ui.MenuItem("Eigenes Bild wählen …", "\uE8B9", () =>
        {
            if (Form.PickImage(null) is { } file) _host.Settings.Update(SettingsSection.Desktop, s => { s.Desktop.Mode = WallpaperMode.Single; s.Desktop.WallpaperPath = file; });
        }));
        wallpaper.Items.Add(Ui.MenuItem("Nächster Hintergrund", "\uE72A", _host.Wallpaper.Next));
        foreach (var preset in ThemeService.Presets)
        {
            var item = Ui.MenuItem(preset.Name, null, () => _host.Theme.Select(preset.Id));
            item.IsChecked = _host.Settings.Current.Theme.Preset == preset.Id && _host.Settings.Current.Desktop.Mode == WallpaperMode.Theme;
            wallpaper.Items.Add(item);
        }
        menu.Items.Add(wallpaper);
        menu.Items.Add(Ui.MenuItem("Desktop-Ordner öffnen", "\uE8FC", () => Launcher.Open("shell:Desktop")));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Hintergrund bearbeiten", "\uE91B", () => _host.ShowSettings("background")));
        menu.Items.Add(Ui.MenuItem("Einstellungen", "\uE713", () => _host.ShowSettings()));
        menu.Items.Add(Ui.MenuItem("VortexUI beenden", "\uE7E8", _host.Exit));
        Ui.OpenMenu(menu, this);
    }

    public void CloseForGood()
    {
        _closing = true;
        _petals.SetRunning(false);
        if (_video is not null) { _video.LiveChanged -= UpdateBackdrops; _video.Close(); _video = null; }
        _stream?.Close();
        foreach (var w in _widgets.Values) w.Stop();
        _widgets.Clear();
        if (Handle != 0) Detach();
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_closing)
        {
            e.Cancel = true;
            if (_host.Preview) _host.Ui(_host.Exit); // Fenster der Vorschau schließen beendet die Vorschau.
        }
        base.OnClosing(e);
    }
}
