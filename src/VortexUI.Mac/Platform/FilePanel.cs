namespace VortexUI.Platform;

/// <summary>Die Auswahlfenster von macOS für Dateien und Ordner. Sie warten, bis jemand gewählt hat.</summary>
public static class FilePanel
{
    /// <summary>In den Tests wählt niemand etwas aus, dort gilt jede Auswahl als abgebrochen.</summary>
    internal static bool Unattended { get; set; }

    public static string[] Open(string title, string[] extensions, bool folders, bool several, bool resolveAliases, string folder)
    {
        if (!ObjC.Available || Unattended) return [];
        return ObjC.Pool<string[]>(() =>
        {
            var panel = ObjC.Send(ObjC.Class("NSOpenPanel"), "openPanel");
            ObjC.SendFlag(panel, "setCanChooseFiles:", !folders);
            ObjC.SendFlag(panel, "setCanChooseDirectories:", folders);
            ObjC.SendFlag(panel, "setCanCreateDirectories:", folders);
            ObjC.SendFlag(panel, "setAllowsMultipleSelection:", several);
            ObjC.SendFlag(panel, "setResolvesAliases:", resolveAliases);
            return Run(panel, title, extensions, folder) ? [.. ObjC.Items(ObjC.Send(panel, "URLs")).Select(Path).OfType<string>()] : [];
        });
    }

    public static string? Save(string title, string name, string[] extensions, string folder)
    {
        if (!ObjC.Available || Unattended) return null;
        return ObjC.Pool(() =>
        {
            var panel = ObjC.Send(ObjC.Class("NSSavePanel"), "savePanel");
            ObjC.Send(panel, "setNameFieldStringValue:", ObjC.String(System.IO.Path.GetFileName(name)));
            return Run(panel, title, extensions, folder) ? Path(ObjC.Send(panel, "URL")) : null;
        });
    }

    private static string? Path(IntPtr url) => ObjC.Text(ObjC.Send(url, "path"));

    private static bool Run(IntPtr panel, string title, string[] extensions, string folder)
    {
        ObjC.Send(panel, "setMessage:", ObjC.String(title)); // Eine Titelzeile zeigen diese Fenster seit macOS 11 nicht mehr.
        if (extensions.Length > 0)
        {
            var types = ObjC.Send(ObjC.Class("NSMutableArray"), "array");
            foreach (var type in extensions) ObjC.Send(types, "addObject:", ObjC.String(type));
            ObjC.Send(panel, "setAllowedFileTypes:", types);
        }
        if (Directory.Exists(folder)) ObjC.Send(panel, "setDirectoryURL:", ObjC.FileUrl(folder));
        ObjC.SendFlag(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "activateIgnoringOtherApps:", true);
        return ObjC.Send(panel, "runModal") == 1;
    }
}
