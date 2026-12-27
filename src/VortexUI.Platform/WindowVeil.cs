using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Macht ein fremdes Fenster für die Dauer einer Bewegung durchsichtig, während sein Livebild fliegt.
/// Das Fenster bleibt dabei ein normales Fenster: Es behält Fokus, Tastatur und Maus.
/// Drei Netze sorgen dafür, dass nie eines unsichtbar bleibt: ein Zeitlimit je Fenster, ein Aufräumen beim Beenden
/// und eine Eigenschaft am Fenster selbst, an der Wächter und nächster Start es nach einem Absturz erkennen. Lässt sie sich nicht setzen, bleibt das Fenster sichtbar.
/// </summary>
public static class WindowVeil
{
    private const long Layered = 0x80000;
    private const uint ByAlpha = 2, ByColor = 1;
    /// <summary>Fenstereigenschaft. Sie gehört Windows und überlebt deshalb VortexUI. Ihr Wert ist die ursprüngliche Deckkraft plus eins.</summary>
    private const string Mark = "VortexUI.Verborgen";
    private const int LimitMs = 2500;

    private sealed class Entry(byte own, Timer timer, bool cloak = false) { public byte Own { get; } = own; public Timer Timer { get; } = timer; public bool Cloak { get; } = cloak; }
    private static readonly ConcurrentDictionary<IntPtr, Entry> Hidden = new();
    /// <summary>Fenster, deren Kennzeichen gerade nebenher entfernt wird. Es stammt von hier, nicht vom Programm.</summary>
    private static readonly ConcurrentDictionary<IntPtr, byte> Clearing = new();

    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint key, out byte alpha, out uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetPropW(IntPtr hwnd, string name, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetPropW(IntPtr hwnd, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RemovePropW(IntPtr hwnd, string name);

    public static bool IsVeiled(IntPtr hwnd) => Hidden.ContainsKey(hwnd);

    private static bool IsOwn(IntPtr hwnd) { Native.GetWindowThreadProcessId(hwnd, out var pid); return pid == Environment.ProcessId; }

    /// <summary>
    /// WPF nimmt seinen Fenstern das Kennzeichen für Durchsicht sofort wieder weg. Fremde WPF-Programme behalten deshalb beim Öffnen die Animation von Windows.
    /// Eigene Fenster darf VortexUI stattdessen über DWM verdecken.
    /// </summary>
    public static bool CanHide(IntPtr hwnd) => IsOwn(hwnd) || !Native.ClassName(hwnd).StartsWith("HwndWrapper[", StringComparison.Ordinal);

    private static bool Cloak(IntPtr hwnd, bool on) { var value = on ? 1 : 0; return Native.DwmSetWindowAttribute(hwnd, 13 /* CLOAK */, ref value, 4) == 0; }

    private static bool IsLayered(IntPtr hwnd) => (Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() & Layered) != 0;

    /// <summary>Antwortet das Programm gerade zügig? Sonst würde jede Änderung an seinem Fenster warten müssen.</summary>
    public static bool Responds(IntPtr hwnd, uint timeoutMs) => Native.SendMessageTimeout(hwnd, 0 /* WM_NULL */, 0, 0, 2 /* ABORTIFHUNG */, timeoutMs, out _) != 0;

    /// <summary>Deckkraft, mit der das Fenster normalerweise erscheint. Null: Das Programm steuert seine Durchsicht selbst, solche Fenster bleiben unberührt.</summary>
    public static byte? OwnOpacity(IntPtr hwnd)
    {
        if (!IsLayered(hwnd)) return 255;
        if (!GetLayeredWindowAttributes(hwnd, out _, out var alpha, out var flags) || (flags & ByColor) != 0) return null;
        return (flags & ByAlpha) != 0 ? alpha : (byte)255;
    }

    public static bool Hide(IntPtr hwnd)
    {
        if (Hidden.ContainsKey(hwnd)) return true;
        if (IsOwn(hwnd))
        {
            var cloaked = new Entry(0, new Timer(_ => Reveal(hwnd), null, LimitMs, Timeout.Infinite), true);
            if (!Hidden.TryAdd(hwnd, cloaked)) { cloaked.Timer.Dispose(); return true; }
            if (Cloak(hwnd, true)) return true;
            Reveal(hwnd);
            return false;
        }
        if (!CanHide(hwnd)) return false;
        var layered = IsLayered(hwnd);
        byte own = 0;
        if (layered && !Clearing.ContainsKey(hwnd))
        {
            if (OwnOpacity(hwnd) is not { } alpha) return false;
            own = Math.Max(alpha, (byte)1);
        }
        else if (!Responds(hwnd, 45)) return false;
        layered = IsLayered(hwnd);

        // Erst merken, dann ändern: Bleibt das Programm genau jetzt hängen, macht das Zeitlimit das Fenster von einem anderen Thread aus wieder sichtbar.
        var entry = new Entry(own, new Timer(_ => { Log.Warn("Fensterbewegung: Zeitlimit, Fenster wird gezeigt."); Reveal(hwnd); }, null, LimitMs, Timeout.Infinite));
        if (!Hidden.TryAdd(hwnd, entry)) { entry.Timer.Dispose(); return true; }
        if (!SetPropW(hwnd, Mark, own + 1) || GetPropW(hwnd, Mark) != own + 1) { Hidden.TryRemove(hwnd, out _); entry.Timer.Dispose(); return false; }
        if (!layered) Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() | Layered));
        if (SetLayeredWindowAttributes(hwnd, 0, 1, ByAlpha)) return true;
        Reveal(hwnd);
        return false;
    }

