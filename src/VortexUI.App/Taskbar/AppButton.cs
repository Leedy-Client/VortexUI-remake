using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Programmsymbol in der Leiste mit Laufanzeige, Vorschau beim Überfahren und Umsortieren per Ziehen.</summary>
public sealed class AppButton : Border, IMotionTile
{
    private readonly VortexHost _host;
    private readonly TaskbarWindow _bar;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly ScaleTransform _scale = new(1, 1), _press = new(1, 1);
    private readonly TranslateTransform _lift = new();
    private readonly Border _hover = new() { Opacity = 0, CornerRadius = new CornerRadius(11) };
    private readonly Border _active = new() { Opacity = 0, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1) };
    private readonly Border _alert = new() { Opacity = 0, CornerRadius = new CornerRadius(11) };
    private readonly Border _ring = new() { Opacity = 0, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.6), IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5) };
    private readonly ScaleTransform _ringScale = new(1, 1);
    private readonly Border _pill = new() { Height = 3.5, Width = 0, CornerRadius = new CornerRadius(2) };
    private readonly TextBlock _label = Ui.Text("", 12.5);
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(380) };
    private string _iconKey = "";
    private Point _down;
    private bool _pressed, _dragged, _flashing;

    public BarItem Item { get; private set; }

    public AppButton(VortexHost host, TaskbarWindow bar, BarItem item)
    {
        (_host, _bar, Item) = (host, bar, item);
        Background = Brushes.Transparent;
        _hover.Res(BackgroundProperty, "HoverBrush");
        _active.Res(BackgroundProperty, "AccentSoftBrush").Res(BorderBrushProperty, "CardStrokeBrush");
        _alert.Res(BackgroundProperty, "Accent2Brush");
        _pill.Res(BackgroundProperty, "AccentBrightBrush");
        _ring.Res(BorderBrushProperty, "AccentBrightBrush");
        _ring.RenderTransform = _ringScale;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _image.RenderTransform = new TransformGroup { Children = { _press, _scale, _lift } };
        _image.RenderTransformOrigin = new Point(0.5, 0.5);
        Build();
        _hoverTimer.Tick += (_, _) => { _hoverTimer.Stop(); if (IsMouseOver && !_dragged) _host.Bars.Preview?.Present(this, Item, _bar); };
        Update(item);
    }

    private void Build()
    {
        var c = _host.Settings.Current.Taskbar;
        var vertical = Placement.IsVertical(c);
        var size = c.Size - 10;
        var icon = Math.Round(c.Size * c.IconScale);
        Margin = vertical ? new Thickness(5, 2, 5, 2) : new Thickness(2, 5, 2, 5);
        Height = size;
        MinWidth = size;
        _image.Width = _image.Height = icon;
        var labelled = c.ShowLabels && !vertical;
        _label.MaxWidth = 130;
        _label.Margin = new Thickness(9, 0, 4, 0);
        _label.Visibility = labelled ? Visibility.Visible : Visibility.Collapsed;
        var content = Ui.Row(0, _image, _label);
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        if (labelled) content.Margin = new Thickness(10, 0, 8, 0);

        // Die Laufanzeige sitzt immer an der Bildschirmkante.
        if (vertical)
        {
            (_pill.Width, _pill.Height) = (3.5, 0);
            _pill.VerticalAlignment = VerticalAlignment.Center;
            _pill.HorizontalAlignment = c.Edge == DockEdge.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
        else
        {
            _pill.HorizontalAlignment = HorizontalAlignment.Center;
            _pill.VerticalAlignment = c.Edge == DockEdge.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }
        _pill.Margin = new Thickness(1.5);
        Child = new Grid { Children = { _active, _hover, _alert, _ring, content, _pill } };
    }

    public async void Update(BarItem item)
    {
        Item = item;
        _label.Text = item.Windows.Count == 1 ? item.Windows[0].Title : item.Name;
        ToolTip = item.Windows.Count == 0 || !_host.Settings.Current.Taskbar.ShowPreviews ? item.Name : null;
        System.Windows.Automation.AutomationProperties.SetName(this, item.Name);
        UpdateState();
        var window = item.Windows.FirstOrDefault();
        var key = $"{item.AppId}|{item.Pin?.CustomIcon}|{(item.AppId is null ? window?.Handle : 0)}";
        if (key == _iconKey) return;
        _iconKey = key;
        var source = await _host.Icons.ForAppAsync(item.AppId, item.Pin?.CustomIcon, window);
        if (key == _iconKey) _image.Source = source ?? _image.Source;
    }

    public void UpdateState()
    {
        var foreground = _host.Windows.Foreground;
        var running = Item.Windows.Count > 0;
        var active = Item.Windows.Any(w => w.Handle == foreground && !w.IsMinimized);
        var length = !running ? 0 : active ? 20 : Item.Windows.Count > 1 ? 11 : 6;
        var property = Placement.IsVertical(_host.Settings.Current.Taskbar) ? HeightProperty : WidthProperty;
        Anim.To(_pill, property, length, 220);
        Anim.To(_active, OpacityProperty, active ? 1 : 0, 160);

        var flashing = !active && Item.Windows.Any(w => _host.Windows.IsFlashing(w.Handle));
        if (flashing == _flashing) return;
        _flashing = flashing;
        if (flashing && Anim.Enabled)
            _alert.BeginAnimation(OpacityProperty, new DoubleAnimation(0.08, 0.5, TimeSpan.FromMilliseconds(620)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(4), FillBehavior = FillBehavior.HoldEnd });
        else { _alert.BeginAnimation(OpacityProperty, null); _alert.Opacity = flashing ? 0.35 : 0; }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        if (BarMotionDriver.Active) _bar.Motion.Enter(this, e.GetPosition(this)); else Anim.To(_hover, OpacityProperty, 1, 110);
        if (Item.Windows.Count > 0 && _host.Settings.Current.Taskbar.ShowPreviews)
        {
            if (_host.Bars.Preview?.IsShown == true) _host.Bars.Preview.Present(this, Item, _bar); else _hoverTimer.Start();
        }
        else _host.Bars.Preview?.DismissSoon();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hoverTimer.Stop();
        _host.Bars.Preview?.DismissSoon();
        Anim.To(_hover, OpacityProperty, 0, 200);
        _bar.Motion.Leave(this);
        if (!_pressed) Press(1, 200);
    }

    public FrameworkElement Element => this;

    public void Follow(double scale, Vector offset)
    {
        _scale.ScaleX = _scale.ScaleY = scale;
        (_lift.X, _lift.Y) = (offset.X, offset.Y);
    }

    /// <summary>Kurze Antwort des Symbols: Ein Fenster kommt aus ihm heraus oder ist in ihm angekommen.</summary>
    public void Pulse(bool opening)
    {
        if (!Anim.Enabled || _pressed) return;
        var (scale, ms) = opening ? (0.92, 90.0) : (1.1, 110.0);
        Anim.To(_press, ScaleTransform.ScaleXProperty, scale, ms, done: () => { if (!_pressed) Press(1, 260); });
        Anim.To(_press, ScaleTransform.ScaleYProperty, scale, ms);
        if (_host.Settings.Current.Animations.Performance) return;
        Anim.To(_ring, OpacityProperty, 0, 460, from: opening ? 0.55 : 0.85);
        foreach (var axis in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Anim.To(_ringScale, axis, opening ? 1.1 : 1.14, 460, from: opening ? 0.84 : 0.72);
    }

    private void Press(double to, double ms)
    {
        Anim.To(_press, ScaleTransform.ScaleXProperty, to, ms);
        Anim.To(_press, ScaleTransform.ScaleYProperty, to, ms);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        (_pressed, _dragged, _down) = (true, false, e.GetPosition(_bar));
        CaptureMouse();
        Press(0.88, 80);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _bar.Motion.Move(this, e.GetPosition(this));
        if (!_pressed || Item.Pin is null) return;
        var position = e.GetPosition(_bar);
        if (!_dragged && (position - _down).Length < 9) return;
        _dragged = true;
        _host.Bars.Preview?.Dismiss();
        if (_bar.ButtonAt(position) is { Item.Pin: { } target } && target != Item.Pin) _host.Bars.MovePin(Item.Pin, target);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        e.Handled = true;
        _pressed = false;
        ReleaseMouseCapture();
        Press(1, 220);
        if (_dragged || !IsMouseOver) return;
        _host.Menu?.Hide(true);
        if (Keyboard.Modifiers == ModifierKeys.Shift) _host.Bars.Launch(Item); else _host.Bars.Activate(Item);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.Middle) { _host.Bars.Launch(Item); e.Handled = true; }
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        _host.Bars.Preview?.Dismiss();
        _bar.OpenMenu(CreateMenu(), this);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Macht das Symbol als Schaltfläche für Bildschirmleser bedienbar.</summary>
    private sealed class Peer(AppButton owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => nameof(AppButton);
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
        public void Invoke() => owner.Dispatcher.BeginInvoke(() => owner._host.Bars.Activate(owner.Item));
    }

    private ContextMenu CreateMenu()
    {
        var settings = _host.Settings;
        var menu = new ContextMenu();
        foreach (var w in Item.Windows.Take(12)) menu.Items.Add(Ui.MenuItem(w.Title.Length > 48 ? w.Title[..47] + "…" : w.Title, "\uE737", () => _host.Motion.Activate(w.Handle)));
        if (Item.Windows.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem(Item.Windows.Count > 0 ? "Neues Fenster" : "Öffnen", "\uE8A7", () => _host.Bars.Launch(Item)));
        menu.Items.Add(Ui.MenuItem("Als Administrator ausführen", "\uE7EF", () => _host.Bars.Launch(Item, asAdmin: true)));
        var pins = settings.Current.Taskbar.Pinned;
        if (Item.Pin is { } pin)
        {
            menu.Items.Add(Ui.MenuItem("Eigenes Symbol wählen …", "\uE8B9", () => { if (Form.PickImage(null) is { } file) { pin.CustomIcon = file; settings.Notify(SettingsSection.Taskbar); } }));
            if (pin.CustomIcon is not null) menu.Items.Add(Ui.MenuItem("Originalsymbol verwenden", "\uE777", () => { pin.CustomIcon = null; settings.Notify(SettingsSection.Taskbar); }));
            menu.Items.Add(Ui.MenuItem("Von Leiste lösen", "\uE77A", () => Pins.Toggle(settings, SettingsSection.Taskbar, pins, pin.Id, pin.Name)));
        }
        else if ((Item.AppId ?? Item.Windows.FirstOrDefault()?.ExePath) is { } id)
            menu.Items.Add(Ui.MenuItem("An Leiste anheften", "\uE718", () => Pins.Toggle(settings, SettingsSection.Taskbar, pins, id, Item.Name)));
        if (Item.Windows.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Item.Windows.Count > 1 ? "Alle Fenster schließen" : "Fenster schließen", "\uE711", () => { foreach (var w in Item.Windows) _host.Motion.Close(w.Handle); }));
        }
        return menu;
    }
}
