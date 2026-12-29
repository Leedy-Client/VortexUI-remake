using System.Runtime.InteropServices;

namespace VortexUI.Platform;

[StructLayout(LayoutKind.Sequential)]
public struct CGRect(double x, double y, double width, double height)
{
    public double X = x, Y = y, Width = width, Height = height;
}

/// <summary>
/// Direkter Weg zu den Klassen von macOS über die Objective-C-Laufzeit. Eine falsche Nachricht beendet das Programm sofort,
/// deshalb stehen alle Aufrufe hier und in den Dateien dieses Ordners, immer hinter <see cref="Available"/>.
/// </summary>
public static class ObjC
{
    private const string Lib = "/usr/lib/libobjc.A.dylib";

    /// <summary>Unter Windows läuft die Oberfläche nur für Tests, dort fehlt alles von macOS.</summary>
    public static bool Available { get; } = OperatingSystem.IsMacOS();

    [DllImport(Lib)] private static extern IntPtr objc_getClass(string name);
    [DllImport(Lib)] private static extern IntPtr sel_registerName(string name);
    [DllImport(Lib)] private static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(Lib)] private static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Msg(IntPtr self, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Msg(IntPtr self, IntPtr sel, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Msg(IntPtr self, IntPtr sel, IntPtr a, IntPtr b);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr Msg(IntPtr self, IntPtr sel, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern double MsgDouble(IntPtr self, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern int MsgInt(IntPtr self, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern byte MsgBool(IntPtr self, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern void MsgFrame(IntPtr self, IntPtr sel, CGRect frame, byte display);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern void MsgByte(IntPtr self, IntPtr sel, byte value);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr MsgUtf8(IntPtr self, IntPtr sel, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    private static readonly Dictionary<string, IntPtr> Selectors = [];
    private static IntPtr Sel(string name)
    {
        lock (Selectors) return Selectors.TryGetValue(name, out var s) ? s : Selectors[name] = sel_registerName(name);
    }

    /// <summary>
    /// Auf der ersten Speicherseite liegt nie ein Objekt. Dort landen die Ersatznummern von Fenstern, zu denen es kein NSWindow gibt:
    /// in den Tests ohne Fenstersystem und nach dem Schließen.
    /// </summary>
    private static bool Exists(IntPtr self) => (nuint)self >= 4096;

    public static IntPtr Class(string name) => objc_getClass(name);
    public static IntPtr Send(IntPtr self, string selector) => !Exists(self) ? 0 : Msg(self, Sel(selector));
    public static IntPtr Send(IntPtr self, string selector, IntPtr a) => !Exists(self) ? 0 : Msg(self, Sel(selector), a);
    public static IntPtr Send(IntPtr self, string selector, IntPtr a, IntPtr b) => !Exists(self) ? 0 : Msg(self, Sel(selector), a, b);
    public static IntPtr Send(IntPtr self, string selector, IntPtr a, IntPtr b, IntPtr c) => !Exists(self) ? 0 : Msg(self, Sel(selector), a, b, c);
    public static double SendDouble(IntPtr self, string selector) => !Exists(self) ? 0 : MsgDouble(self, Sel(selector));
    public static int SendInt(IntPtr self, string selector) => !Exists(self) ? 0 : MsgInt(self, Sel(selector));
    public static bool SendBool(IntPtr self, string selector) => Exists(self) && MsgBool(self, Sel(selector)) != 0;
    public static void SendFrame(IntPtr self, string selector, CGRect frame) { if (Exists(self)) MsgFrame(self, Sel(selector), frame, 1); }
    public static void SendFlag(IntPtr self, string selector, bool value) { if (Exists(self)) MsgByte(self, Sel(selector), value ? (byte)1 : (byte)0); }

    public static IntPtr String(string text) => MsgUtf8(Class("NSString"), Sel("stringWithUTF8String:"), text);
    public static string? Text(IntPtr nsString) => nsString == 0 ? null : Marshal.PtrToStringUTF8(Send(nsString, "UTF8String"));
    public static IntPtr FileUrl(string path) => Send(Class("NSURL"), "fileURLWithPath:", String(path));

    public static IEnumerable<IntPtr> Items(IntPtr nsArray)
    {
        var count = (int)Send(nsArray, "count");
        for (var i = 0; i < count; i++) yield return Send(nsArray, "objectAtIndex:", i);
    }

    /// <summary>Wert aus einem NSDictionary oder einem gleichwertigen CFDictionary.</summary>
    public static IntPtr Value(IntPtr dictionary, string key) => Send(dictionary, "objectForKey:", String(key));

    /// <summary>Räumt die Zwischenobjekte eines Aufrufs gleich wieder ab. Nötig auf Hintergrundthreads, dort macht es niemand sonst.</summary>
    public static T Pool<T>(Func<T> work)
    {
        var pool = objc_autoreleasePoolPush();
        try { return work(); }
        finally { objc_autoreleasePoolPop(pool); }
    }

    public static void Pool(Action work) => Pool(() => { work(); return 0; });

    /// <summary>Startet ein Hilfsprogramm von macOS und liefert seine Ausgabe. Null, wenn es fehlt, scheitert oder zu lange braucht.</summary>
    public static string? Run(string program, string[] arguments, int timeoutMs = 4000, CancellationToken token = default)
    {
        if (!Available) return null;
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(timeoutMs);
            using var kill = limit.Token.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } });
            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 && !limit.IsCancellationRequested ? text : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { VortexUI.Core.Log.Warn($"{program}: {ex.Message}"); return null; }
    }
}
