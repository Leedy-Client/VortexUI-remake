using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace System.Windows
{
    public enum Visibility { Visible, Hidden, Collapsed }

    /// <summary>Namen, die der gemeinsame Quelltext innerhalb eines Elements ohne Zusatz benutzt. Erweiterungen findet der Compiler dort nicht.</summary>
    public static class Names { public static AvaloniaProperty StyleProperty => StyledElement.ThemeProperty; }

    public static class ElementExtensions
    {
        private static readonly ConditionalWeakTable<Visual, List<Action>> VisibleHandlers = new();

        extension(Visual v)
        {
            public Visibility Visibility { get => v.IsVisible ? Visibility.Visible : Visibility.Collapsed; set => v.IsVisible = value == Visibility.Visible; }
            public double ActualWidth => v.Bounds.Width;
            public double ActualHeight => v.Bounds.Height;
            public Size RenderSize => v.Bounds.Size;
        }

        extension(AvaloniaObject o)
        {
            public Dispatcher Dispatcher => Dispatcher.UIThread;
        }

        extension(Control c)
        {
            public static AvaloniaProperty StyleProperty => StyledElement.ThemeProperty;
            public static AvaloniaProperty BackgroundProperty => Avalonia.Controls.Border.BackgroundProperty;
            public static AvaloniaProperty BorderBrushProperty => Avalonia.Controls.Border.BorderBrushProperty;
            public static AvaloniaProperty ForegroundProperty => TextBlock.ForegroundProperty;
            public bool IsMouseCaptureWithin => Mouse.Captured is Visual held && (held == c || c.IsVisualAncestorOf(held));
            public object? ToolTip { get => Avalonia.Controls.ToolTip.GetTip(c); set => Avalonia.Controls.ToolTip.SetTip(c, value); }
            public bool SnapsToDevicePixels { get => true; set { } }
            /// <summary>Genügt für Elemente mit fester Größe, deren Umgebung nicht mitrechnet, wie die Fläche im Widget-Builder.</summary>
            public Transform? LayoutTransform { set => (c.RenderTransformOrigin, c.RenderTransform) = (RelativePoint.TopLeft, value); }
            public object? FocusVisualStyle { get => null; set => c.FocusAdorner = value as ITemplate<Control>; }
            public bool AllowDrop { get => Avalonia.Input.DragDrop.GetAllowDrop(c); set => Avalonia.Input.DragDrop.SetAllowDrop(c, value); }
        }

        public static void SetResourceReference(this StyledElement element, AvaloniaProperty property, string key) => element.Bind(property, element.GetResourceObservable(key));

        /// <summary>Wie in WPF: Ein noch nicht eingehängtes Element findet wenigstens die Werte der Anwendung.</summary>
        public static object? TryFindResource(this StyledElement element, object key)
        {
            if (element.TryFindResource(key, element.ActualThemeVariant, out var value)) return value;
            return Application.Current!.TryGetResource(key, element.ActualThemeVariant, out value) ? value : null;
        }

        public static object FindResource(this StyledElement element, string key) => TryFindResource(element, key) ?? throw new KeyNotFoundException(key);

        public static void OnVisibleChanged(this Control element, Action action) => element.PropertyChanged += (_, e) => { if (e.Property == Visual.IsVisibleProperty) action(); };
    }

    /// <summary>Selbst gezeichnetes Element. Übersetzt <c>OnRender</c> und die Mausmethoden von WPF.</summary>
    public abstract class Drawn : Control
    {
        protected double ActualWidth => Bounds.Width;
        protected double ActualHeight => Bounds.Height;
        protected bool IsMouseOver => IsPointerOver;
        protected bool IsMouseCaptured => ReferenceEquals(Mouse.Captured, this);
        protected bool CaptureMouse() { Mouse.Capture(this); return true; }
        protected void ReleaseMouseCapture() { if (IsMouseCaptured) Mouse.Capture(null); }

        protected virtual void OnRender(DrawingContext dc) { }
        public sealed override void Render(Avalonia.Media.DrawingContext context) => OnRender(new DrawingContext(context));

        protected virtual void OnMouseEnter(MouseEventArgs e) { }
        protected virtual void OnMouseLeave(MouseEventArgs e) { }
        protected virtual void OnMouseMove(MouseEventArgs e) { }
        protected virtual void OnMouseLeftButtonDown(MouseButtonEventArgs e) { }
        protected virtual void OnMouseLeftButtonUp(MouseButtonEventArgs e) { }

        protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); OnMouseEnter(new(e)); }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); OnMouseLeave(new(e)); }
        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); OnMouseMove(new(e)); }
        protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (e.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed) OnMouseLeftButtonDown(new(e)); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) OnMouseLeftButtonUp(new(e)); }
    }
}

