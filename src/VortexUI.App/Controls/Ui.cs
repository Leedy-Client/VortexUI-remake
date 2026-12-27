using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace VortexUI.App;

/// <summary>Kurze Bausteine, damit Oberflächen im Code lesbar bleiben.</summary>
public static class Ui
{
    public static T Res<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    public static T At<T>(this T element, int row = 0, int column = 0, int rowSpan = 1, int columnSpan = 1) where T : UIElement
    {
        Grid.SetRow(element, row); Grid.SetColumn(element, column);
        Grid.SetRowSpan(element, rowSpan); Grid.SetColumnSpan(element, columnSpan);
        return element;
    }

    public static T With<T>(this T element, Action<T> setup) { setup(element); return element; }

    public static T Dock<T>(this T element, Dock dock) where T : UIElement { DockPanel.SetDock(element, dock); return element; }

    public static TextBlock Text(string text, double size = 13, string brush = "TextBrush", FontWeight? weight = null, bool display = false)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        block.SetResourceReference(TextBlock.FontFamilyProperty, display || size >= 18 ? "UiFont" : "UiTextFont");
        return block;
    }

    public static TextBlock Glyph(string glyph, double size = 16, string brush = "TextBrush")
    {
        var block = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        block.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        return block;
    }

    public static Button Button(object content, Action click, string style = "CardButton", string? tip = null)
    {
        var button = new Button { Content = content, ToolTip = tip };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        button.Click += (_, e) => { if (e.Source == button) click(); }; // Klicks auf innen liegende Schaltflächen steigen auf und gehören nicht hierher.
        if (tip is not null) System.Windows.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }

    public static Button Icon(string glyph, Action click, string? tip = null, double size = 15, double box = 36)
    {
        var button = Button(glyph, click, "IconButton", tip);
        button.FontSize = size; button.Width = box; button.Height = box;
        return button;
    }

    public static StackPanel Row(double gap, params UIElement[] children) => Stack(Orientation.Horizontal, gap, children);
    public static StackPanel Column(double gap, params UIElement[] children) => Stack(Orientation.Vertical, gap, children);

    private static StackPanel Stack(Orientation orientation, double gap, UIElement[] children)
    {
        var panel = new StackPanel { Orientation = orientation };
        for (var i = 0; i < children.Length; i++)
        {
            if (i > 0 && gap > 0 && children[i] is FrameworkElement f)
            {
                var m = f.Margin;
                f.Margin = orientation == Orientation.Horizontal ? new Thickness(m.Left + gap, m.Top, m.Right, m.Bottom) : new Thickness(m.Left, m.Top + gap, m.Right, m.Bottom);
            }
            panel.Children.Add(children[i]);
        }
        return panel;
    }

    public static Grid Columns(params (GridLength Width, UIElement? Child)[] columns)
    {
        var grid = new Grid();
        for (var i = 0; i < columns.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = columns[i].Width });
            if (columns[i].Child is not { } child) continue;
            Grid.SetColumn(child, i);
            grid.Children.Add(child);
        }
        return grid;
    }

    public static readonly GridLength Auto = GridLength.Auto;
    public static readonly GridLength Star = new(1, GridUnitType.Star);

    public static Border Card(UIElement? child, double padding = 14) => new Border { Child = child, Padding = new Thickness(padding), BorderThickness = new Thickness(1) }
        .Res(Border.BackgroundProperty, "CardBrush").Res(Border.BorderBrushProperty, "CardStrokeBrush").Res(Border.CornerRadiusProperty, "ItemRadius");

    /// <summary>Das V-Zeichen aus der Vorlage als Vektor.</summary>
    public static FrameworkElement Logo(double size, bool glow = true)
    {
        var grid = new Grid { Width = size, Height = size, IsHitTestVisible = false };
        var left = new Path { Data = Geometry.Parse("M4,12 L30,12 L50,62 L50,90 L42,90 Z"), Stretch = Stretch.None };
        var right = new Path { Data = Geometry.Parse("M96,12 L70,12 L50,62 L50,90 L58,90 Z"), Stretch = Stretch.None };
        left.SetResourceReference(Shape.FillProperty, "AccentGradient");
        right.SetResourceReference(Shape.FillProperty, "AccentBrightBrush");
        var canvas = new Canvas { Width = 100, Height = 100, Children = { left, right } };
        grid.Children.Add(new Viewbox { Child = canvas });
        if (glow && VortexHost.Current.Settings.Current.Theme.Glow > 0)
            grid.Effect = new DropShadowEffect { Color = VortexHost.Current.Theme.Accent, BlurRadius = size * 0.55, ShadowDepth = 0, Opacity = 0.85 * VortexHost.Current.Settings.Current.Theme.Glow };
        return grid;
    }

    /// <summary>Legt einen Hinweistext in ein leeres Eingabefeld.</summary>
    public static Grid WithHint(TextBox box, string text)
    {
        var hint = Text(text, 12.5, "TextFaintBrush");
        (hint.IsHitTestVisible, hint.Margin, hint.VerticalAlignment) = (false, new Thickness(13, 0, 8, 0), VerticalAlignment.Center);
        hint.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding(nameof(TextBox.Text)) { Source = box, Converter = EmptyText.Instance });
        return new Grid { Children = { box, hint } };
    }

    private sealed class EmptyText : System.Windows.Data.IValueConverter
    {
        public static readonly EmptyText Instance = new();
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => value is string { Length: > 0 } ? Visibility.Collapsed : Visibility.Visible;
        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    public static MenuItem MenuItem(string header, string? glyph, Action? click, string? gesture = null, bool enabled = true)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
        if (glyph is not null) item.Icon = Glyph(glyph, 14, "TextDimBrush");
        if (click is not null) item.Click += (_, e) => { e.Handled = true; click(); };
        return item;
    }

    /// <summary>
    /// Öffnet ein Menü. Das Fenster wird dafür kurz aktiviert: Ohne Vordergrund bekäme Windows Klicks außerhalb
    /// nicht mit, und das Menü bliebe stehen.
    /// </summary>
    public static void OpenMenu(ContextMenu menu, FrameworkElement owner, System.Windows.Controls.Primitives.PlacementMode mode = System.Windows.Controls.Primitives.PlacementMode.MousePoint)
    {
        if (menu.Items.Count == 0) return;
        if (PresentationSource.FromVisual(owner) is HwndSource source) WindowActions.ForceForeground(source.Handle);
        menu.PlacementTarget = owner;
        menu.Placement = mode;
        menu.IsOpen = true;
    }

    public static Border Divider(double margin = 10) =>
        new Border { Height = 1, Margin = new Thickness(0, margin, 0, margin) }.Res(Border.BackgroundProperty, "CardStrokeBrush");

    /// <summary>Mausrad scrollt flüssig statt in Sprüngen von drei Zeilen.</summary>
    public static ScrollViewer Scroll(UIElement content)
    {
        var viewer = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (viewer.ScrollableHeight <= 0) return;
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset - e.Delta * 0.6);
            e.Handled = true;
        };
        return viewer;
    }
}

