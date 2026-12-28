using System.Xml.Linq;

namespace VortexUI.Core;

/// <summary>
/// Beschreibung einer Windows-Aufgabe, die beim Anmelden sofort startet. Einträge unter "Run" lässt Windows absichtlich warten,
/// bis der Explorer zur Ruhe gekommen ist. Bis dahin sähe man die normale Taskleiste.
/// </summary>
public static class LogonTask
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <param name="user">SID des Benutzers. Die Aufgabe gilt nur für ihn und braucht deshalb keine Administratorrechte.</param>
    public static string Xml(string exe, string arguments, string user, string description) => new XElement(Ns + "Task", new XAttribute("version", "1.2"),
        new XElement(Ns + "RegistrationInfo", new XElement(Ns + "Author", "VortexUI"), new XElement(Ns + "Description", description)),
        new XElement(Ns + "Triggers", new XElement(Ns + "LogonTrigger", new XElement(Ns + "Enabled", true), new XElement(Ns + "UserId", user))),
        new XElement(Ns + "Principals", new XElement(Ns + "Principal", new XAttribute("id", "Author"),
            new XElement(Ns + "UserId", user), new XElement(Ns + "LogonType", "InteractiveToken"), new XElement(Ns + "RunLevel", "LeastPrivilege"))),
        new XElement(Ns + "Settings",
            new XElement(Ns + "MultipleInstancesPolicy", "Parallel"), // Doppelte Starts fängt VortexUI selbst ab.
            new XElement(Ns + "DisallowStartIfOnBatteries", false),
            new XElement(Ns + "StopIfGoingOnBatteries", false),
            new XElement(Ns + "AllowHardTerminate", false),
            new XElement(Ns + "ExecutionTimeLimit", "PT0S"), // Sonst würde Windows VortexUI nach drei Tagen beenden.
            new XElement(Ns + "Priority", 4)),               // Normal. Die Vorgabe 7 liefe mit gedrosselter Festplatte.
        new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
            new XElement(Ns + "Exec", new XElement(Ns + "Command", exe), new XElement(Ns + "Arguments", arguments), new XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(exe))))).ToString();
}
