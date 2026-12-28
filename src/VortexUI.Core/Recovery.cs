namespace VortexUI.Core;

/// <summary>
/// Hält fest, was VortexUI an Windows verändert hat. Liegt auf der Platte, damit der Wächter
/// (oder der nächste Start) auch nach einem harten Absturz den Ausgangszustand kennt.
/// </summary>
public sealed class SessionState
{
    public bool Active { get; set; }
    public int AppPid { get; set; }
    public uint OriginalTaskbarState { get; set; }
    public DateTime StartedUtc { get; set; }

    public static SessionState Load() => JsonStore.Load<SessionState>(VortexPaths.Session);

    /// <summary>
    /// Markiert den Beginn der Übernahme. Steht noch eine nicht aufgeräumte Sitzung in der Datei, gilt deren
    /// Originalzustand weiter. Sonst würde der von VortexUI gesetzte Zustand als "original" gespeichert.
    /// </summary>
    public static SessionState Begin(int pid, uint currentTaskbarState)
    {
        var previous = Load();
        var state = new SessionState
        {
            Active = true,
            AppPid = pid,
            OriginalTaskbarState = previous.Active ? previous.OriginalTaskbarState : currentTaskbarState,
            StartedUtc = DateTime.UtcNow,
        };
        JsonStore.Save(VortexPaths.Session, state);
        return state;
    }

    public static void End()
    {
        var state = Load();
        if (!state.Active) return;
        state.Active = false;
        JsonStore.Save(VortexPaths.Session, state);
    }
}

public sealed class CrashHistory
{
    public List<DateTime> CrashesUtc { get; set; } = [];

    public static bool ShouldForceSafeMode(IEnumerable<DateTime> crashesUtc, DateTime nowUtc) =>
        crashesUtc.Count(c => nowUtc - c < TimeSpan.FromMinutes(10) && c <= nowUtc) >= 2;

    public static bool ShouldForceSafeMode() =>
        ShouldForceSafeMode(JsonStore.Load<CrashHistory>(VortexPaths.Crashes).CrashesUtc ?? [], DateTime.UtcNow);

    public static void Record()
    {
        var history = JsonStore.Load<CrashHistory>(VortexPaths.Crashes);
        history.CrashesUtc ??= [];
        history.CrashesUtc.Add(DateTime.UtcNow);
        if (history.CrashesUtc.Count > 20) history.CrashesUtc.RemoveRange(0, history.CrashesUtc.Count - 20);
        JsonStore.Save(VortexPaths.Crashes, history);
    }

    public static void Clear() => JsonStore.Save(VortexPaths.Crashes, new CrashHistory());
}

/// <summary>
/// Namen der Signale zwischen VortexUI und dem Wächterprozess. Mit eigenem Datenordner (VORTEXUI_DATA) bekommen sie
/// einen Zusatz, damit eine Testinstanz neben der normalen laufen kann und sie nie versehentlich beendet.
/// </summary>
public static class Ipc
{
    private static readonly string Suffix = MakeSuffix();

    public static readonly string InstanceMutex = @"Local\VortexUI.Instance" + Suffix;
    public static readonly string ShowEvent = @"Local\VortexUI.Show" + Suffix;
    public static readonly string ActivateEvent = @"Local\VortexUI.Activate" + Suffix;
    public static readonly string ExitEvent = @"Local\VortexUI.Exit" + Suffix;
    /// <summary>Meldet dem Update-Helfer, dass die neue Version läuft.</summary>
    public static readonly string HealthyEvent = @"Local\VortexUI.Healthy" + Suffix;
    public static string HeartbeatEvent(int pid) => $@"Local\VortexUI.Heartbeat.{pid}";

    /// <summary>Prozessname der App. Downloads heißen „VortexUI-0.7.0.exe“, Browser hängen „ (1)“ an.</summary>
    public static bool IsApp(string processName) => System.Text.RegularExpressions.Regex.IsMatch(processName, @"^VortexUI(-remake)?(-\d+(\.\d+)*)?( ?\(\d+\))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static string MakeSuffix()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VORTEXUI_DATA"))) return "";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(VortexPaths.Data.ToLowerInvariant()));
        return "." + Convert.ToHexString(hash, 0, 5);
    }
}
