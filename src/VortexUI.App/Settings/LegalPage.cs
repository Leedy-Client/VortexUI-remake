namespace VortexUI.App;

public sealed partial class SettingsPages
{
    /// <summary>Urheber, Lizenz, mitgelieferte Software und die Bedingungen der Onlinedienste. Abschnitt 5 der GPLv3 verlangt Änderungsvermerk und Datum.</summary>
    private UIElement Legal()
    {
        var form = new Form().Title("Rechtliches");
        void Page(string label, string? hint, string address) => form.Button(label, hint, "Öffnen", () => Launcher.Open(address, label));
        void Document(string label, string hint, string file) => form.Button(label, hint, "Lesen", () => Launcher.Open(Path.Combine(AppFiles.Assets, "Legal", file), label));

        form.Group("Urheber und Lizenz");
        form.Info("VortexUI: Copyright © 2026 nomsko111-crypto\n" +
            "VortexUI-remake ist eine seit dem 28.12.2026 veränderte Fassung davon. Änderungen: Copyright © 2026 Leedy-Client\n" +
            "Es gibt keine Gewährleistung, soweit das Gesetz das zulässt (Abschnitte 15 bis 17 der Lizenz).");
        Document("GNU General Public License, Version 3", "Du darfst VortexUI-remake unter den Bedingungen dieser Lizenz weitergeben und verändern.", "LICENSE.txt");
        Page("Quelltext von VortexUI-remake", "github.com/Leedy-Client/VortexUI-remake", "https://github.com/Leedy-Client/VortexUI-remake");
        Page("Originalprojekt", "github.com/nomsko111-crypto/VortexUI", "https://github.com/nomsko111-crypto/VortexUI");

        form.Group("Mitgelieferte Software");
        Document(Os.Pick(".NET, WPF und WebView2 von Microsoft", ".NET, Avalonia, Skia, HarfBuzz, Inter und Fluent UI System Icons"), "Lizenztexte und Hinweise zu darin enthaltener Software Dritter", "THIRD-PARTY-NOTICES.txt");

        form.Group("Wetterdaten");
        Page("Open-Meteo.com", "Der kostenlose Zugang gilt nur für nicht kommerzielle Nutzung.", "https://open-meteo.com/");
        Page("Creative Commons BY 4.0", "Lizenz der Wetterdaten", "https://creativecommons.org/licenses/by/4.0/deed.de");

        if (!Os.IsMac)
        {
            form.Group("YouTube-Videos als Hintergrund");
            form.Info("Die Videos laufen über die YouTube API Services. Wer sie benutzt, stimmt den Nutzungsbedingungen von YouTube zu.");
            Page("Nutzungsbedingungen von YouTube", null, "https://www.youtube.com/t/terms");
            Page("Datenschutzerklärung von Google", null, "https://policies.google.com/privacy");
        }

        form.Group("Datenschutz");
        form.Button("Verbindungen ins Internet", "Welche Dienste VortexUI anspricht und wann", "Dienste", () => window.Navigate("services"));
        Page("Datenschutzerklärung von vortextools.de", "Gilt für die Nutzerzahlen, wenn du zugestimmt hast.", "https://vortextools.de/datenschutz");
        if (!Os.IsMac) form.Info("Website-Widgets und Internetvideos laufen in Microsoft WebView2. Darin ist Microsoft Defender SmartScreen eingeschaltet. Dieser Schutz sammelt Daten und überträgt sie an Microsoft. Welche Diagnosedaten WebView2 sendet, richtet sich nach den Windows-Einstellungen unter „Diagnose und Feedback“.");
        if (!Os.IsMac) Page("Datenschutzerklärung von Microsoft", null, "https://aka.ms/privacy");

        form.Group("Marken").Info("Windows, macOS, Discord, Steam, Spotify, YouTube und andere genannte Namen und Logos sind Marken ihrer Inhaber. VortexUI-remake gehört zu keinem dieser Unternehmen und wird von keinem unterstützt. Spielecover, Albumcover und Liedtexte gehören ihren Rechteinhabern.");
        return form.Root;
    }
}
