namespace VortexUI.Platform;

/// <summary>Liest Text aus der Zwischenablage. Was Passwortverwaltungen nach nspasteboard.org als vertraulich kennzeichnen, bleibt außen vor.</summary>
public static class ClipboardReader
{
    private static readonly string[] Private = ["org.nspasteboard.ConcealedType", "org.nspasteboard.TransientType", "com.agilebits.onepassword"];
    private static IntPtr Board => ObjC.Send(ObjC.Class("NSPasteboard"), "generalPasteboard");

    /// <summary>Zählt bei jeder Änderung weiter.</summary>
    public static long Version => ObjC.Available ? ObjC.Send(Board, "changeCount") : 0;

    public static string? Text() => !ObjC.Available ? "Beispieltext aus der Zwischenablage" : ObjC.Pool(() =>
        ObjC.Items(ObjC.Send(Board, "types")).Any(t => Private.Contains(ObjC.Text(t))) ? null : ObjC.Text(ObjC.Send(Board, "stringForType:", ObjC.String("public.utf8-plain-text"))));
}
