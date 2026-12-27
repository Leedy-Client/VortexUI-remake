namespace VortexUI.Core;

/// <summary>
/// Erkennt, dass ein Fenster zu einer Verknüpfung gehört, obwohl ein anderer Prozess es zeigt.
/// Beispiele: Discord startet über Update.exe, Steam zeigt sein Fenster mit steamwebhelper.exe.
/// </summary>
public static class AppFamily
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static bool Belongs(string? shortcutTarget, string appName, string? windowExe)
    {
        if (shortcutTarget is null || windowExe is null) return false;
        if (shortcutTarget.Equals(windowExe, StringComparison.OrdinalIgnoreCase)) return true;
        var folder = Path.GetDirectoryName(shortcutTarget);
        // Gemeinsame Ordner wie System32 sagen nichts über Zusammengehörigkeit aus.
        if (string.IsNullOrEmpty(folder) || Path.GetDirectoryName(folder) is null || Windows.Length > 0 && folder.StartsWith(Windows, StringComparison.OrdinalIgnoreCase)) return false;
        if (!windowExe.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        if (windowExe.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase)) return false; // Spiele sind eigene Programme.

        var target = Path.GetFileNameWithoutExtension(shortcutTarget);
        var exe = Path.GetFileNameWithoutExtension(windowExe);
        if (target.Equals("Update", StringComparison.OrdinalIgnoreCase)) return exe.Equals(appName.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) || exe.Equals(appName, StringComparison.OrdinalIgnoreCase);
        return target.Length >= 4 && exe.StartsWith(target, StringComparison.OrdinalIgnoreCase);
    }
}
