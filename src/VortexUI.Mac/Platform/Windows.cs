using System.Runtime.InteropServices;
using Avalonia.Platform;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>Rechteck in Punkten des Bildschirms. Der Name kommt aus dem gemeinsamen Quelltext.</summary>
public struct RECT(int left, int top, int right, int bottom)
{
    public int Left = left, Top = top, Right = right, Bottom = bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

/// <summary>
/// Monitorfläche in echten Pixeln. macOS rechnet in Punkten, auf einem Retina-Display sind das zwei Pixel je Richtung.
/// </summary>
public sealed record MonitorDevice(IntPtr Handle, string DeviceName, string Key, string FriendlyName, RECT Bounds, RECT WorkArea, bool IsPrimary, double Scale)
{
    public double WidthDip => Bounds.Width / Scale;
    public double HeightDip => Bounds.Height / Scale;
    /// <summary>Mausposition in Punkten, gemessen von der linken oberen Ecke dieses Bildschirms.</summary>
    public (double X, double Y)? Cursor() => Native.Cursor() is { } p ? (p.X - Origin.X, p.Y - Origin.Y) : null;
    /// <summary>Lage in Punkten, so wie Fenster platziert werden.</summary>
    public PixelPoint Origin { get; init; } = new((int)(Bounds.Left / Scale), (int)(Bounds.Top / Scale));
    public PixelRect Free { get; init; } = new((int)(WorkArea.Left / Scale), (int)(WorkArea.Top / Scale), (int)(WorkArea.Width / Scale), (int)(WorkArea.Height / Scale));
}

public static class Monitors
{
    /// <summary>Liefert die Bildschirme des Fenstersystems. Setzt die Anwendung beim Start.</summary>
    public static Func<Avalonia.Controls.Screens?> Source { get; set; } = () => null;

    public static List<MonitorDevice> GetAll()
    {
        var screens = Source()?.All;
        if (screens is not { Count: > 0 }) return [new MonitorDevice(1, "Bildschirm 1", "bildschirm-1", "Bildschirm", new RECT(0, 0, 1440, 900), new RECT(0, 0, 1440, 900), true, 1)];
        return [.. screens.OrderByDescending(s => s.IsPrimary).ThenBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).Select(Describe)];
    }

    private static MonitorDevice Describe(Screen s, int index)
    {
        // Fenster und Bildschirme zählt macOS in Punkten, Windows (nur im Test) in Pixeln.
        double points = ObjC.Available ? 1 : s.Scaling, scale = s.Scaling;
        RECT ToPixels(PixelRect r)
        {
            double f = scale / points;
            return new((int)(r.X * f), (int)(r.Y * f), (int)((r.X + r.Width) * f), (int)((r.Y + r.Height) * f));
        }
        var name = string.IsNullOrWhiteSpace(s.DisplayName) ? $"Bildschirm {index + 1}" : s.DisplayName;
        return new MonitorDevice(index + 1, $"Bildschirm {index + 1}", $"{name}|{s.Bounds.Width}x{s.Bounds.Height}|{s.Bounds.X},{s.Bounds.Y}", name, ToPixels(s.Bounds), ToPixels(s.WorkingArea), s.IsPrimary, scale)
        { Origin = s.Bounds.Position, Free = s.WorkingArea };
    }

    public static IntPtr UnderCursor()
    {
        if (Native.Cursor() is not { } p) return 0;
        return GetAll().FirstOrDefault(m => p.X >= m.Origin.X && p.X < m.Origin.X + m.WidthDip && p.Y >= m.Origin.Y && p.Y < m.Origin.Y + m.HeightDip)?.Handle ?? 0;
    }
}

/// <summary>Ein laufendes Programm. Der Dock von macOS zeigt Programme statt einzelner Fenster, VortexUI hält es genauso.</summary>
public sealed record AppWindow(IntPtr Handle, string Title, uint ProcessId, string? ExePath, string? AppId, bool IsMinimized)
{
    public string GroupKey => AppId ?? $"pid:{ProcessId}";
}

/// <summary>Verfolgt laufende Programme und ob eines davon einen Bildschirm ganz bedeckt.</summary>
public sealed class WindowTracker : IDisposable
{
    private readonly Timer _timer;
    private int _busy;

    public IReadOnlyList<AppWindow> Windows { get; private set; } = [];
    /// <summary>Prozessnummer des vorderen Programms.</summary>
    public IntPtr Foreground { get; private set; }
    /// <summary>Flächen fremder Fenster auf normaler Ebene, in Punkten.</summary>
    public IReadOnlyList<(int ProcessId, PixelRect Bounds)> Surfaces { get; private set; } = [];