/// <summary>Verlaufskurve mit weicher Füllung, z. B. für die CPU-Auslastung.</summary>
public sealed class Sparkline : FrameworkElement
{
    private readonly Queue<double> _values = new();
    public int Capacity { get; set; } = 48;

    public void Push(double value)
    {
        _values.Enqueue(value);
        while (_values.Count > Capacity) _values.Dequeue();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 4 || ActualHeight < 4) return;
        var accent = VortexHost.Current.Theme.Accent;
        var values = _values.ToArray();
        if (values.Length < 2) values = [0, 0];
        double w = ActualWidth, h = ActualHeight - 3, step = w / (Capacity - 1);
        var start = w - (values.Length - 1) * step;
        Point P(int i) => new(start + i * step, 1.5 + h - h * Math.Clamp(values[i], 0, 100) / 100);

        var line = new StreamGeometry();
        var fill = new StreamGeometry();
        using (var a = line.Open())
        using (var b = fill.Open())
        {
            a.BeginFigure(P(0), false, false);
            b.BeginFigure(new Point(P(0).X, ActualHeight), true, true);
            b.LineTo(P(0), false, false);
            for (var i = 1; i < values.Length; i++)
            {
                Point p0 = P(i - 1), p1 = P(i);
                var mid = (p0.X + p1.X) / 2;
                a.BezierTo(new Point(mid, p0.Y), new Point(mid, p1.Y), p1, true, true);
                b.BezierTo(new Point(mid, p0.Y), new Point(mid, p1.Y), p1, false, true);
            }
            b.LineTo(new Point(P(values.Length - 1).X, ActualHeight), false, false);
        }
        line.Freeze(); fill.Freeze();
        var gradient = new LinearGradientBrush(ThemeService.WithAlpha(accent, 0x70), ThemeService.WithAlpha(accent, 0), 90);
        gradient.Freeze();
        dc.DrawGeometry(gradient, null, fill);
        var pen = new Pen(this.OnLight() ? this.Brush("AccentBrightBrush") : ThemeService.Solid(ThemeService.Mix(accent, Colors.White, 0.2)), 1.8) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}

