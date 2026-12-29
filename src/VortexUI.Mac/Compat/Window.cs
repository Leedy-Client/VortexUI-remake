using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Interop;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;

namespace System.Windows
{
    public enum WindowStyle { None, SingleBorderWindow }
    public enum ResizeMode { NoResize, CanMinimize, CanResize }

    public class Application : Avalonia.Application
    {
        public static new Application Current => (Application)Avalonia.Application.Current!;
        public IReadOnlyList<Window> Windows => [.. Window.All];
        public object? TryFindResource(object key) => TryGetResource(key, ActualThemeVariant, out var value) ? value : null;
        public object FindResource(string key) => TryFindResource(key) ?? throw new KeyNotFoundException(key);
    }

    /// <summary>Fenster mit den Eigenschaften und Ereignissen von WPF.</summary>
    public class Window : Avalonia.Controls.Window
    {
        public static readonly List<Window> All = [];
        private static readonly Stack<Window> Dialogs = new();
        private static int _count;
        private bool _announced;
        internal IntPtr Number { get; } = ++_count;

        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Window);
        public event EventHandler? LocationChanged, StateChanged, SourceInitialized;

        public Window()
        {
            All.Add(this);
            PositionChanged += (_, _) => LocationChanged?.Invoke(this, EventArgs.Empty);
            Activated += (_, _) => { if (Dialogs.TryPeek(out var dialog) && dialog != this) dialog.Activate(); };
        }

        public Dispatcher Dispatcher => Dispatcher.UIThread;
        public double ActualWidth => Bounds.Width;
        public double ActualHeight => Bounds.Height;
        public bool IsMouseOver => IsPointerOver;
        public new Window? Owner { get; set; }
        /// <summary>Unter macOS haben Fenster kein eigenes Symbol, es gilt das des Programms.</summary>
        public new object? Icon { get; set; }

        /// <summary>Verdeckt den gleichnamigen Dienst von Avalonia. So meint „Launcher.Open“ auch in Fenstern die eigene Klasse.</summary>
        public new Launcher? Launcher => null;

        public WindowStyle WindowStyle { set => SystemDecorations = value == WindowStyle.None ? SystemDecorations.None : SystemDecorations.Full; }
        public bool AllowsTransparency { set => TransparencyLevelHint = [value ? WindowTransparencyLevel.Transparent : WindowTransparencyLevel.None]; }
        public ResizeMode ResizeMode { set => (CanResize, CanMaximize, CanMinimize) = (value == ResizeMode.CanResize, value == ResizeMode.CanResize, value != ResizeMode.NoResize); }
        public double Left { get => Position.X / DesktopScaling; set => Position = Position.WithX((int)Math.Round(value * DesktopScaling)); }
        public double Top { get => Position.Y / DesktopScaling; set => Position = Position.WithY((int)Math.Round(value * DesktopScaling)); }

        public override void Show()
        {
            if (!_announced) { _announced = true; SourceInitialized?.Invoke(this, EventArgs.Empty); }
            if (Owner is { IsVisible: true } owner) Show(owner); else base.Show();
        }

        /// <summary>Wartet wie in WPF, bis der Dialog geschlossen ist. Solange nehmen alle anderen Fenster keine Klicks an.</summary>
        public bool? ShowDialog()
        {
            var frame = new DispatcherFrame();
            Closed += (_, _) => frame.Continue = false;
            var blocked = All.FindAll(w => w != this && w.IsHitTestVisible);
            foreach (var w in blocked) w.IsHitTestVisible = false;
            Dialogs.Push(this);
            try { Show(); Dispatcher.PushFrame(frame); }
            finally
            {
                Dialogs.Pop();
                foreach (var w in blocked) w.IsHitTestVisible = true;
            }
            return null;
        }

        public void DragMove() { if (Mouse.Press is { } press) BeginMoveDrag(press); }

        protected virtual void OnClosing(CancelEventArgs e) { }
        protected sealed override void OnClosing(WindowClosingEventArgs e) { OnClosing((CancelEventArgs)e); base.OnClosing(e); }
        protected override void OnClosed(EventArgs e) { All.Remove(this); base.OnClosed(e); }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == WindowStateProperty) StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public static class PresentationSource
    {
        public static object? FromVisual(Visual visual) => TopLevel.GetTopLevel(visual) is Window w ? new HwndSource(new WindowInteropHelper(w).Handle) : null;
    }

    public static class SystemParameters
    {
        private static MonitorDevice Primary => Monitors.GetAll()[0];
        public static Rect WorkArea => new(Primary.Free.X, Primary.Free.Y, Primary.Free.Width, Primary.Free.Height);
        public static double PrimaryScreenWidth => Primary.WidthDip;
        public static double PrimaryScreenHeight => Primary.HeightDip;
        /// <summary>Falsch, wenn in den Bedienungshilfen „Bewegung reduzieren“ an ist.</summary>
        public static bool ClientAreaAnimation => !ObjC.Available || !ObjC.SendBool(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "accessibilityDisplayShouldReduceMotion");
    }

    public static class Clipboard
    {
        public static void SetText(string text) => _ = (Window.All.Find(w => w.IsActive) ?? Window.All.FirstOrDefault())?.Clipboard?.SetTextAsync(text);
    }
}

namespace System.Windows.Interop
{
    /// <summary>Liefert das NSWindow hinter einem Fenster.</summary>
    public sealed class WindowInteropHelper(Window window)
    {
        /// <summary>Ohne echtes Fenstersystem, also in der Prüfung, vertritt eine eigene Nummer das NSWindow.</summary>
        public IntPtr Handle => window.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle mac ? mac.NSWindow : window.Number;
        public IntPtr EnsureHandle() => Handle;
    }

    public sealed class HwndSource(IntPtr handle) { public IntPtr Handle => handle; }
}

namespace System.Windows.Shell
{
    /// <summary>
    /// Eigene Titelzeile. Auf dem Mac bleiben die drei Knöpfe von macOS links oben, der Inhalt reicht darunter. Auf den oberen
    /// 28 Punkten nimmt macOS die Klicks selbst an, dort darf nichts zum Anklicken liegen.
    /// </summary>
    public sealed class WindowChrome
    {
        public double CaptionHeight { get; init; }
        public Thickness ResizeBorderThickness { get; init; }
        public Thickness GlassFrameThickness { get; init; }
        public bool UseAeroCaptionButtons { get; init; }

        public static void SetWindowChrome(Window window, WindowChrome chrome)
        {
            window.SystemDecorations = SystemDecorations.Full;
            window.ExtendClientAreaToDecorationsHint = true;
            window.ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.PreferSystemChrome;
            window.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (e.GetPosition(window).Y > chrome.CaptionHeight + 28 || !e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) return;
                if (e.ClickCount == 2) window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                else window.BeginMoveDrag(e);
            });
            window.KeyDown += (_, e) =>
            {
                if (e.KeyModifiers != KeyModifiers.Meta) return;
                if (e.Key == Avalonia.Input.Key.W) window.Close();
                else if (e.Key == Avalonia.Input.Key.M) window.WindowState = WindowState.Minimized;
            };
        }

        /// <summary>Knöpfe und Felder verarbeiten ihren Klick selbst, er kommt hier gar nicht erst an.</summary>
        public static void SetIsHitTestVisibleInChrome(Control element, bool value) { }
    }
}
