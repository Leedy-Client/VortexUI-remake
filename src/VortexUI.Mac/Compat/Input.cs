using System.Runtime.CompilerServices;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace System.Windows.Input;

public enum MouseButton { Left, Middle, Right, XButton1, XButton2 }
public enum MouseButtonState { Released, Pressed }
[Flags] public enum ModifierKeys { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

public class MouseEventArgs(PointerEventArgs inner) : EventArgs
{
    protected PointerEventArgs Inner { get; } = inner;
    private PointerPointProperties State => Inner.GetCurrentPoint(null).Properties;
    public Point GetPosition(Visual? relativeTo) => Inner.GetPosition(relativeTo);
    public bool Handled { get => Inner.Handled; set => Inner.Handled = value; }
    public object? Source => Inner.Source;
    public object? OriginalSource => Inner.Source;
    public MouseButtonState LeftButton => State.IsLeftButtonPressed ? MouseButtonState.Pressed : MouseButtonState.Released;
    public MouseButtonState RightButton => State.IsRightButtonPressed ? MouseButtonState.Pressed : MouseButtonState.Released;
    public MouseButtonState MiddleButton => State.IsMiddleButtonPressed ? MouseButtonState.Pressed : MouseButtonState.Released;
}

public sealed class MouseButtonEventArgs(PointerEventArgs inner) : MouseEventArgs(inner)
{
    public MouseButtonState ButtonState => Inner is PointerPressedEventArgs ? MouseButtonState.Pressed : MouseButtonState.Released;
    public int ClickCount => Inner is PointerPressedEventArgs p ? p.ClickCount : 1;
    public MouseButton ChangedButton => (Inner is PointerReleasedEventArgs r ? r.InitialPressMouseButton : Inner.GetCurrentPoint(null).Properties.PointerUpdateKind.GetMouseButton()) switch
    {
        Avalonia.Input.MouseButton.Right => MouseButton.Right, Avalonia.Input.MouseButton.Middle => MouseButton.Middle,
        Avalonia.Input.MouseButton.XButton1 => MouseButton.XButton1, Avalonia.Input.MouseButton.XButton2 => MouseButton.XButton2, _ => MouseButton.Left,
    };
}

/// <param name="notch">Volle Raste, oder null für die Bewegung, wie sie vom Trackpad kommt.</param>
public sealed class MouseWheelEventArgs(PointerWheelEventArgs inner, int? notch = null) : MouseEventArgs(inner)
{
    /// <summary>Ohne Rasten so bemessen, dass Listen genauso weit laufen wie die Finger auf dem Trackpad.</summary>
    public int Delta => notch ?? (int)Math.Round(((PointerWheelEventArgs)Inner).Delta.Y * 84);

    private static readonly ConditionalWeakTable<object, StrongBox<double>> Sums = new();

    /// <summary>Sammelt die vielen kleinen Schritte eines Trackpads. Erst eine volle Raste blättert, zoomt oder ändert die Lautstärke.</summary>
    internal static void Collect(object target, PointerWheelEventArgs e, Action<MouseWheelEventArgs> whole)
    {
        var sum = Sums.GetOrCreateValue(target);
        if (sum.Value * e.Delta.Y < 0) sum.Value = 0;
        sum.Value += e.Delta.Y;
        if (Math.Abs(sum.Value) < 0.9) { e.Handled = true; return; }
        var notch = Math.Sign(sum.Value) * 120;
        sum.Value = 0;
        whole(new(e, notch));
    }
}

public delegate void MouseEventHandler(object sender, MouseEventArgs e);
public delegate void MouseButtonEventHandler(object sender, MouseButtonEventArgs e);
public delegate void MouseWheelEventHandler(object sender, MouseWheelEventArgs e);
public delegate void KeyEventHandler(object sender, KeyEventArgs e);
public delegate void TextCompositionEventHandler(object sender, TextInputEventArgs e);
public delegate void KeyboardFocusChangedEventHandler(object sender, RoutedEventArgs e);

/// <summary>Ein WPF-Ereignis als Wert: Aus <c>x.MouseMove += f</c> macht der Compiler <c>x.MouseMove = x.MouseMove + f</c>.</summary>
public readonly struct Hook<T>(Action<T> add, Action<T> remove) where T : Delegate
{
    private readonly Action<T> _add = add, _remove = remove;
    public static Hook<T> operator +(Hook<T> hook, T handler) { hook._add(handler); return hook; }
    public static Hook<T> operator -(Hook<T> hook, T handler) { hook._remove(handler); return hook; }
}

internal static class Hooks
{
    private static readonly ConditionalWeakTable<object, Dictionary<(RoutedEvent, RoutingStrategies, Delegate), Delegate>> Handlers = new();

    public static Hook<T> On<T, TArgs>(Interactive target, RoutedEvent<TArgs> routed, Func<T, EventHandler<TArgs>> wrap, RoutingStrategies route = RoutingStrategies.Bubble) where T : Delegate where TArgs : RoutedEventArgs =>
        new(f =>
        {
            var handler = wrap(f);
            Handlers.GetOrCreateValue(target)[(routed, route, f)] = handler;
            target.AddHandler(routed, handler, route);
        }, f =>
        {
            if (Handlers.TryGetValue(target, out var known) && known.Remove((routed, route, f), out var handler)) target.RemoveHandler(routed, handler);
        });
}

public static class Mouse
{
    internal static PointerEventArgs? Last { get; private set; }
    /// <summary>Der letzte Druck auf eine Taste. macOS verlangt ihn, um ein Fenster zu verschieben.</summary>
    internal static PointerPressedEventArgs? Press { get; private set; }
    private static IPointer? Pointer => Last?.Pointer;

    internal static void Track(PointerEventArgs e) { Last = e; if (e is PointerPressedEventArgs press) Press = press; }

    public static void Capture(Control? element) => Pointer?.Capture(element);
    public static IInputElement? Captured => Pointer?.Captured;
    public static Point GetPosition(Visual relativeTo) => Last?.GetPosition(relativeTo) ?? default;
    public static MouseButtonState LeftButton => Last?.GetCurrentPoint(null).Properties.IsLeftButtonPressed == true ? MouseButtonState.Pressed : MouseButtonState.Released;
}

public static class Keyboard
{
    private static KeyModifiers _modifiers;

    /// <summary>Zusatztasten aus dem letzten Ereignis. macOS nennt sie nur zusammen mit Tasten und Maus.</summary>
    public static ModifierKeys Modifiers =>
        (_modifiers.HasFlag(KeyModifiers.Alt) ? ModifierKeys.Alt : 0) | (_modifiers.HasFlag(KeyModifiers.Control) ? ModifierKeys.Control : 0)
        | (_modifiers.HasFlag(KeyModifiers.Shift) ? ModifierKeys.Shift : 0) | (_modifiers.HasFlag(KeyModifiers.Meta) ? ModifierKeys.Windows : 0);

    /// <summary>Bei einem ganzen Fenster heißt das: Kein Eingabefeld hat mehr den Fokus.</summary>
    public static void Focus(Control element) { if (element is TopLevel window) window.FocusManager?.ClearFocus(); else element.Focus(); }
    public static object? FocusedElement => System.Windows.Window.All.Find(w => w.IsActive)?.FocusManager?.GetFocusedElement();
    public static void ClearFocus() { foreach (var w in System.Windows.Window.All) w.FocusManager?.ClearFocus(); }

    /// <summary>Merkt sich Zeiger und Zusatztasten aller Fenster, denn der gemeinsame Quelltext fragt sie ohne Ereignis ab.</summary>
    internal static void Install()
    {
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>((_, e) => { Mouse.Track(e); _modifiers = e.KeyModifiers; }, RoutingStrategies.Tunnel, true);
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>((_, e) => { Mouse.Track(e); _modifiers = e.KeyModifiers; }, RoutingStrategies.Tunnel, true);
        InputElement.PointerReleasedEvent.AddClassHandler<TopLevel>((_, e) => { Mouse.Track(e); _modifiers = e.KeyModifiers; }, RoutingStrategies.Tunnel, true);
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>((_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel, true);
        InputElement.KeyUpEvent.AddClassHandler<TopLevel>((_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel, true);
    }
}

public static class Cursors
{
    private static readonly Dictionary<StandardCursorType, Cursor> Known = [];
    private static Cursor Get(StandardCursorType type) => Known.TryGetValue(type, out var c) ? c : Known[type] = new Cursor(type);
    public static Cursor Hand => Get(StandardCursorType.Hand);
    public static Cursor Arrow => Get(StandardCursorType.Arrow);
    public static Cursor IBeam => Get(StandardCursorType.Ibeam);
    public static Cursor Cross => Get(StandardCursorType.Cross);
    public static Cursor None => Get(StandardCursorType.None);
    public static Cursor SizeAll => Get(StandardCursorType.SizeAll);
    public static Cursor SizeNWSE => Get(StandardCursorType.BottomRightCorner);
    public static Cursor SizeNESW => Get(StandardCursorType.BottomLeftCorner);
    public static Cursor SizeNS => Get(StandardCursorType.SizeNorthSouth);
    public static Cursor SizeWE => Get(StandardCursorType.SizeWestEast);
}

/// <summary>Die WPF-Ereignisse für Maus, Tastatur und Fokus auf jedem Avalonia-Element.</summary>
public static class InputEvents
{
    private static EventHandler<PointerPressedEventArgs> Pressed(Control c, MouseButtonEventHandler f, Func<PointerPointProperties, bool> which) =>
        (_, e) => { if (which(e.GetCurrentPoint(c).Properties)) f(c, new MouseButtonEventArgs(e)); };
    private static EventHandler<PointerReleasedEventArgs> Released(Control c, MouseButtonEventHandler f, Avalonia.Input.MouseButton? which) =>
        (_, e) => { if (which is null || e.InitialPressMouseButton == which) f(c, new MouseButtonEventArgs(e)); };
    private static bool IsLeft(PointerPointProperties p) => p.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed;
    private static bool IsRight(PointerPointProperties p) => p.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;

    extension(Control c)
    {
        public Hook<MouseButtonEventHandler> MouseDown { get => Hooks.On<MouseButtonEventHandler, PointerPressedEventArgs>(c, InputElement.PointerPressedEvent, f => Pressed(c, f, _ => true)); set { } }
        public Hook<MouseButtonEventHandler> MouseUp { get => Hooks.On<MouseButtonEventHandler, PointerReleasedEventArgs>(c, InputElement.PointerReleasedEvent, f => Released(c, f, null)); set { } }
        public Hook<MouseButtonEventHandler> PreviewMouseDown { get => Hooks.On<MouseButtonEventHandler, PointerPressedEventArgs>(c, InputElement.PointerPressedEvent, f => Pressed(c, f, _ => true), RoutingStrategies.Tunnel); set { } }
        public Hook<MouseButtonEventHandler> MouseLeftButtonDown { get => Hooks.On<MouseButtonEventHandler, PointerPressedEventArgs>(c, InputElement.PointerPressedEvent, f => Pressed(c, f, IsLeft)); set { } }
        public Hook<MouseButtonEventHandler> PreviewMouseLeftButtonDown { get => Hooks.On<MouseButtonEventHandler, PointerPressedEventArgs>(c, InputElement.PointerPressedEvent, f => Pressed(c, f, IsLeft), RoutingStrategies.Tunnel); set { } }
        public Hook<MouseButtonEventHandler> MouseLeftButtonUp { get => Hooks.On<MouseButtonEventHandler, PointerReleasedEventArgs>(c, InputElement.PointerReleasedEvent, f => Released(c, f, Avalonia.Input.MouseButton.Left)); set { } }
        public Hook<MouseButtonEventHandler> PreviewMouseLeftButtonUp { get => Hooks.On<MouseButtonEventHandler, PointerReleasedEventArgs>(c, InputElement.PointerReleasedEvent, f => Released(c, f, Avalonia.Input.MouseButton.Left), RoutingStrategies.Tunnel); set { } }
        public Hook<MouseButtonEventHandler> MouseRightButtonDown { get => Hooks.On<MouseButtonEventHandler, PointerPressedEventArgs>(c, InputElement.PointerPressedEvent, f => Pressed(c, f, IsRight)); set { } }
        public Hook<MouseButtonEventHandler> MouseRightButtonUp { get => Hooks.On<MouseButtonEventHandler, PointerReleasedEventArgs>(c, InputElement.PointerReleasedEvent, f => Released(c, f, Avalonia.Input.MouseButton.Right)); set { } }
        public Hook<MouseButtonEventHandler> PreviewMouseRightButtonUp { get => Hooks.On<MouseButtonEventHandler, PointerReleasedEventArgs>(c, InputElement.PointerReleasedEvent, f => Released(c, f, Avalonia.Input.MouseButton.Right), RoutingStrategies.Tunnel); set { } }
        public Hook<MouseEventHandler> MouseMove { get => Hooks.On<MouseEventHandler, PointerEventArgs>(c, InputElement.PointerMovedEvent, f => (_, e) => f(c, new MouseEventArgs(e))); set { } }
        public Hook<MouseEventHandler> PreviewMouseMove { get => Hooks.On<MouseEventHandler, PointerEventArgs>(c, InputElement.PointerMovedEvent, f => (_, e) => f(c, new MouseEventArgs(e)), RoutingStrategies.Tunnel); set { } }
        public Hook<MouseEventHandler> MouseEnter { get => Hooks.On<MouseEventHandler, PointerEventArgs>(c, InputElement.PointerEnteredEvent, f => (_, e) => f(c, new MouseEventArgs(e)), RoutingStrategies.Direct); set { } }
        public Hook<MouseEventHandler> MouseLeave { get => Hooks.On<MouseEventHandler, PointerEventArgs>(c, InputElement.PointerExitedEvent, f => (_, e) => f(c, new MouseEventArgs(e)), RoutingStrategies.Direct); set { } }
        public Hook<MouseWheelEventHandler> MouseWheel { get => Hooks.On<MouseWheelEventHandler, PointerWheelEventArgs>(c, InputElement.PointerWheelChangedEvent, f => (_, e) => MouseWheelEventArgs.Collect(c, e, whole => f(c, whole))); set { } }
        public Hook<MouseWheelEventHandler> PreviewMouseWheel { get => Hooks.On<MouseWheelEventHandler, PointerWheelEventArgs>(c, InputElement.PointerWheelChangedEvent, f => (_, e) => f(c, new MouseWheelEventArgs(e)), RoutingStrategies.Tunnel); set { } }
        public Hook<KeyEventHandler> PreviewKeyDown { get => Hooks.On<KeyEventHandler, KeyEventArgs>(c, InputElement.KeyDownEvent, f => (_, e) => f(c, e), RoutingStrategies.Tunnel); set { } }
        public Hook<KeyEventHandler> PreviewKeyUp { get => Hooks.On<KeyEventHandler, KeyEventArgs>(c, InputElement.KeyUpEvent, f => (_, e) => f(c, e), RoutingStrategies.Tunnel); set { } }
        public Hook<TextCompositionEventHandler> PreviewTextInput { get => Hooks.On<TextCompositionEventHandler, TextInputEventArgs>(c, InputElement.TextInputEvent, f => (_, e) => f(c, e), RoutingStrategies.Tunnel); set { } }
        public Hook<KeyboardFocusChangedEventHandler> LostKeyboardFocus { get => Hooks.On<KeyboardFocusChangedEventHandler, RoutedEventArgs>(c, InputElement.LostFocusEvent, f => (_, e) => f(c, e)); set { } }
        public Hook<KeyboardFocusChangedEventHandler> GotKeyboardFocus { get => Hooks.On<KeyboardFocusChangedEventHandler, GotFocusEventArgs>(c, InputElement.GotFocusEvent, f => (_, e) => f(c, e)); set { } }

        public bool IsMouseOver => c.IsPointerOver;
        public bool IsKeyboardFocused => c.IsFocused;
        public bool IsKeyboardFocusWithin => c.IsKeyboardFocusWithin;
        public bool IsMouseCaptured => ReferenceEquals(Mouse.Captured, c);
    }

    public static bool CaptureMouse(this Control c) { Mouse.Capture(c); return true; }
    public static void ReleaseMouseCapture(this Control c) { if (ReferenceEquals(Mouse.Captured, c)) Mouse.Capture(null); }

    extension(KeyEventArgs e)
    {
        public Key SystemKey => e.Key;
        public bool IsRepeat => false;
    }
}
