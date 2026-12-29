using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Blendet den Dock von macOS aus, solange die Leiste von VortexUI steht, und stellt danach den alten Zustand her.
/// Der Dock läuft weiter und fährt am Bildschirmrand wie gewohnt heraus.
/// </summary>
public static class SystemDock
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte Getter();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Setter(byte on);

    /// <summary>Liegt nur hier, solange VortexUI den Dock ausgeblendet hat. Nach einem Absturz räumt der nächste Start damit auf.</summary>
    private static string Marker => Path.Combine(VortexPaths.Data, "dock-ausgeblendet");

    // Dieselben Aufrufe benutzt die Seite „Dock“ der Systemeinstellungen. Sie sind nicht dokumentiert, deshalb die Prüfung.
    private static T? Call<T>(string name) where T : Delegate =>
        ObjC.Available && NativeLibrary.TryLoad("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", out var library) && NativeLibrary.TryGetExport(library, name, out var address)
            ? Marshal.GetDelegateForFunctionPointer<T>(address) : null;

    public static bool IsSupported { get; } = Call<Getter>("CoreDockGetAutoHideEnabled") is not null && Call<Setter>("CoreDockSetAutoHideEnabled") is not null;

    public static void Hide()
    {
        if (!IsSupported || Call<Getter>("CoreDockGetAutoHideEnabled")!() != 0) return; // Schon vom Benutzer ausgeblendet: nichts merken, nichts ändern.
        File.WriteAllText(Marker, "");
        Call<Setter>("CoreDockSetAutoHideEnabled")!(1);
    }

    public static void Restore()
    {
        if (!IsSupported || !File.Exists(Marker)) return;
        Call<Setter>("CoreDockSetAutoHideEnabled")!(0);
        File.Delete(Marker);
    }
}
