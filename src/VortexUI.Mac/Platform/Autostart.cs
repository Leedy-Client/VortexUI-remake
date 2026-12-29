using System.Security;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Start beim Anmelden über einen Eintrag in "LaunchAgents", dem Ordner, den macOS dafür vorsieht. „Interactive“ hebt die Bremse für
/// Hintergrunddienste auf. „AbandonProcessGroup“ lässt das Skript weiterlaufen, das VortexUI beim Update austauscht.
/// </summary>
public static class Autostart
{
    public const string Argument = "--autostart";
    private const string Label = "io.github.leedy-client.vortexui";
    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents");
    private static string FileName => Path.Combine(Folder, Label + ".plist");

    private static string Content => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key><string>{Label}</string>
            <key>ProgramArguments</key><array><string>{SecurityElement.Escape(Environment.ProcessPath)}</string><string>{Argument}</string></array>
            <key>RunAtLoad</key><true/>
            <key>ProcessType</key><string>Interactive</string>
            <key>AbandonProcessGroup</key><true/>
        </dict>
        </plist>

        """;

    public static bool IsEnabled => ObjC.Available && File.Exists(FileName) && File.ReadAllText(FileName) == Content;

    public static void Set(bool enabled)
    {
        if (!ObjC.Available) return;
        if (enabled) { Directory.CreateDirectory(Folder); File.WriteAllText(FileName, Content); }
        else File.Delete(FileName);
        Log.Info(enabled ? "Start mit dem Mac eingeschaltet." : "Start mit dem Mac ausgeschaltet.");
    }
}
