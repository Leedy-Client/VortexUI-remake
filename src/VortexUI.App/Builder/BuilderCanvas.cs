using System.Windows.Input;

namespace VortexUI.App;

/// <summary>Arbeitsfläche des Widget-Builders: Auswahl, Verschieben, Skalieren, Hilfslinien und Ablegen von Inhalten.</summary>
public sealed class BuilderCanvas : Grid
{
    public const string PaletteFormat = "VortexUI.Element";
    private static readonly string[] Handles = ["NW", "N", "NE", "E", "SE", "S", "SW", "W"];

    private enum Mode { None, Move, Resize, Rotate, WidgetSize, Marquee }

    private readonly VortexHost _host;
    private readonly Image _wallpaper = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _shade = new() { Background = ThemeService.Solid(Color.FromArgb(0x5A, 6, 3, 14)) };
    private readonly Grid _stage = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly GlassPanel _glass = new() { ShowShadow = true };
    private readonly Layer _layer;
    private readonly CustomWidgetView _view;
    private WallpaperFrame? _frame;
    private Point _origin, _press;
    private double _zoom = 1;
    private bool _autoZoom = true;
    private Mode _mode;
    private string _handle = "";
    private bool _changed;
    private Dictionary<string, Box> _start = [];
    private Size _startSize;
    private double _startAngle;
    private double? _guideX, _guideY;
    private Rect _marquee;

    public CustomWidget Widget { get; private set; }
    public List<string> Selection { get; } = [];
    public IEnumerable<CustomElement> Selected => Widget.Elements.Where(e => Selection.Contains(e.Id));
    public double Zoom => _zoom;

    public event Action? SelectionChanged;
    /// <summary>Etwas wurde mit der Maus geändert und ist abgeschlossen.</summary>
    public event Action? Edited;
    /// <summary>Laufende Änderung, zum Mitführen der Zahlenfelder.</summary>
    public event Action? Editing;
    public event Action<CustomElement>? Activated;
    public event Action<IDataObject, Point>? Dropped;
    public event Action? ZoomChanged;

    public BuilderCanvas(VortexHost host, CustomWidget widget)
    {
        (_host, Widget) = (host, widget);
        _view = new CustomWidgetView(host, widget, design: true);
        _layer = new Layer(this);
        Background = ThemeService.Solid(Color.FromRgb(12, 7, 24));
        (ClipToBounds, Focusable, this.AllowDrop, this.FocusVisualStyle) = (true, true, true, null);
        System.Windows.Automation.AutomationProperties.SetName(this, "Arbeitsfläche");
        _stage.Children.Add(_glass);
        _stage.Children.Add(_view);
        Children.Add(_wallpaper);
        Children.Add(_shade);
        Children.Add(_stage);
        Children.Add(_layer);
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) => _view.Start();
        Unloaded += (_, _) => _view.Stop();
        this.DragOver += (_, e) => { e.Effects = CanDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        this.Drop += (_, e) => { e.Handled = true; if (CanDrop(e.Data)) { Focus(); Dropped?.Invoke(e.Data, ToWidget(e.GetPosition(this))); } };
        LoadWallpaper();
    }

    private static bool CanDrop(IDataObject data) => data.GetDataPresent(PaletteFormat) || data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.UnicodeText);

    private async void LoadWallpaper()
    {
        var screen = _host.Desktop.Windows.FirstOrDefault()?.Monitor ?? Monitors.GetAll().First();
        _frame = await _host.Wallpaper.GetAsync(screen);
        _wallpaper.Source = _frame?.Image;
        Arrange();
    }

    // ---------------------------------------------------------------- Darstellung

    public void Show(CustomWidget widget)
    {
        Widget = widget;
        Selection.RemoveAll(id => widget.Elements.All(e => e.Id != id));
        Render();
    }

    /// <summary>Zeichnet nach einer Änderung neu.</summary>
    public void Render()
    {
        _view.Show(Widget);
        Arrange();
    }

    private void Arrange()
    {
        if (ActualWidth < 10 || ActualHeight < 10) return;
        if (_autoZoom && _mode == Mode.None)
        {
            var fit = Math.Min((ActualWidth - 110) / Widget.Width, (ActualHeight - 110) / Widget.Height);
            _zoom = Math.Clamp(fit, 0.1, 2);
            ZoomChanged?.Invoke();
        }
        if (_mode != Mode.WidgetSize) _origin = new Point(Math.Round((ActualWidth - Widget.Width * _zoom) / 2), Math.Round((ActualHeight - Widget.Height * _zoom) / 2));
        (_stage.Width, _stage.Height) = (Widget.Width, Widget.Height);
        _stage.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        _stage.Margin = new Thickness(_origin.X, _origin.Y, 0, 0);

        var aspect = _frame is null ? 16 / 9.0 : (double)_frame.Image.PixelWidth / _frame.Image.PixelHeight;
        var width = Math.Max(ActualWidth, ActualHeight * aspect);
        var cover = new Rect((ActualWidth - width) / 2, (ActualHeight - width / aspect) / 2, width, width / aspect);
        (_wallpaper.Width, _wallpaper.Height, _wallpaper.Margin) = (cover.Width, cover.Height, new Thickness(cover.X, cover.Y, 0, 0));

        var glass = Widget.Background == BackgroundKind.Glass;
        _glass.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
        if (glass)
        {
            _glass.Material = Enum.TryParse<GlassMaterial>(Widget.Material, out var id) ? GlassMaterials.Create(id) : null;
            _glass.SetBackdrop(_frame, new Rect(cover.X / _zoom, cover.Y / _zoom, cover.Width / _zoom, cover.Height / _zoom), new Point(_origin.X / _zoom, _origin.Y / _zoom), null);
        }
        _layer.InvalidateVisual();
    }

    public void SetZoom(double zoom, bool automatic = false)
    {
        _autoZoom = automatic;
        _zoom = Math.Clamp(zoom, 0.1, 4);
        Arrange();
        ZoomChanged?.Invoke();
    }

