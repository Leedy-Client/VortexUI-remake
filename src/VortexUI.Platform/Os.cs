namespace VortexUI.Platform;

/// <summary>Wörter, die auf dem Mac anders heißen. Gegenstück: VortexUI.Mac/Platform/Shell.cs.</summary>
public static class Os
{
    public const string Name = "Windows", Machine = "PC", Files = "Explorer", TaskManager = "Task-Manager", Search = "Windows-Suche", Control = "Strg", Bar = "Taskleiste";

    public static bool IsMac => false;
    public static string Pick(string windows, string mac) => windows;
}
