using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>Ursprünglicher Zustand eines fremden Fensters, bevor VortexUI es verändert hat.</summary>
public sealed class StyledWindow
{
    public long Handle { get; set; }
    public uint ProcessId { get; set; }
    public string Class { get; set; } = "";
    public int? Dark { get; set; }
    public int? Corners { get; set; }
    public int? Material { get; set; }
    /// <summary>Attribute, die wirklich verändert wurden. Nur diese werden zurückgesetzt.</summary>
    public HashSet<int> Touched { get; set; } = [];
    /// <summary>Das Kennzeichen für Durchsicht stammt von VortexUI und muss wieder weg.</summary>
    public bool AddedLayer { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IntPtr Hwnd => (IntPtr)Handle;
}

public sealed class AppearanceJournal
{
    public List<StyledWindow> Windows { get; set; } = [];
}

/// <summary>
/// Verändert fremde Fenster ausschließlich über dokumentierte Windows-Funktionen (DWM-Attribute und Fensterdurchsicht).
/// Kein Code im fremden Prozess, kein Eingriff in dessen Speicher oder Dateien. Alles lässt sich zurücknehmen,
/// auch vom Wächter nach einem Absturz: Deshalb steht hier nichts, was die Oberfläche braucht.
/// </summary>
public static class WindowStyler
{
    private const int Dark = 20, Corner = 33, Border = 34, Caption = 35, CaptionText = 36, Backdrop = 38, ExtendedBounds = 9;
    private const long Layered = 0x80000;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int needed);

    public static double Scale(IntPtr hwnd) => GetDpiForWindow(hwnd) is > 0 and var dpi ? dpi / 96.0 : 1;

    /// <summary>Sichtbare Kanten des Fensters ohne den unsichtbaren Anfasser, den Windows mitzählt.</summary>
    public static RECT VisibleBounds(IntPtr hwnd)
    {
        if (Native.DwmGetWindowAttribute(hwnd, ExtendedBounds, out RECT bounds, Marshal.SizeOf<RECT>()) == 0 && bounds.Right > bounds.Left) return bounds;
        Native.GetWindowRect(hwnd, out bounds);
        return bounds;
    }

    /// <summary>Liest nur, was Windows über das Fenster verrät. Es werden keine Nachrichten an das Programm geschickt.</summary>
    public static AppTraits Inspect(IntPtr hwnd, uint pid)
    {
        var ownTitle = false;
        var style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
        if ((style & 0xC00000 /* WS_CAPTION */) != 0xC00000) ownTitle = true;
        else if (!Native.IsIconic(hwnd) && Native.GetWindowRect(hwnd, out var frame) && GetClientRect(hwnd, out _))
        {
            var origin = new POINT();
            ClientToScreen(hwnd, ref origin);
            ownTitle = origin.Y - frame.Top < 20 * Scale(hwnd); // Eine echte Windows-Titelleiste ist gut 30 Punkte hoch.
        }
        var layered = (Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() & Layered) != 0;
        return new AppTraits(Native.ClassName(hwnd), ownTitle, !HasAccess(pid), layered);
    }

    /// <summary>Fenster mit höheren Rechten nimmt Windows von fremden Änderungen aus.</summary>
    public static bool HasAccess(uint pid)
    {
        if (IsElevated((uint)Environment.ProcessId) == true) return true;
        return IsElevated(pid) == false;
    }