#if MAC
    protected override bool WantsWheel => true;
#endif
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1));
    }

    private Point ToWidget(Point p) => new((p.X - _origin.X) / _zoom, (p.Y - _origin.Y) / _zoom);
    private Point ToArea(double x, double y) => new(_origin.X + x * _zoom, _origin.Y + y * _zoom);
    private static Box BoxOf(CustomElement e) => new(e.X, e.Y, e.Width, e.Height);

    private static Vector Turn(double x, double y, double degrees)
    {
        var rad = degrees * Math.PI / 180;
        return new Vector(x * Math.Cos(rad) - y * Math.Sin(rad), x * Math.Sin(rad) + y * Math.Cos(rad));
    }

    private Point HandlePoint(CustomElement e, string handle)
    {
        double x = handle.Contains('W') ? -e.Width / 2 : handle.Contains('E') ? e.Width / 2 : 0, y = handle.Contains('N') ? -e.Height / 2 : handle.Contains('S') ? e.Height / 2 : 0;
        return ToArea(e.X + e.Width / 2, e.Y + e.Height / 2) + Turn(x * _zoom, y * _zoom, e.Rotation);
    }

    private Point RotatePoint(CustomElement e) => ToArea(e.X + e.Width / 2, e.Y + e.Height / 2) + Turn(0, -e.Height / 2 * _zoom - 24, e.Rotation);
    private Point SizeGrip => ToArea(Widget.Width, Widget.Height) + new Vector(11, 11);

    private IEnumerable<string> HandlesOf(CustomElement e) => Handles.Where(h => h.Length == 2 || (h is "N" or "S" ? e.Width * _zoom : e.Height * _zoom) > 34);

    private CustomElement? HitElement(Point area)
    {
        var p = ToWidget(area);
        var slack = 4 / _zoom;
        for (var i = Widget.Elements.Count - 1; i >= 0; i--)
        {
            var e = Widget.Elements[i];
            var local = Turn(p.X - e.X - e.Width / 2, p.Y - e.Y - e.Height / 2, -e.Rotation);
            if (Math.Abs(local.X) <= Math.Max(e.Width / 2, slack) && Math.Abs(local.Y) <= Math.Max(e.Height / 2, slack)) return e;
        }
        return null;
    }

    // ---------------------------------------------------------------- Maus

    public void Select(params string[] ids)
    {
        Selection.Clear();
        Selection.AddRange(ids);
        _layer.InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        _press = e.GetPosition(this);
        _changed = false;
        var single = Selection.Count == 1 ? Selected.FirstOrDefault() : null;
        if ((_press - SizeGrip).Length < 12) { _mode = Mode.WidgetSize; _startSize = new Size(Widget.Width, Widget.Height); }
        else if (single is not null && (_press - RotatePoint(single)).Length < 10) { _mode = Mode.Rotate; _startAngle = single.Rotation; }
        else if (single is not null && HandlesOf(single).FirstOrDefault(h => (_press - HandlePoint(single, h)).Length < 9) is { } handle) { _mode = Mode.Resize; _handle = handle; }
        else if (HitElement(_press) is { } hit)
        {
            if (Keyboard.Modifiers == Ui.Command || Keyboard.Modifiers == ModifierKeys.Shift)
            {
                Select(Selection.Contains(hit.Id) ? [.. Selection.Where(id => id != hit.Id)] : [.. Selection, hit.Id]);
                return;
            }
            if (!Selection.Contains(hit.Id)) Select(hit.Id);
            if (e.ClickCount == 2) { Activated?.Invoke(hit); return; }
            _mode = Mode.Move;
        }
        else
        {
            if (Selection.Count > 0) Select();
            _mode = Mode.Marquee;
            _marquee = Rect.Empty;
        }
        _start = Selected.ToDictionary(x => x.Id, BoxOf);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_mode == Mode.None) { UpdateCursor(p); return; }
        var delta = p - _press;
        if (!_changed && delta.Length < 3) return; // Ein Klick mit leicht zitternder Hand soll nichts verrücken.
        _changed = true;
        double dx = delta.X / _zoom, dy = delta.Y / _zoom;
        var snap = (Keyboard.Modifiers & ModifierKeys.Alt) == 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        (_guideX, _guideY) = (null, null);
        switch (_mode)
        {
            case Mode.Move:
                var bounds = Bounds(_start.Values);
                var moved = CanvasMath.Drag(bounds, "", dx, dy, false);
                if (snap) moved = CanvasMath.Snap(moved, "", Others(), Widget.Width, Widget.Height, 6 / _zoom, out _guideX, out _guideY);
                foreach (var item in Selected)
                {
                    var start = _start[item.Id];
                    (item.X, item.Y) = (Math.Round(start.X + moved.X - bounds.X, 1), Math.Round(start.Y + moved.Y - bounds.Y, 1));
                    _view.Place(item);
                }
                break;
            case Mode.Resize when Selected.FirstOrDefault() is { } item:
                Resize(item, _start[item.Id], dx, dy, snap, shift);
                _view.Show(Widget);
                break;
            case Mode.Rotate when Selected.FirstOrDefault() is { } item:
                var center = ToArea(item.X + item.Width / 2, item.Y + item.Height / 2);
                var angle = Math.Atan2(p.Y - center.Y, p.X - center.X) * 180 / Math.PI + 90;
                if (snap) foreach (var stop in new[] { -90, -45, 0, 45, 90, 135, 180, 225, 270 }) if (Math.Abs(angle - stop) < 4) angle = stop;
                item.Rotation = Math.Round(angle > 180 ? angle - 360 : angle);
                _view.Place(item);
                break;
            case Mode.WidgetSize:
                double w = Math.Clamp(_startSize.Width + dx, CustomWidget.MinSize, CustomWidget.MaxSize), h = Math.Clamp(_startSize.Height + dy, CustomWidget.MinSize, CustomWidget.MaxSize);
                if (shift) h = Math.Clamp(w * _startSize.Height / _startSize.Width, CustomWidget.MinSize, CustomWidget.MaxSize);
                if (snap) (w, h) = (Math.Round(w / 10) * 10, Math.Round(h / 10) * 10);
                (Widget.Width, Widget.Height) = (Math.Round(w), Math.Round(h));
                Render();
                break;
            case Mode.Marquee:
                _marquee = new Rect(Math.Min(_press.X, p.X), Math.Min(_press.Y, p.Y), Math.Abs(p.X - _press.X), Math.Abs(p.Y - _press.Y));
                var area = new Rect(ToWidget(_marquee.TopLeft), ToWidget(_marquee.BottomRight));
                Selection.Clear();
                Selection.AddRange(Widget.Elements.Where(x => area.IntersectsWith(new Rect(x.X, x.Y, x.Width, x.Height))).Select(x => x.Id));
                break;
        }
        _layer.InvalidateVisual();
        if (_mode != Mode.Marquee) Editing?.Invoke();
    }

    private void Resize(CustomElement item, Box start, double dx, double dy, bool snap, bool shift)
    {
        // In gedrehten Elementen folgen die Griffe den eigenen Achsen.
        var local = Turn(dx, dy, -item.Rotation);
        var box = CanvasMath.Drag(start, _handle, local.X, local.Y, keepRatio: shift ^ item.Kind == ElementKind.Image);
        if (snap && item.Rotation == 0 && !shift && item.Kind != ElementKind.Image) box = CanvasMath.Snap(box, _handle, Others(), Widget.Width, Widget.Height, 6 / _zoom, out _guideX, out _guideY);
        // Die gegenüberliegende Seite bleibt stehen, auch wenn sich die Drehachse durch die neue Größe verschiebt.
        var shiftCenter = Turn(box.CenterX - start.CenterX, box.CenterY - start.CenterY, item.Rotation);
        double cx = start.CenterX + shiftCenter.X, cy = start.CenterY + shiftCenter.Y;
        (item.Width, item.Height) = (Math.Round(box.Width, 1), Math.Round(box.Height, 1));
        (item.X, item.Y) = (Math.Round(cx - box.Width / 2, 1), Math.Round(cy - box.Height / 2, 1));
    }

    private IEnumerable<Box> Others() => Widget.Elements.Where(x => !Selection.Contains(x.Id) && x.Rotation == 0).Select(BoxOf);

    private static Box Bounds(IEnumerable<Box> boxes)
    {
        var list = boxes.ToList();
        double x = list.Min(b => b.X), y = list.Min(b => b.Y);
        return new Box(x, y, list.Max(b => b.Right) - x, list.Max(b => b.Bottom) - y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (_mode != Mode.None) Finish(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_mode != Mode.None) Finish(); }

    private void Finish()
    {
        var mode = _mode;
        _mode = Mode.None;
        (_guideX, _guideY) = (null, null);
        ReleaseMouseCapture();
        Arrange();
        if (mode == Mode.Marquee) { if (_changed) SelectionChanged?.Invoke(); }
        else if (_changed) Edited?.Invoke();
    }

    private void UpdateCursor(Point p)
    {
        var single = Selection.Count == 1 ? Selected.FirstOrDefault() : null;
        if ((p - SizeGrip).Length < 12) Cursor = Cursors.SizeNWSE;
        else if (single is not null && (p - RotatePoint(single)).Length < 10) Cursor = Cursors.Hand;
        else if (single is not null && HandlesOf(single).FirstOrDefault(h => (p - HandlePoint(single, h)).Length < 9) is { } handle)
            Cursor = handle switch { "N" or "S" => Cursors.SizeNS, "E" or "W" => Cursors.SizeWE, "NW" or "SE" => Cursors.SizeNWSE, _ => Cursors.SizeNESW };
        else Cursor = HitElement(p) is not null ? Cursors.SizeAll : Cursors.Arrow;
    }

    /// <summary>Rahmen, Griffe und Hilfslinien über dem Widget.</summary>
    private sealed class Layer(BuilderCanvas canvas) : Drawn
    {
        protected override void OnRender(DrawingContext dc)
        {
            var accent = canvas._host.Theme.Accent;
            var bright = ThemeService.Solid(ThemeService.Mix(accent, Colors.White, 0.45));
            var outline = new Pen(ThemeService.Solid(Color.FromArgb(0x70, 255, 255, 255)), 1) { DashStyle = new DashStyle([4, 4], 0) };
            var frame = new Pen(bright, 1.4);
            var w = canvas.Widget;
            dc.DrawRectangle(null, outline, new Rect(canvas.ToArea(0, 0), canvas.ToArea(w.Width, w.Height)));
            var grip = canvas.SizeGrip;
            dc.DrawEllipse(ThemeService.Solid(accent), new Pen(Brushes.White, 1.2), grip, 7, 7);
            dc.DrawLine(new Pen(Brushes.White, 1.4), grip + new Vector(-2.5, -2.5), grip + new Vector(2.5, 2.5));

            foreach (var e in canvas.Selected)
            {
                var center = canvas.ToArea(e.X + e.Width / 2, e.Y + e.Height / 2);
                dc.PushTransform(new RotateTransform(e.Rotation, center.X, center.Y));
                double hw = e.Width / 2 * canvas._zoom, hh = e.Height / 2 * canvas._zoom;
                dc.DrawRectangle(null, frame, new Rect(center.X - hw, center.Y - hh, hw * 2, hh * 2));
                dc.Pop();
            }
            if (canvas.Selection.Count == 1 && canvas.Selected.FirstOrDefault() is { } one)
            {
                var top = canvas.HandlePoint(one, "N");
                var turn = canvas.RotatePoint(one);
                dc.DrawLine(frame, top, turn);
                dc.DrawEllipse(ThemeService.Solid(accent), new Pen(Brushes.White, 1.4), turn, 5.5, 5.5);
                foreach (var handle in canvas.HandlesOf(one)) dc.DrawEllipse(Brushes.White, new Pen(ThemeService.Solid(accent), 1.8), canvas.HandlePoint(one, handle), 4.8, 4.8);
            }
            var guide = new Pen(ThemeService.Solid(Color.FromRgb(255, 92, 158)), 1);
            if (canvas._guideX is { } gx) dc.DrawLine(guide, new Point(canvas.ToArea(gx, 0).X, 0), new Point(canvas.ToArea(gx, 0).X, ActualHeight));
            if (canvas._guideY is { } gy) dc.DrawLine(guide, new Point(0, canvas.ToArea(0, gy).Y), new Point(ActualWidth, canvas.ToArea(0, gy).Y));
            if (canvas._mode == Mode.Marquee && !canvas._marquee.IsEmpty) dc.DrawRectangle(ThemeService.Solid(ThemeService.WithAlpha(accent, 0x30)), new Pen(bright, 1), canvas._marquee);
        }
    }
}
