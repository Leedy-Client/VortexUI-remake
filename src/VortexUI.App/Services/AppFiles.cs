using System.Reflection;

namespace VortexUI.App;

/// <summary>
/// VortexUI gibt es als Ordner und als einzelne EXE. In der einzelnen EXE stecken Hintergründe, Player-Seite und Wächter mit drin.
/// Was Windows oder WebView2 als echte Datei brauchen, legt diese Klasse beim ersten Zugriff im lokalen Datenordner ab.
/// </summary>
public static class AppFiles
{
    private static readonly Lazy<string> LazyAssets = new(PrepareAssets);

    /// <summary>Ordner mit den Unterordnern Wallpapers, Web, Icons und Legal.</summary>
    public static string Assets => LazyAssets.Value;

    private static readonly List<string> Embedded = [.. Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith("Assets/", StringComparison.Ordinal))];

    /// <summary>Steckt alles in einer einzigen EXE? Dann zählen Dateien daneben nicht, sie können von einer älteren Ausgabe übrig sein.</summary>
    public static bool IsSingleFile => Embedded.Count > 0;

    /// <summary>Symbol für Titelleiste und Taskleiste.</summary>
    public static ImageSource WindowIcon => System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/vortex.ico"));

    private static string PrepareAssets()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "Assets");
        var assembly = Assembly.GetExecutingAssembly();
        if (!IsSingleFile) return beside;
        foreach (var name in Embedded)
        {
            try
            {
                using var source = assembly.GetManifestResourceStream(name)!;
                var data = new byte[source.Length];
                source.ReadExactly(data);
                var target = Path.Combine(VortexPaths.Program, name.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(target) && new FileInfo(target).Length == data.Length && File.ReadAllBytes(target).AsSpan().SequenceEqual(data)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target + ".neu", data);
                File.Move(target + ".neu", target, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Programmdatei " + name, ex); }
        }
        return Path.Combine(VortexPaths.Program, "Assets");
    }

    /// <summary>
    /// Pfad des Wächterprogramms. Im Ordner liegt es neben VortexUI.exe. Bei der einzelnen EXE ist es dieselbe Datei unter eigenem Namen:
    /// Nur so bleibt der Wächter am Leben, wenn jemand alle Prozesse mit dem Namen VortexUI beendet.
    /// </summary>
    public static string PrepareGuard()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "VortexGuard.exe");
        if (!IsSingleFile && File.Exists(beside)) return beside;
        var own = new FileInfo(Environment.ProcessPath!);
        var root = Path.Combine(VortexPaths.Program, "waechter");
        var folder = Path.Combine(root, $"{own.Length:x}-{own.LastWriteTimeUtc.Ticks:x}");
        var target = Path.Combine(folder, "VortexGuard.exe");
        if (!File.Exists(target) || new FileInfo(target).Length != own.Length)
        {
            Directory.CreateDirectory(folder);
            // Erst vollständig kopieren, dann umbenennen. Eine halbe Kopie darf nie als Wächter gelten.
            File.Copy(own.FullName, target + ".neu", overwrite: true);
            File.Move(target + ".neu", target, overwrite: true);
            // Wächter früherer Versionen aufräumen. Läuft davon noch einer, bleibt er bis zum nächsten Mal liegen.
            foreach (var old in Directory.GetDirectories(root).Where(d => !d.Equals(folder, StringComparison.OrdinalIgnoreCase)))
                try { Directory.Delete(old, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return target;
    }
}
