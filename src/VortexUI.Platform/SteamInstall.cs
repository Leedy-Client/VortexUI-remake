using Microsoft.Win32;

namespace VortexUI.Platform;

/// <summary>Was Steam über sich selbst in der Registry hinterlegt.</summary>
public static class SteamInstall
{
    /// <summary>Für Prüfungen lässt sich ein anderer Schlüssel vorgeben, ohne Steam selbst zu verändern.</summary>
    private static readonly string UserKey = Environment.GetEnvironmentVariable("VORTEXUI_STEAMKEY") is { Length: > 0 } key ? key : @"Software\Valve\Steam";

    public static string? Root()
    {
        using var user = Registry.CurrentUser.OpenSubKey(UserKey);
        using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
        var path = user?.GetValue("SteamPath") as string ?? machine?.GetValue("InstallPath") as string;
        return path is not null && Directory.Exists(path) ? Path.GetFullPath(path) : null;
    }

    /// <summary>Kennung des laufenden Spiels, 0 = keines.</summary>
    public static uint RunningApp()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UserKey);
        return key?.GetValue("RunningAppID") is int value ? unchecked((uint)value) : 0;
    }

    /// <summary>Angemeldetes Konto oder null.</summary>
    public static string? ActiveAccount()
    {
        using var active = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
        return active?.GetValue("ActiveUser") is int a and not 0 ? unchecked((uint)a).ToString() : null;
    }

    /// <summary>Meldet aus einem Hintergrundthread, wenn sich das laufende Spiel ändern könnte.</summary>
    public static IDisposable? Watch(Action changed) => RegistryWatch.TryCreate(UserKey, changed);
}
