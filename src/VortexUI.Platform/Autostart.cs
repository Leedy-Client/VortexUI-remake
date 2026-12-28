using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Start beim Anmelden. Zuerst über die Windows-Aufgabenplanung, weil sie ohne Wartezeit startet. Lässt Windows das nicht zu,
/// zum Beispiel auf einem verwalteten PC, dient der gewöhnliche Autostart-Eintrag als Ersatz. Es gibt immer höchstens eines von beiden.
/// </summary>
public static class Autostart
{
    public const string Argument = "--autostart";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "VortexUI";

    /// <summary>Aufgaben liegen für alle Benutzer im selben Ordner, daher der Name dahinter.</summary>
    private static string TaskName => $"VortexUI Autostart ({Environment.UserName})";

    /// <summary>EXE, die beim Anmelden startet, gleich an welchem Ort sie liegt.</summary>
    public static string? Target => LogonTasks.Target(TaskName) ?? RunTarget;

    public static bool IsEnabled => Target is { } target && target.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);

    private static string? RunTarget
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(ValueName) is not string { Length: > 2 } value || value[0] != '"' || value.IndexOf('"', 1) is not (> 1 and var end)) return null;
            // In den Windows-Einstellungen unter "Autostart" abgeschaltet: Der Eintrag bleibt stehen, startet aber nichts.
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return approved?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1 ? null : value[1..end];
        }
    }

    public static void Set(bool enabled)
    {
        var task = false;
        if (enabled)
        {
            try
            {
                LogonTasks.Register(TaskName, Environment.ProcessPath!, Argument, "Startet VortexUI beim Anmelden. Ein- und ausschalten: VortexUI, Einstellungen, Start.");
                task = true;
            }
            catch (Exception ex) { Log.Warn("Aufgabe zum Anmelden nicht möglich, der Autostart-Eintrag wird benutzt: " + ex.Message); }
        }
        if (!task) LogonTasks.Delete(TaskName);
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && !task) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {Argument}");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
        Log.Info(!enabled ? "Start mit dem PC ausgeschaltet." : task ? "Start mit dem PC eingeschaltet (Aufgabe)." : "Start mit dem PC eingeschaltet (Autostart-Eintrag).");
    }
}

/// <summary>Zugriff auf die Windows-Aufgabenplanung über ihre offizielle Schnittstelle.</summary>
public static class LogonTasks
{
    private const int CreateOrUpdate = 6, InteractiveToken = 3;

    private static dynamic Root()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    public static void Register(string name, string exe, string arguments, string description)
    {
        using var user = WindowsIdentity.GetCurrent();
        Root().RegisterTask(name, LogonTask.Xml(exe, arguments, user.User!.Value, description), CreateOrUpdate, null, null, InteractiveToken, null);
    }

    /// <summary>EXE der Aufgabe, oder null, wenn es sie nicht gibt oder sie abgeschaltet ist.</summary>
    public static string? Target(string name)
    {
        try
        {
            var task = Root().GetTask(name);
            return (bool)task.Enabled ? ((string)task.Definition.Actions.Item(1).Path).Trim('"') : null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException) { Log.Warn("Aufgabenplanung nicht lesbar: " + ex.Message); return null; }
    }

    public static void Delete(string name)
    {
        try { Root().DeleteTask(name, 0); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
    }
}