    /// <summary>Kommt aus einem Hintergrundthread.</summary>
    public event Action? Changed;
    public event Action<IntPtr>? ForegroundChanged;

    // shortcut: Abfrage jede Sekunde statt Meldungen von NSWorkspace, umstellen, wenn die Verzögerung im Dock stört.
    public WindowTracker() => _timer = new Timer(_ => Refresh(), null, 0, 1000);

    /// <summary>Liest sofort neu, zum Beispiel nach einem Start aus dem Dock.</summary>
    public void Poke() => _timer.Change(120, 1000);

    private void Refresh()
    {
        if (!ObjC.Available || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var (list, front) = ObjC.Pool(Running);
            var surfaces = ObjC.Pool(ReadSurfaces);
            var order = Windows.Select((w, i) => (w.Handle, i)).ToDictionary(p => p.Handle, p => p.i);
            var sorted = list.OrderBy(w => order.GetValueOrDefault(w.Handle, int.MaxValue)).ToList();
            var changed = !sorted.SequenceEqual(Windows) || !surfaces.SequenceEqual(Surfaces);
            (Windows, Surfaces) = (sorted, surfaces);
            var moved = front != Foreground;
            Foreground = front;
            if (moved) ForegroundChanged?.Invoke(front);
            if (changed || moved) Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("Programmliste", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private static (List<AppWindow>, IntPtr) Running()
    {
        var list = new List<AppWindow>();
        IntPtr front = 0;
        var workspace = ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace");
        foreach (var app in ObjC.Items(ObjC.Send(workspace, "runningApplications")))
        {
            var pid = ObjC.SendInt(app, "processIdentifier");
            if (ObjC.SendBool(app, "isActive")) front = pid;
            if (ObjC.Send(app, "activationPolicy") != 0 || pid <= 0 || pid == Environment.ProcessId) continue; // Nur Programme mit Dock-Symbol.
            var path = ObjC.Text(ObjC.Send(ObjC.Send(app, "bundleURL"), "path"));
            list.Add(new AppWindow(pid, ObjC.Text(ObjC.Send(app, "localizedName")) ?? "", (uint)pid, path, path, ObjC.SendBool(app, "isHidden")));
        }
        return (list, front);
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeTo);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern byte CGRectMakeWithDictionaryRepresentation(IntPtr dictionary, out CGRect rect);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] internal static extern void CFRelease(IntPtr value);

    private static List<(int, PixelRect)> ReadSurfaces()
    {
        var result = new List<(int, PixelRect)>();
        var windows = CGWindowListCopyWindowInfo(1 | 16 /* sichtbar, ohne Schreibtisch */, 0);
        if (windows == 0) return result;
        try
        {
            foreach (var window in ObjC.Items(windows))
            {
                var pid = ObjC.SendInt(ObjC.Value(window, "kCGWindowOwnerPID"), "intValue");
                if (pid == Environment.ProcessId || ObjC.SendInt(ObjC.Value(window, "kCGWindowLayer"), "intValue") != 0) continue;
                if (CGRectMakeWithDictionaryRepresentation(ObjC.Value(window, "kCGWindowBounds"), out var r) != 0) result.Add((pid, new PixelRect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height)));
            }
        }
        finally { CFRelease(windows); }
        return result;
    }

    /// <summary>Ist vom Schreibtisch dieses Bildschirms noch etwas zu sehen?</summary>
    public bool Covers(MonitorDevice monitor) =>
        Surfaces.Any(s => s.Bounds.X <= monitor.Free.X && s.Bounds.Y <= monitor.Free.Y && s.Bounds.Right >= monitor.Free.Right && s.Bounds.Bottom >= monitor.Free.Bottom);

    public void Dispose() => _timer.Dispose();
}

public static class WindowActions
{
    private static IntPtr App(IntPtr pid) => ObjC.Send(ObjC.Class("NSRunningApplication"), "runningApplicationWithProcessIdentifier:", pid);

    public static void Activate(IntPtr pid)
    {
        if (ObjC.Available) ObjC.Pool(() => { var app = App(pid); ObjC.Send(app, "unhide"); ObjC.Send(app, "activateWithOptions:", 3 /* alle Fenster, auch über das aktive Programm */); });
    }

    public static void Minimize(IntPtr pid) { if (ObjC.Available) ObjC.Pool(() => { ObjC.Send(App(pid), "hide"); }); }
    public static void Close(IntPtr pid) { if (ObjC.Available) ObjC.Pool(() => { ObjC.Send(App(pid), "terminate"); }); }

