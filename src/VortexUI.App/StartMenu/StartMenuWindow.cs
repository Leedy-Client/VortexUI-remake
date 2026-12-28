using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>
/// Das VortexUI-Startmenü. Wird einmal erzeugt und danach nur ein- und ausgeblendet, damit es beim Druck
/// auf die Windows-Taste ohne Verzögerung erscheint.
/// </summary>
public sealed class StartMenuWindow : Window
{
    private readonly VortexHost _host;
    private readonly GlassPanel _glass = new();
    private readonly TranslateTransform _move = new();
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly TextBox _search = new();
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly Dictionary<string, RadioButton> _nav = [];
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private StartMenuPages _pages = null!;
    private IntPtr _handle;
    private MonitorDevice? _monitor;
    private bool _closing, _hiding, _dragging;
    private Point _dragStart;
    private Box _box;

    private bool _isOpen;
    public bool IsOpen { get => _isOpen; private set { if (_isOpen == value) return; _isOpen = value; _host.OnMenuToggled(); } }
    private StartMenuSettings Config => _host.Settings.Current.StartMenu;

    public StartMenuWindow(VortexHost host)
    {
        _host = host;
        Title = "VortexUI Startmenü";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        _glass.RenderTransform = new TransformGroup { Children = { _zoom, _move } };
        _glass.RenderTransformOrigin = new Point(0.5, 0.5);
        _glass.Opacity = 0;
        Content = _glass;
        _pages = new StartMenuPages(host, this);
        Build();
        Deactivated += (_, _) => { if (IsOpen) Hide(true); };
        PreviewKeyDown += OnKey;
        PreviewTextInput += (_, e) => { if (!_search.IsKeyboardFocused && e.Text.Length > 0 && !char.IsControl(e.Text[0])) { _search.Focus(); _search.AppendText(e.Text); _search.CaretIndex = _search.Text.Length; e.Handled = true; } };
        _search.TextChanged += (_, _) => { _searchDelay.Stop(); _searchDelay.Start(); };
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); RunSearch(); };
        AppCatalog.Updated += OnCatalog;
    }

    private void OnCatalog() => _host.Ui(() => { _pages.Invalidate(); if (IsOpen && _search.Text.Length == 0) Navigate(CurrentPage); });

    private string CurrentPage => _nav.FirstOrDefault(n => n.Value.IsChecked == true).Key ?? "home";

    public void Prepare()
    {
        _handle = new WindowInteropHelper(this).EnsureHandle();
        Native.AddExStyle(_handle, Native.WS_EX_TOOLWINDOW, Native.WS_EX_APPWINDOW);
        var on = 1;
        Native.DwmSetWindowAttribute(_handle, 3, ref on, 4);
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { if (!IsOpen) Navigate("home"); });
    }

    public void Refresh()
    {
        var page = CurrentPage;
        _pages.Invalidate();
        Build();
        if (!IsOpen) return;
        Position();
        if (_search.Text.Length > 0) RunSearch(); else Navigate(page);
    }

    // ---------------------------------------------------------------- Aufbau

    private void Build()
    {
        _nav.Clear();
        (_search.Parent as Panel)?.Children.Remove(_search);
        (_page.Parent as Panel)?.Children.Remove(_page);
        _glass.Tint = Config.Opacity;

        var brand = Ui.Row(10, _host.Settings.Current.Taskbar.Brand is { InStartMenu: true } own ? _host.Brand.Element(own, 34) : Ui.Logo(34), Ui.Text("VortexUI", 16, weight: FontWeights.SemiBold, display: true));
        var brandArea = new Border { Child = brand, Background = Brushes.Transparent, Padding = new Thickness(12, 6, 6, 16) };
        brandArea.MouseLeftButtonDown += BeginDrag;
        brandArea.MouseMove += Drag;
        brandArea.MouseLeftButtonUp += (_, _) => { if (_dragging) { _dragging = false; brandArea.ReleaseMouseCapture(); _host.Settings.SaveSoon(); } };
        if (Config.Position == MenuPosition.Free) { brandArea.Cursor = Cursors.SizeAll; brandArea.ToolTip = "Ziehen, um das Menü zu verschieben"; }

        var rail = new DockPanel { Width = 176, LastChildFill = false };
        rail.Children.Add(brandArea.Dock(Dock.Top));
        AddNav(rail, "home", "\uE80F", "Start");
        AddNav(rail, "apps", "\uE71D", "Alle Apps");
        AddNav(rail, "system", "\uE770", "System");
        rail.Children.Add(Ui.Divider(8).Dock(Dock.Top));
        AddLink(rail, "\uECA5", "Widgets", "widgets");
        AddLink(rail, "\uE790", "Design", "theme");
        AddLink(rail, "\uE713", "Einstellungen", null);
        rail.Children.Add(UserRow().Dock(Dock.Bottom));

        _search.Res(StyleProperty, "PlainTextBox");
        _search.FontSize = 14;
        _search.VerticalAlignment = VerticalAlignment.Center;
        var field = Ui.WithHint(_search, "Apps, Dateien oder Befehle suchen");
        field.Margin = new Thickness(12, 0, 0, 0);
        field.Children.OfType<TextBlock>().First().With(hint => (hint.FontSize, hint.Margin) = (14, new Thickness(2, 0, 0, 0)));
        var searchBox = new Border { Height = 46, BorderThickness = new Thickness(1), Padding = new Thickness(14, 0, 14, 0), Child = Ui.Columns((Ui.Auto, Ui.Glyph("\uE721", 16, "TextDimBrush")), (Ui.Star, field)), Cursor = Cursors.IBeam }
            .Res(Border.BackgroundProperty, "CardBrush").Res(Border.BorderBrushProperty, "StrokeBrush").Res(Border.CornerRadiusProperty, "ItemRadius");
        searchBox.MouseLeftButtonDown += (_, _) => _search.Focus();

        var content = new Grid { Margin = new Thickness(18, 0, 0, 0), RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        content.Children.Add(searchBox);
        content.Children.Add(_page.At(1));
        _page.Margin = new Thickness(0, 14, 0, 0);
        var grid = Ui.Columns((Ui.Auto, rail), (Ui.Star, content));
        grid.Margin = new Thickness(16);
        _glass.Child = grid;
    }

    private void AddNav(DockPanel rail, string id, string glyph, string name)
    {
        var item = new RadioButton { GroupName = "startnav", Content = Ui.Row(14, Ui.Glyph(glyph, 16, "TextBrush"), new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }), Focusable = false }.Res(StyleProperty, "NavItem");
        item.Click += (_, _) => { _search.Clear(); _searchDelay.Stop(); Navigate(id); }; // Sonst springt die verzögerte Suche zurück auf Start.
        _nav[id] = item;
        rail.Children.Add(item.Dock(Dock.Top));
    }

    private void AddLink(DockPanel rail, string glyph, string name, string? page)
    {
        var item = new RadioButton { Content = Ui.Row(14, Ui.Glyph(glyph, 16, "TextBrush"), new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }), Focusable = false }.Res(StyleProperty, "NavItem");
        item.Checked += (_, _) => { item.IsChecked = false; _host.ShowSettings(page); };
        rail.Children.Add(item.Dock(Dock.Top));
    }

    private DockPanel UserRow()
    {
        var name = UserInfo.DisplayName;
        var avatar = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17) };
        if (UserInfo.Picture is { } picture) avatar.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        else { avatar.Res(Border.BackgroundProperty, "AccentGradient"); var initial = Ui.Text(name[..1].ToUpperInvariant(), 15, weight: FontWeights.SemiBold); initial.HorizontalAlignment = HorizontalAlignment.Center; avatar.Child = initial; }
        var user = Ui.Button(Ui.Row(10, avatar, new TextBlock { Text = name, MaxWidth = 76, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }), () => Launch(() => Launcher.Open("ms-settings:yourinfo")), "GhostButton", "Benutzerkonto");
        user.Padding = new Thickness(6, 5, 6, 5);
        user.Focusable = false;
        user.HorizontalContentAlignment = HorizontalAlignment.Left;
        var power = Ui.Icon("\uE7E8", () => { }, "Ein/Aus", 17, 40);
        power.Focusable = false;
        power.Click += (_, _) => { var menu = PowerMenu(); Ui.OpenMenu(menu, power, System.Windows.Controls.Primitives.PlacementMode.Top); };
        var row = new DockPanel();
        row.Children.Add(power.Dock(Dock.Right));
        row.Children.Add(user);
        return row;
    }

    private ContextMenu PowerMenu()
    {
        var menu = new ContextMenu();
        void Add(string name, string glyph, Action action, string? question = null) => menu.Items.Add(Ui.MenuItem(name, glyph, () =>
        {
            Hide(true);
            if (question is null || VxDialog.Confirm(name + "?", question, name, danger: true)) action();
        }));
        Add("Sperren", "\uE72E", Power.Lock);
        if (Power.CanSleep) Add("Energie sparen", "\uE708", Power.Sleep);
        if (Power.CanHibernate) Add("Ruhezustand", "\uE823", Power.Hibernate);
        menu.Items.Add(new Separator());
        Add("Abmelden", "\uF3B1", Power.SignOut, "Alle offenen Programme werden geschlossen. Nicht gespeicherte Arbeit geht verloren.");
        Add("Neu starten", "\uE777", Power.Restart, "Alle offenen Programme werden geschlossen. Nicht gespeicherte Arbeit geht verloren.");
        Add("Herunterfahren", "\uE7E8", Power.ShutDown, "Alle offenen Programme werden geschlossen. Nicht gespeicherte Arbeit geht verloren.");
        menu.Items.Add(new Separator());
        Add("VortexUI beenden", "\uE8BB", _host.Exit);
        return menu;
    }

    // ---------------------------------------------------------------- Seiten und Suche

    public void Navigate(string id)
    {
        if (_nav.TryGetValue(id, out var item)) item.IsChecked = true;
        _page.Content = _pages.Get(id);
        if (IsOpen) Anim.FadeIn(_page, 170, 8);
    }

    private void RunSearch()
    {
        if (!IsOpen) return;
        var text = _search.Text.Trim();
        if (text.Length == 0) { Navigate("home"); return; }
        foreach (var item in _nav.Values) item.IsChecked = false;
        _page.Content = _pages.Search(text);
    }

    /// <summary>Startet etwas und schließt das Menü sofort, statt auf das neue Fenster zu warten.</summary>
    public void Launch(Action action)
    {
        Hide(true);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, action);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (_search.Text.Length > 0) _search.Clear(); else Hide(true);
                e.Handled = true;
                break;
            case Key.Down or Key.Up when _search.Text.Length > 0:
                _pages.MoveSelection(e.Key == Key.Down ? 1 : -1);
                e.Handled = true;
                break;
            case Key.Down when _search.IsKeyboardFocused:
                _page.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                e.Handled = true;
                break;
            case Key.Enter when _search.Text.Length > 0:
                if (_searchDelay.IsEnabled) { _searchDelay.Stop(); RunSearch(); } // Schnelles Tippen und sofort Eingabe.
                _pages.OpenSelection(asAdmin: Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
                e.Handled = true;
                break;
        }
    }

    // ---------------------------------------------------------------- Öffnen und Schließen

    public void Open(IntPtr monitorHandle = 0)
    {
        if (_closing) return;
        var monitors = DesktopManager.EnabledMonitors(_host);
        var wanted = monitorHandle != 0 ? monitorHandle : _host.Settings.Current.Monitors.Menu == MenuMonitor.Mouse ? Monitors.UnderCursor() : 0;
        _monitor = monitors.FirstOrDefault(m => m.Handle == wanted) ?? monitors[0];
        IsOpen = true;
        _hiding = false;
        _search.Clear();
        _searchDelay.Stop();
        _pages.RefreshHome();
        Navigate("home");
        Position();
        Show();
        Position();
        LoadBackdrop();
        PlayOpen();
        WindowActions.ForceForeground(_handle);
        Activate();
        _search.Focus();
        Keyboard.Focus(_search);
        _ = AppCatalog.RefreshAsync(TimeSpan.FromMinutes(2));
    }

    private void Position()
    {
        if (_monitor is null) return;
        var monitor = new Box(0, 0, _monitor.WidthDip, _monitor.HeightDip);
        var hasBar = _monitor.IsPrimary || _host.Settings.Current.Monitors.TaskbarOnAll;
        var bar = _host.Settings.Current.Taskbar;
        var area = hasBar ? Placement.FreeArea(bar, monitor) : monitor;
        _box = Placement.StartMenu(Config, bar.Edge, area, Math.Max(10, bar.Margin));
        WindowPlacer.Place(_handle, WindowPlacer.ToPixels(_monitor, _box), Native.HWND_TOPMOST);
        _glass.MoveTo(new Point(_box.X, _box.Y));
    }

    private async void LoadBackdrop()
    {
        if (_monitor is not { } m) return;
        var frame = await _host.Wallpaper.GetAsync(m);
        _glass.SetBackdrop(frame, new Rect(0, 0, m.WidthDip, m.HeightDip), new Point(_box.X, _box.Y));
    }

    private (double X, double Y) Direction() => Config.Position switch
    {
        MenuPosition.Left when _host.Settings.Current.Taskbar.Edge == DockEdge.Left => (-26, 0),
        MenuPosition.Right when _host.Settings.Current.Taskbar.Edge == DockEdge.Right => (26, 0),
        MenuPosition.Top => (0, -26),
        _ when _host.Settings.Current.Taskbar.Edge == DockEdge.Top => (0, -26),
        _ => (0, 26),
    };

    private void PlayOpen()
    {
        var kind = _host.Settings.Current.Animations.Menu;
        var (dx, dy) = kind == MenuAnimation.SlideFade ? Direction() : (0, 0);
        Anim.To(_glass, OpacityProperty, 1, 170, from: Anim.Enabled ? 0 : null);
        Anim.To(_move, TranslateTransform.XProperty, 0, 260, from: dx);
        Anim.To(_move, TranslateTransform.YProperty, 0, 260, from: dy);
        var from = kind == MenuAnimation.Zoom ? 0.92 : 1;
        Anim.To(_zoom, ScaleTransform.ScaleXProperty, 1, 260, from: from);
        Anim.To(_zoom, ScaleTransform.ScaleYProperty, 1, 260, from: from);
    }

    public void Hide(bool animated)
    {
        if (!IsOpen || _hiding) return;
        IsOpen = false;
        _hiding = true;
        void Finish()
        {
            if (!_hiding) return; // Wurde während des Ausblendens wieder geöffnet.
            _hiding = false;
            _glass.BeginAnimation(OpacityProperty, null);
            _glass.Opacity = 0;
            base.Hide();
        }
        if (!animated || !Anim.Enabled) { Finish(); return; }
        var (dx, dy) = _host.Settings.Current.Animations.Menu == MenuAnimation.SlideFade ? Direction() : (0, 0);
        Anim.To(_move, TranslateTransform.XProperty, dx * 0.6, 130);
        Anim.To(_move, TranslateTransform.YProperty, dy * 0.6, 130);
        Anim.To(_glass, OpacityProperty, 0, 130, done: Finish);
    }

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        if (Config.Position != MenuPosition.Free) return;
        _dragStart = e.GetPosition(this);
        _dragging = ((UIElement)sender).CaptureMouse();
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (!_dragging || _monitor is null || !Native.GetCursorPos(out var p)) return;
        Config.FreeX = (p.X - _monitor.Bounds.Left) / _monitor.Scale - _dragStart.X;
        Config.FreeY = (p.Y - _monitor.Bounds.Top) / _monitor.Scale - _dragStart.Y;
        Position();
    }

    public void CloseForGood()
    {
        _closing = true;
        IsOpen = false;
        AppCatalog.Updated -= OnCatalog;
        Close();
    }
}
