using System.Text.Json;

namespace VortexUI.Core;

/// <summary>
/// Merkt sich, ob VortexUI für die öffentlichen Nutzerzahlen mitzählen darf und an welchem Tag es sich zuletzt gemeldet hat.
/// Liegt getrennt von den Einstellungen, damit Zurücksetzen, Import und ältere Versionen die Antwort weder verlieren noch eine fremde mitbringen.
/// </summary>
public sealed class UsageState
{
    /// <summary>Null, solange nicht gefragt wurde. Nur true erlaubt eine Meldung.</summary>
    public bool? Allowed { get; set; }
    public DateOnly? LastReport { get; set; }

    /// <summary>Die Meldung für heute, oder null, wenn keine erlaubt oder keine mehr nötig ist. Mehr als diese fünf Angaben wird nie gesendet.</summary>
    public string? Report(DateOnly today, string version, string system)
    {
        // Ein Tag zurück ist eine Reise in eine andere Zeitzone. Weiter zurück ging die Uhr falsch, dann zählt wieder der heutige Tag.
        if (Allowed != true || LastReport is { } last && today.DayNumber - last.DayNumber is 0 or -1) return null;
        return JsonSerializer.Serialize(new { programm = "vortexui", version, system, neu = LastReport is null, monat = (LastReport?.Year, LastReport?.Month) != (today.Year, today.Month) });
    }

    /// <summary>
    /// Ziel der Meldung. Die Vorschau hat keines, damit Prüfungen die echten Zahlen nicht verändern.
    /// <paramref name="test"/> darf sie nur auf den eigenen Rechner umlenken, sonst könnte ein fremdes Programm sie abgreifen.
    /// </summary>
    public static Uri? Address(bool preview, string? test) => Uri.TryCreate(test, UriKind.Absolute, out var own) && own.IsLoopback ? own : preview ? null : new Uri("https://vortextools.de/api/ping");

    public static UsageState Load() => JsonStore.Load<UsageState>(VortexPaths.Usage);

    public void Save()
    {
        try
        {
            // Erst löschen: Weder die Sicherung von JsonStore noch eine volle Festplatte darf eine widerrufene Zustimmung zurückbringen.
            File.Delete(VortexPaths.Usage);
            JsonStore.Save(VortexPaths.Usage, this);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Antwort zu den Nutzerzahlen nicht gespeichert: " + ex.Message); }
    }
}