/// <summary>Schlanker Fortschrittsbalken; optional anklickbar.</summary>
public sealed class ProgressLine : FrameworkElement
{
    private double _value;
    public bool Interactive { get; set; }
    public double Thickness { get; set; } = 4;
    public event Action<double>? Seek;

    public double Value
    {
        get => _value;
        set { value = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0; if (Math.Abs(_value - value) < 0.0005) return; _value = value; InvalidateVisual(); }
    }

    public ProgressLine() { Height = 14; }

    protected override void OnRender(DrawingContext dc)
    {
        double t = Thickness, y = (ActualHeight - t) / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // Trefferfläche
        dc.DrawRoundedRectangle(this.Brush("TrackBrush"), null, new Rect(0, y, ActualWidth, t), t / 2, t / 2);
        var width = ActualWidth * _value;
        if (width > 1) dc.DrawRoundedRectangle(this.Brush("AccentGradient"), null, new Rect(0, y, width, t), t / 2, t / 2);
        if (Interactive && IsMouseOver) dc.DrawEllipse(Brushes.White, null, new Point(Math.Clamp(width, 5, ActualWidth - 5), y + t / 2), 5, 5);
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!Interactive || ActualWidth <= 0) return;
        e.Handled = true;
        var value = Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);
        Value = value;
        Seek?.Invoke(value);
    }
}

/// <summary>Ordnet Kacheln in gleich breiten Spalten an und nutzt die verfügbare Breite voll aus.</summary>
public sealed class TilePanel : Panel
{
    public double MinTileWidth { get; set; } = 104;
    public double TileHeight { get; set; } = 96;
    public double Gap { get; set; } = 4;
    public int Columns { get; private set; } = 1;

    private int CountColumns(double width) => double.IsInfinity(width) ? Math.Max(1, InternalChildren.Count) : Math.Max(1, (int)((width + Gap) / (MinTileWidth + Gap)));

    protected override Size MeasureOverride(Size available)
    {
        Columns = CountColumns(available.Width);
        var width = double.IsInfinity(available.Width) ? MinTileWidth : (available.Width - Gap * (Columns - 1)) / Columns;
        foreach (UIElement child in InternalChildren) child.Measure(new Size(width, TileHeight));
        var rows = (InternalChildren.Count + Columns - 1) / Columns;
        return new Size(double.IsInfinity(available.Width) ? Columns * (MinTileWidth + Gap) : available.Width, rows == 0 ? 0 : rows * TileHeight + (rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Columns = CountColumns(final.Width);
        var width = (final.Width - Gap * (Columns - 1)) / Columns;
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i % Columns * (width + Gap), i / Columns * (TileHeight + Gap), width, TileHeight));
        return final;
    }
}