namespace System.Windows.Controls
{
    public class Border : Avalonia.Controls.Border
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Border);
        public double ActualWidth => Bounds.Width;
        public double ActualHeight => Bounds.Height;
        public bool IsMouseOver => IsPointerOver;
        public bool IsMouseCaptured => ReferenceEquals(Mouse.Captured, this);
        public bool CaptureMouse() { Mouse.Capture(this); return true; }
        public void ReleaseMouseCapture() { if (IsMouseCaptured) Mouse.Capture(null); }

        protected virtual void OnMouseEnter(MouseEventArgs e) { }
        protected virtual void OnMouseLeave(MouseEventArgs e) { }
        protected virtual void OnMouseMove(MouseEventArgs e) { }
        protected virtual void OnMouseDown(MouseButtonEventArgs e) { }
        protected virtual void OnMouseLeftButtonDown(MouseButtonEventArgs e) { }
        protected virtual void OnMouseLeftButtonUp(MouseButtonEventArgs e) { }
        protected virtual void OnMouseRightButtonUp(MouseButtonEventArgs e) { }

        protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); OnMouseEnter(new(e)); }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); OnMouseLeave(new(e)); }
        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); OnMouseMove(new(e)); }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            OnMouseDown(new(e));
            if (e.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed) OnMouseLeftButtonDown(new(e));
        }
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) OnMouseLeftButtonUp(new(e));
            if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Right) OnMouseRightButtonUp(new(e));
        }
    }

    public class Grid : Avalonia.Controls.Grid
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Grid);
        public double ActualWidth => Bounds.Width;
        public double ActualHeight => Bounds.Height;
        public bool IsMouseOver => IsPointerOver;
        public bool IsMouseCaptured => ReferenceEquals(Mouse.Captured, this);
        public bool CaptureMouse() { Mouse.Capture(this); return true; }
        public void ReleaseMouseCapture() { if (IsMouseCaptured) Mouse.Capture(null); }

        protected virtual void OnMouseMove(MouseEventArgs e) { }
        protected virtual void OnMouseLeftButtonDown(MouseButtonEventArgs e) { }
        protected virtual void OnMouseLeftButtonUp(MouseButtonEventArgs e) { }
        protected virtual void OnPreviewMouseWheel(MouseWheelEventArgs e) { }
        /// <summary>Wer das Mausrad selbst auswertet, bekommt es in vollen Rasten.</summary>
        protected virtual bool WantsWheel => false;
        protected virtual void OnLostMouseCapture(MouseEventArgs e) { }

        public Grid() => AddHandler(PointerWheelChangedEvent, (_, e) => { if (WantsWheel) MouseWheelEventArgs.Collect(this, e, OnPreviewMouseWheel); }, RoutingStrategies.Tunnel);
        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); OnMouseMove(new(e)); }
        protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (e.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed) OnMouseLeftButtonDown(new(e)); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) OnMouseLeftButtonUp(new(e)); }
        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); if (Mouse.Last is { } last) OnLostMouseCapture(new(last)); }
    }

    public static class PanelExtensions
    {
        extension(Avalonia.Controls.Panel)
        {
            public static void SetZIndex(Control element, int value) => element.ZIndex = value;
            public static int GetZIndex(Control element) => element.ZIndex;
        }
    }

    public class StackPanel : Avalonia.Controls.StackPanel { protected override Type StyleKeyOverride => typeof(Avalonia.Controls.StackPanel); }

    public class Button : Avalonia.Controls.Button
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Button);
        public double ActualWidth => Bounds.Width;
        public double ActualHeight => Bounds.Height;
        public bool IsMouseOver => IsPointerOver;
        protected virtual void OnIsPressedChanged(EventArgs e) { }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsPressedProperty) OnIsPressedChanged(EventArgs.Empty);
        }
    }

    public class CheckBox : Avalonia.Controls.CheckBox
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.CheckBox);
        public new event EventHandler? Checked, Unchecked;
        protected override void OnIsCheckedChanged(RoutedEventArgs e) { base.OnIsCheckedChanged(e); (IsChecked == true ? Checked : Unchecked)?.Invoke(this, e); }
    }

    public class RadioButton : Avalonia.Controls.RadioButton
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.RadioButton);
        public new event EventHandler? Checked, Unchecked;
        protected override void OnIsCheckedChanged(RoutedEventArgs e) { base.OnIsCheckedChanged(e); (IsChecked == true ? Checked : Unchecked)?.Invoke(this, e); }
    }

    public class TextBox : Avalonia.Controls.TextBox
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.TextBox);
        /// <summary>WPF kennt hier nie null und meldet Änderungen sofort, Avalonia erst nach dem Zeichnen.</summary>
        public new string Text { get => base.Text ?? ""; set => base.Text = value; }
        public new event EventHandler? TextChanged;
        /// <summary>Beim Markieren von rechts nach links liegt der Anfang in Avalonia hinter dem Ende.</summary>
        public new int SelectionStart { get => Math.Min(base.SelectionStart, SelectionEnd); set => base.SelectionStart = value; }
        public int SelectionLength => Math.Abs(base.SelectionStart - SelectionEnd);
        public void Select(int start, int length) => (base.SelectionStart, SelectionEnd) = (start, start + length);
        public void AppendText(string text) => Text += text;
        public ScrollBarVisibility VerticalScrollBarVisibility { get => ScrollViewer.GetVerticalScrollBarVisibility(this); set => ScrollViewer.SetVerticalScrollBarVisibility(this, value); }
        public ScrollBarVisibility HorizontalScrollBarVisibility { get => ScrollViewer.GetHorizontalScrollBarVisibility(this); set => ScrollViewer.SetHorizontalScrollBarVisibility(this, value); }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == TextProperty) TextChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public class ContextMenu : Avalonia.Controls.ContextMenu
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.ContextMenu);
        public new Control? PlacementTarget { get; set; }
        public new PlacementMode Placement { set => base.Placement = System.Windows.Controls.Primitives.Placing.Of(value); }
        public new bool IsOpen
        {
            get => base.IsOpen;
            set { if (value && PlacementTarget is { } target) Open(target); else Close(); }
        }
    }

    public class MenuItem : Avalonia.Controls.MenuItem
    {
        public static readonly StyledProperty<string> InputGestureTextProperty = AvaloniaProperty.Register<MenuItem, string>(nameof(InputGestureText), "");
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.MenuItem);
        public string InputGestureText { get => GetValue(InputGestureTextProperty); set => SetValue(InputGestureTextProperty, value); }
        public bool IsCheckable { get => ToggleType != MenuItemToggleType.None; set => ToggleType = value ? MenuItemToggleType.CheckBox : MenuItemToggleType.None; }
    }

    public static class ToolTipService
    {
        public static void SetInitialShowDelay(Control element, int milliseconds) => Avalonia.Controls.ToolTip.SetShowDelay(element, milliseconds);
        public static void SetPlacement(Control element, PlacementMode mode) => Avalonia.Controls.ToolTip.SetPlacement(element, System.Windows.Controls.Primitives.Placing.Of(mode));
        public static void SetIsEnabled(Control element, bool value) => Avalonia.Controls.ToolTip.SetServiceEnabled(element, value);
    }

    public static class ScrollExtensions
    {
        extension(ScrollViewer v)
        {
            public double VerticalOffset => v.Offset.Y;
            public double HorizontalOffset => v.Offset.X;
            public double ScrollableHeight => Math.Max(0, v.Extent.Height - v.Viewport.Height);
            public double ScrollableWidth => Math.Max(0, v.Extent.Width - v.Viewport.Width);
            public double ViewportHeight => v.Viewport.Height;
            public double ViewportWidth => v.Viewport.Width;
            public double ExtentHeight => v.Extent.Height;
        }
        public static void ScrollToVerticalOffset(this ScrollViewer v, double y) => v.Offset = v.Offset.WithY(Math.Clamp(y, 0, Math.Max(0, v.Extent.Height - v.Viewport.Height)));
        public static void ScrollToHorizontalOffset(this ScrollViewer v, double x) => v.Offset = v.Offset.WithX(Math.Clamp(x, 0, Math.Max(0, v.Extent.Width - v.Viewport.Width)));
        public static void ScrollToTop(this ScrollViewer v) => v.ScrollToHome();
    }
}