    /// <summary>Holt ein eigenes Fenster nach vorn, auch wenn gerade ein anderes Programm aktiv ist.</summary>
    public static bool ForceForeground(IntPtr window)
    {
        if (!ObjC.Available || window == 0) return false;
        ObjC.SendFlag(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "activateIgnoringOtherApps:", true);
        ObjC.Send(window, "makeKeyAndOrderFront:", 0);
        return true;
    }
}

/// <summary>Ebenen und Verhalten eigener Fenster.</summary>
public static class WindowLayer
{
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern int CGWindowLevelForKey(int key);

    private const int AllSpaces = 1, Stationary = 16, NoCycle = 64, NoFullScreen = 512;

    /// <summary>Über den Symbolen des Schreibtischs, unter allen Fenstern, auf jedem Space.</summary>
    public static void Desktop(IntPtr window) => Set(window, () => CGWindowLevelForKey(18 /* Schreibtischsymbole */) + 1, AllSpaces | Stationary | NoCycle | NoFullScreen);

    /// <summary>Zum Bearbeiten nach vorn, aber unter Leiste und Menüs.</summary>
    public static void Editing(IntPtr window) => Set(window, () => 3, AllSpaces | Stationary | NoCycle | NoFullScreen);

    /// <summary>Wie der Dock von macOS: über Fenstern, nicht über Vollbildprogrammen.</summary>
    public static void Bar(IntPtr window) => Set(window, () => CGWindowLevelForKey(7 /* Dock */) + 1, AllSpaces | Stationary | NoCycle);

    /// <summary>Menüs und Hinweise über der Leiste.</summary>
    public static void Popup(IntPtr window) => Set(window, () => CGWindowLevelForKey(9 /* Statusfenster */), AllSpaces | NoCycle);

    private static void Set(IntPtr window, Func<int> level, int behavior)
    {
        if (!ObjC.Available || window == 0) return;
        ObjC.Send(window, "setLevel:", level());
        ObjC.Send(window, "setCollectionBehavior:", behavior);
        ObjC.SendFlag(window, "setHidesOnDeactivate:", false);
        // Sonst verschwinden Desktop und Dock mit „Andere ausblenden“ und bei jedem Wechsel zurück zum Hintergrundprogramm.
        ObjC.SendFlag(window, "setCanHide:", false);
    }

    /// <summary>Klicks gehen durch das Fenster hindurch an das, was darunter liegt.</summary>
    public static void IgnoreMouse(IntPtr window, bool on) { if (ObjC.Available) ObjC.SendFlag(window, "setIgnoresMouseEvents:", on); }

    /// <summary>Mit Fenster in der Programmumschaltung oder nur als Hintergrundprogramm mit Symbol in der Menüleiste.</summary>
    public static void ShowInSwitcher(bool on)
    {
        if (!ObjC.Available) return;
        var app = ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication");
        if (ObjC.Send(app, "activationPolicy") == (on ? 0 : 1)) return;
        ObjC.Send(app, "setActivationPolicy:", on ? 0 : 1);
        if (on) ObjC.SendFlag(app, "activateIgnoringOtherApps:", true); // Sonst fehlt die Menüleiste, bis jemand das Programm wechselt.
    }
}

/// <summary>
/// Die wenigen Fensteraufrufe, die der gemeinsame Quelltext unter ihrem Windows-Namen benutzt. Rahmenfarben und Ecken bestimmt
/// macOS selbst, dort bleibt der Aufruf ohne Wirkung.
/// </summary>
public static class Native
{
    public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x40000;
    public static readonly IntPtr HWND_TOPMOST = -1, HWND_TOP = 0;

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern CGPoint CGEventGetLocation(IntPtr e);
    [StructLayout(LayoutKind.Sequential)] private struct CGPoint { public double X, Y; }

    [DllImport("/usr/lib/libproc.dylib")] private static extern int proc_pidpath(int pid, byte[] buffer, uint size);

    /// <summary>Programmdatei eines Prozesses oder null.</summary>
    public static string? ProcessPath(uint pid)
    {
        if (!ObjC.Available) return null;
        var buffer = new byte[4096];
        var length = proc_pidpath((int)pid, buffer, (uint)buffer.Length);
        return length > 0 ? System.Text.Encoding.UTF8.GetString(buffer, 0, length) : null;
    }

    public static int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size) => 0;

    /// <summary>Hinweise und Menüs liegen über der Leiste und fehlen in der Programmumschaltung.</summary>
    public static void AddExStyle(IntPtr window, int add, int remove = 0) => WindowLayer.Popup(window);

    /// <summary>Mausposition in Punkten über alle Bildschirme hinweg, wie sie macOS zählt.</summary>
    public static (double X, double Y)? Cursor()
    {
        if (!ObjC.Available) return null;
        var e = CGEventCreate(0);
        if (e == 0) return null;
        var p = CGEventGetLocation(e);
        WindowTracker.CFRelease(e);
        return (p.X, p.Y);
    }
}