    /// <summary>Blendet das echte Fenster unter seinem gelandeten Bild ein.</summary>
    public static void Fade(IntPtr hwnd, double share)
    {
        if (!Hidden.TryGetValue(hwnd, out var entry)) return;
        if (entry.Cloak) { Cloak(hwnd, false); return; }
        var full = entry.Own == 0 ? 255 : entry.Own;
        SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Clamp(full * share, 1, 255), ByAlpha);
    }

    /// <summary>Zeigt das Fenster sofort. Die Deckkraft ändert Windows allein, nur das Entfernen des Kennzeichens braucht das Programm und läuft deshalb nebenher.</summary>
    public static Task Reveal(IntPtr hwnd)
    {
        if (!Hidden.TryRemove(hwnd, out var entry)) return Task.CompletedTask;
        entry.Timer.Dispose();
        if (entry.Cloak) { Cloak(hwnd, false); return Task.CompletedTask; }
        SetLayeredWindowAttributes(hwnd, 0, entry.Own == 0 ? (byte)255 : entry.Own, ByAlpha);
        RemovePropW(hwnd, Mark);
        if (entry.Own != 0) return Task.CompletedTask;
        Clearing[hwnd] = 1;
        return Task.Run(() => { if (!Hidden.ContainsKey(hwnd)) Restore(hwnd, 0); Clearing.TryRemove(hwnd, out _); });
    }

    /// <summary>Beim Beenden. Wartet kurz, damit kein Kennzeichen zurückbleibt.</summary>
    public static void RevealAll() => Task.WaitAll([.. Hidden.Keys.Select(Reveal)], 1500);

    private static void Restore(IntPtr hwnd, byte own)
    {
        SetLayeredWindowAttributes(hwnd, 0, own == 0 ? (byte)255 : own, ByAlpha);
        RemovePropW(hwnd, Mark);
        if (own == 0) Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() & ~Layered));
    }

    /// <summary>Findet Fenster, die ein abgestürztes VortexUI unsichtbar hinterlassen hat, und zeigt sie wieder. Für Wächter und Programmstart.</summary>
    public static int RevealStrays()
    {
        var strays = new List<(IntPtr Hwnd, byte Own)>();
        Native.EnumWindows((hwnd, data) =>
        {
            if (!Hidden.ContainsKey(hwnd) && GetPropW(hwnd, Mark) is > 0 and <= 256 and var own) strays.Add((hwnd, (byte)(own - 1)));
            return true;
        }, 0);
        // Erst alle zeigen, dann aufräumen: Ein hängendes Programm soll die anderen nicht aufhalten.
        foreach (var (hwnd, own) in strays) SetLayeredWindowAttributes(hwnd, 0, own == 0 ? (byte)255 : own, ByAlpha);
        foreach (var (hwnd, own) in strays) if (!Native.IsHungAppWindow(hwnd)) Restore(hwnd, own);
        if (strays.Count > 0) Log.Warn($"Fensterbewegung: {strays.Count} unsichtbare Fenster nach einem Absturz wieder gezeigt.");
        return strays.Count;
    }
}