namespace System.Windows.Automation
{
    public static class AutomationProperties
    {
        public static void SetName(Control element, string? name) => Avalonia.Automation.AutomationProperties.SetName(element, name);
        public static void SetHelpText(Control element, string? text) => Avalonia.Automation.AutomationProperties.SetHelpText(element, text);
    }
}

namespace System.Windows.Shapes { public class Path : Avalonia.Controls.Shapes.Path; }

namespace System.Windows.Threading
{
    /// <summary>Zeitgeber mit den Konstruktoren von WPF. Dort läuft er sofort los, wenn Takt und Ziel mitgegeben werden.</summary>
    public class DispatcherTimer : Avalonia.Threading.DispatcherTimer
    {
        public DispatcherTimer() : base(Avalonia.Threading.DispatcherPriority.Background) { }
        public DispatcherTimer(Avalonia.Threading.DispatcherPriority priority) : base(priority) { }
        public DispatcherTimer(TimeSpan interval, Avalonia.Threading.DispatcherPriority priority, EventHandler callback, Dispatcher _) : base(interval, priority, callback) { }
    }

    public static class DispatcherExtensions
    {
        public static void BeginInvoke(this Dispatcher d, Action action) => d.Post(action);
        public static void BeginInvoke(this Dispatcher d, Avalonia.Threading.DispatcherPriority priority, Action action) => d.Post(action, priority);
        public static void BeginInvoke(this Dispatcher d, Action action, Avalonia.Threading.DispatcherPriority priority) => d.Post(action, priority);
    }
}