    private static bool? IsElevated(uint pid)
    {
        var process = Native.OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == 0) return null;
        try
        {
            if (!OpenProcessToken(process, 8 /* TOKEN_QUERY */, out var token)) return null;
            try { return GetTokenInformation(token, 20 /* TokenElevation */, out var value, 4, out _) ? value != 0 : null; }
            finally { Native.CloseHandle(token); }
        }
        finally { Native.CloseHandle(process); }
    }

    public static StyledWindow Remember(IntPtr hwnd, uint pid)
    {
        int? Read(int attribute) => Native.DwmGetWindowAttribute(hwnd, attribute, out int value, 4) == 0 ? value : null;
        return new StyledWindow { Handle = hwnd, ProcessId = pid, Class = Native.ClassName(hwnd), Dark = Read(Dark), Corners = Read(Corner), Material = Read(Backdrop) };
    }

    /// <summary>Wie die Merkliste aussehen wird, wenn <paramref name="look"/> angewendet ist.</summary>
    public static StyledWindow Expect(StyledWindow window, NativeLook look)
    {
        var touched = new HashSet<int>(window.Touched);
        foreach (var (attribute, value) in new[] { (Border, look.Border), (Caption, look.Caption), (CaptionText, look.CaptionText), (Corner, look.Corners), (Backdrop, look.Material), (Dark, look.Dark) })
            if (value is not null) touched.Add(attribute);
        var layered = (Native.GetWindowLongPtr(window.Hwnd, Native.GWL_EXSTYLE).ToInt64() & Layered) != 0;
        return new StyledWindow { Handle = window.Handle, ProcessId = window.ProcessId, Class = window.Class, Dark = window.Dark, Corners = window.Corners, Material = window.Material, Touched = touched, AddedLayer = window.AddedLayer || look.Alpha is not null && !layered };
    }

    /// <summary>Wendet das Aussehen an und nimmt zurück, was nicht mehr gewünscht ist. Liefert, was Windows abgelehnt hat.</summary>
    public static List<AppFeature> Apply(StyledWindow window, NativeLook look)
    {
        var rejected = new List<AppFeature>();
        void Set(int attribute, int? value, int original, AppFeature feature)
        {
            if (value is null && !window.Touched.Contains(attribute)) return;
            var next = value ?? original;
            if (Native.DwmSetWindowAttribute(window.Hwnd, attribute, ref next, 4) != 0) { if (value is not null) rejected.Add(feature); return; }
            if (value is null) window.Touched.Remove(attribute); else window.Touched.Add(attribute);
        }
        // Rahmen- und Titelfarben kann man nur setzen, nicht auslesen. -1 stellt den Windows-Standard her.
        Set(Border, look.Border, -1, AppFeature.Border);
        Set(Caption, look.Caption, -1, AppFeature.Caption);
        Set(CaptionText, look.CaptionText, -1, AppFeature.Caption);
        Set(Corner, look.Corners, window.Corners ?? 0, AppFeature.Radius);
        Set(Backdrop, look.Material, window.Material ?? 0, AppFeature.Material);
        Set(Dark, look.Dark, window.Dark ?? 0, AppFeature.Shade);
        if (!SetOpacity(window, look.Alpha)) rejected.Add(AppFeature.Opacity);
        return rejected;
    }

    private static bool SetOpacity(StyledWindow window, byte? alpha)
    {
        var hwnd = window.Hwnd;
        var style = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        var layered = (style & Layered) != 0;
        if (alpha is { } value)
        {
            if (layered && !window.AddedLayer) return false; // Das Programm steuert seine Durchsicht selbst.
            if (!layered)
            {
                window.AddedLayer = true;
                Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(style | Layered));
                if ((Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() & Layered) == 0) { window.AddedLayer = false; return false; }
            }
            return SetLayeredWindowAttributes(hwnd, 0, value, 2 /* LWA_ALPHA */);
        }
        if (!window.AddedLayer) return true;
        if (layered)
        {
            SetLayeredWindowAttributes(hwnd, 0, 255, 2);
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(style & ~Layered));
            RedrawWindow(hwnd, 0, 0, 0x0485 /* INVALIDATE | ERASE | ALLCHILDREN | FRAME */);
        }
        window.AddedLayer = false;
        return true;
    }

    /// <summary>Gehört das Fenster noch demselben Programm? Windows vergibt Fensternummern irgendwann neu.</summary>
    public static bool IsSame(StyledWindow window)
    {
        if (!Native.IsWindow(window.Hwnd)) return false;
        Native.GetWindowThreadProcessId(window.Hwnd, out var pid);
        return pid == window.ProcessId && Native.ClassName(window.Hwnd) == window.Class;
    }

    /// <summary>Stellt das Original wieder her. Falsch, wenn das Programm gerade nicht reagiert und es später noch einmal versucht werden muss.</summary>
    public static bool Restore(StyledWindow window)
    {
        if (!IsSame(window)) return true;
        if (Native.IsHungAppWindow(window.Hwnd)) return false;
        Apply(window, NativeLook.Unchanged);
        return !window.AddedLayer && window.Touched.Count == 0;
    }

    public static void SaveJournal(IEnumerable<StyledWindow> windows)
    {
        try { JsonStore.Save(VortexPaths.Appearance, new AppearanceJournal { Windows = [.. windows] }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("App-Designs: Merkliste nicht gespeichert", ex); }
    }

    /// <summary>Nimmt nach einem Absturz zurück, was noch in der Merkliste steht. Wird von Wächter und Programmstart benutzt.</summary>
    public static int RestoreFromJournal()
    {
        if (!File.Exists(VortexPaths.Appearance)) return 0;
        var journal = JsonStore.Load<AppearanceJournal>(VortexPaths.Appearance);
        if (journal.Windows is not { Count: > 0 }) return 0;
        var left = journal.Windows.Where(w => !Restore(w)).ToList();
        if (left.Count > 0) { Thread.Sleep(600); left = [.. left.Where(w => !Restore(w))]; }
        SaveJournal(left);
        var done = journal.Windows.Count - left.Count;
        Log.Info($"App-Designs: {done} Fenster zurückgesetzt{(left.Count > 0 ? $", {left.Count} reagieren nicht" : "")}.");
        return done;
    }
}
