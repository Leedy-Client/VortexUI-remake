using System.Windows.Input;
using System.Windows.Shapes;

namespace VortexUI.App;

/// <summary>Rahmen um ein Widget: Glasfläche, Position, Größe, Kontextmenü und Griffe im Bearbeitungsmodus.</summary>
public sealed class WidgetHost : Grid
{
    private readonly VortexHost _app;
    private readonly DesktopWindow _desktop;
    private readonly WidgetInfo _info;
    private readonly GlassPanel _glass = new() { ShowShadow = true, Interactive = true };
    private WallpaperFrame? _frame;
    private readonly Grid _chrome = new() { Visibility = Visibility.Collapsed };
    private readonly Widget _widget;
    private Point _grab;
    private Box _start;
    private bool _dragging, _resizing;

    public WidgetInstance Instance { get; }
    public Box Box { get; private set; }

    public WidgetHost(VortexHost app, DesktopWindow desktop, WidgetInstance instance, WidgetInfo info)
    {
        (_app, _desktop, Instance, _info) = (app, desktop, instance, info);
        _widget = info.Create();
        _widget.Attach(app, instance, this);
        _glass.Child = _widget;
        Children.Add(_glass);
        BuildChrome();
        Children.Add(_chrome);
        ApplyTheme();
        this.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(); };
        this.MouseLeftButtonDown += (_, _) => _app.Menu?.Hide(true);
    }

    public void Start()
    {
        try { _widget.Start(); } catch (Exception ex) { Log.Error($"Widget {_info.Type}", ex); }
    }

    public void Stop()
    {
        try { _widget.Stop(); } catch (Exception ex) { Log.Error($"Widget {_info.Type}", ex); }
    }

    public void ApplyTheme()
    {
        var panel = _widget.HasPanel;
        _glass.Backdrop = panel;
        _glass.ShowBorder = panel;
        _glass.ShowGlow = panel;
        _glass.Tint = panel ? double.NaN : 0;
        _glass.ShowShadow = panel;
        _glass.Material = OwnMaterial();
        _glass.InvalidateVisual();
        _widget.OnThemeChanged();
    }

    /// <summary>Eigene Glaseinstellung dieses Widgets oder null, wenn es dem Design folgt.</summary>
    private GlassSettings? OwnMaterial()
    {
        var name = Instance.Options.GetValueOrDefault("glass", "");
        var tint = Instance.Options.GetValueOrDefault("tint", "");
        var theme = _app.Settings.Current.Theme;
        GlassSettings? own = Enum.TryParse<GlassMaterial>(name, out var id) ? GlassMaterials.Create(id) : null;
        if (double.TryParse(tint, System.Globalization.CultureInfo.InvariantCulture, out var value)) { own ??= theme.Glass.Clone(); own.Tint = Math.Clamp(value, 0, 1); }
        else if (own is null && _widget.PreferredGlass is { } preferred) { own = preferred; }
        return own;
    }

    /// <summary>Wertet den Hintergrund hinter dem Widget aus und wählt Tönung und Textfarbe danach.</summary>
    private void Adapt()
    {
        var theme = _app.Settings.Current.Theme;
        var options = theme.Adaptive;
        var text = Instance.Options.GetValueOrDefault("ink", "auto");
        AdaptiveLook? look = null;
        if (_frame is not null && _desktop.Area is { Width: > 0, Height: > 0 } area && Box.Width > 0)
        {
            var stats = _frame.Map.Analyze(new Box(Box.X / area.Width, Box.Y / area.Height, Box.Width / area.Width, Box.Height / area.Height));
            var own = OwnMaterial();
            var glass = own ?? theme.Glass;
            // Ein fest gewähltes Material behält Vorrang vor der automatischen Materialwahl.
            var rules = own is null && _widget.HasPanel ? options : new AdaptiveSettings { Text = options.Text, Opacity = options.Opacity && _widget.HasPanel, Tint = options.Tint && _widget.HasPanel, Material = false };
            var alpha = !_widget.HasPanel ? 0 : own?.Tint ?? theme.GlassOpacity;
            if (options.Text || options.Opacity || options.Tint || options.Material) look = AdaptiveEngine.Decide(stats, glass, _app.Theme.Panel.ToRgb(), alpha, rules);
        }
        _glass.Look = _widget.HasPanel ? look : null;
        var dark = text switch { "dark" => true, "light" => false, _ => look?.DarkText == true };
        if (_dark != dark) { _dark = dark; _themeKey = null; }
        var key = $"{dark}|{_app.Theme.Accent}";
        if (key != _themeKey) { _themeKey = key; _app.Theme.ApplyLook(Resources, dark); _widget.OnThemeChanged(); }
    }

    private bool _dark;
    private string? _themeKey;

    public void SetCovered(bool covered)
    {
        try { _widget.SetCovered(covered); } catch (Exception ex) { Log.Error($"Widget {_info.Type}", ex); }
    }

    public void UpdateBackdrop(WallpaperFrame? frame, Box area, Brush? live)
    {
        _frame = frame;
        Adapt();
        _glass.SetBackdrop(frame, new Rect(0, 0, area.Width, area.Height), new Point(Box.X, Box.Y), live);
    }

    public void Apply(Box box)
    {
        Box = box;
        Canvas.SetLeft(this, box.X);
        Canvas.SetTop(this, box.Y);
        Width = box.Width;
        Height = box.Height;
        _glass.MoveTo(new Point(box.X, box.Y));
    }

    private void Save() => _app.Settings.UpdateLayouts(_ =>
    {
        (Instance.X, Instance.Y, Instance.Width, Instance.Height) = (Box.X, Box.Y, Box.Width, Box.Height);
        (Instance.RefWidth, Instance.RefHeight) = (_desktop.Area.Width, _desktop.Area.Height);
    }, notify: false);

    // ---------------------------------------------------------------- Bearbeiten

    private void BuildChrome()
    {
        var frame = new Rectangle { StrokeThickness = 1.5, StrokeDashArray = [4, 3], RadiusX = 14, RadiusY = 14, Fill = ThemeService.Solid(Color.FromArgb(0x30, 0, 0, 0)), Cursor = Cursors.SizeAll }
            .Res(Shape.StrokeProperty, "AccentBrightBrush");
        frame.MouseLeftButtonDown += (_, e) => Begin(e, frame, resize: false);
        frame.MouseMove += OnMove;
        frame.MouseLeftButtonUp += (_, _) => End(frame);
        _chrome.Children.Add(frame);

        var grip = new Border
        {
            Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE,
            CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, -7, -7), Child = Ui.Glyph("\uE740", 11),
        }.Res(Border.BackgroundProperty, "AccentGradient");
        grip.MouseLeftButtonDown += (_, e) => Begin(e, grip, resize: true);
        grip.MouseMove += OnMove;
        grip.MouseLeftButtonUp += (_, _) => End(grip);
        _chrome.Children.Add(grip);

        var tools = Ui.Row(2,
            Tool("\uE713", "Konfigurieren", Configure),
            Tool("\uED1A", "Ausblenden", () => _app.Desktop.SetVisible(Instance, false)),
            Tool("\uE74D", "Entfernen", () => _app.Desktop.RemoveWidget(Instance)));
        _chrome.Children.Add(new Border
        {
            Child = tools, Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6), CornerRadius = new CornerRadius(9),
        }.Res(Border.BackgroundProperty, "PopupBrush"));
    }

    private static Button Tool(string glyph, string tip, Action action) => Ui.Icon(glyph, action, tip, 12, 26);

    public void SetEditMode(bool on) => _chrome.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    private void Begin(MouseButtonEventArgs e, UIElement source, bool resize)
    {
        e.Handled = true;
        _grab = e.GetPosition(_desktop);
        _start = Box;
        (_dragging, _resizing) = (!resize, resize);
        _desktop.BringToFront(this);
        source.CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging && !_resizing) return;
        var delta = e.GetPosition(_desktop) - _grab;
        var free = _desktop.FreeArea;
        var snap = _app.Settings.Current.Desktop.Snap && (Keyboard.Modifiers & ModifierKeys.Alt) == 0;
        if (_dragging)
        {
            var moved = _start with { X = _start.X + delta.X, Y = _start.Y + delta.Y };
            if (snap) moved = LayoutMath.Snap(moved, _desktop.OtherBoxes(this), free);
            Apply(moved.ClampInto(free));
            return;
        }
        var w = Math.Clamp(_start.Width + delta.X, _info.MinWidth, free.Right - _start.X);
        var h = Math.Clamp(_start.Height + delta.Y, _info.MinHeight, free.Bottom - _start.Y);
        if (snap) { w = Math.Round(w / 10) * 10; h = Math.Round(h / 10) * 10; }
        (w, h) = (Math.Max(w, _info.MinWidth), Math.Max(h, _info.MinHeight));
        if (_widget.Aspect is { } aspect)
        {
            w = Math.Max(w, h * aspect);
            if (w > free.Right - _start.X) w = free.Right - _start.X;
            if (w / aspect > free.Bottom - _start.Y) w = (free.Bottom - _start.Y) * aspect;
            h = w / aspect;
        }
        Apply(_start with { Width = w, Height = h });
    }

    private void End(UIElement source)
    {
        if (!_dragging && !_resizing) return;
        _dragging = _resizing = false;
        source.ReleaseMouseCapture();
        _desktop.WidgetMoved(this);
        Save();
    }

    // ---------------------------------------------------------------- Menü

    public void Configure()
    {
        // Erst die eigenen Einstellungen des Widgets, dann die der Glasfläche.
        var form = new Form();
        _widget.BuildConfig(form);
        if (_widget.HasPanelOption || _widget.HasGlassOptions) form.Group("Glasfläche");
        if (_widget.HasPanelOption) form.Toggle("Glasfläche anzeigen", "Hintergrund und Rahmen hinter dem Widget", () => _widget.HasPanel, v => { _widget.SetOption("panel", v ? "1" : "0"); Restyle(); });
        if (_widget.HasGlassOptions)
        {
            form.Choice("Glasmaterial", null, [("", "Wie im Design"), .. GlassMaterials.All.Select(m => (m.Id.ToString(), m.Name))], () => Instance.Options.GetValueOrDefault("glass", ""), v => { _widget.SetOption("glass", v); Restyle(); });
            form.Slider("Tönung", "Ganz links: wie im Design", -0.02, 1, 0.02, () => double.TryParse(Instance.Options.GetValueOrDefault("tint", ""), System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : -0.02,
                v => { _widget.SetOption("tint", v < 0 ? "" : v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); Restyle(); }, v => v < 0 ? "Design" : $"{v * 100:0} %");
            form.Segments("Textfarbe", "Automatisch richtet sich nach dem Hintergrund", [("auto", "Auto"), ("light", "Hell"), ("dark", "Dunkel")], () => Instance.Options.GetValueOrDefault("ink", "auto"), v => { _widget.SetOption("ink", v); Restyle(); });
        }
        VxDialog.ShowForm(_widget.Title ?? _info.Name, form.Root);
    }

    public void Restyle() { ApplyTheme(); _desktop.WidgetMoved(this); }

    private void OpenMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem("Konfigurieren …", "\uE713", Configure));
        menu.Items.Add(Ui.MenuItem("Verschieben und skalieren", "\uE7C2", () => _app.Desktop.SetEditMode(true)));
        menu.Items.Add(Ui.MenuItem("Standardgröße", "\uE740", () => { var info = WidgetRegistry.For(_app, Instance) ?? _info; Apply((Box with { Width = info.Width, Height = info.Height }).ClampInto(_desktop.FreeArea)); _desktop.WidgetMoved(this); Save(); }));
        foreach (var item in _widget.MenuItems()) menu.Items.Add(item);
        var others = _app.Desktop.Windows.Where(w => w != _desktop).ToList();
        foreach (var other in others)
            menu.Items.Add(Ui.MenuItem($"Auf Monitor {other.Monitor.DeviceName.Replace(@"\\.\DISPLAY", "")} verschieben", "\uE7F4", () => MoveTo(other)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Ausblenden", "\uED1A", () => _app.Desktop.SetVisible(Instance, false)));
        menu.Items.Add(Ui.MenuItem("Entfernen", "\uE74D", () => _app.Desktop.RemoveWidget(Instance)));
        Ui.OpenMenu(menu, this);
    }

    private void MoveTo(DesktopWindow target)
    {
        var copy = Instance.Clone();
        copy.Monitor = target.Monitor.IsPrimary ? WidgetInstance.PrimaryMonitor : target.Monitor.Key;
        _app.Settings.UpdateLayouts(l => { l.Active.Widgets.RemoveAll(w => w.Id == Instance.Id); l.Active.Widgets.Add(copy); });
    }
}
