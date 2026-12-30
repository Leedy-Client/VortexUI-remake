using Microsoft.Win32;

namespace VortexUI.App;

public sealed partial class SettingsPages
{
    /// <summary>Datenquellen und Verhalten der Widgets, dazu alles, was ins Internet geht.</summary>
    private UIElement Services()
    {
        const SettingsSection none = SettingsSection.None;
        var form = new Form().Title("Dienste", "Woher Widgets ihre Inhalte bekommen und was dabei deinen " + Os.Machine + " verlässt.");

        form.Group("Timer");
        form.Choice("Alarmton", null, AlarmTones.All, () => S.Timers.Tone, v => { Set<string>(none, (s, t) => s.Timers.Tone = t)(v); host.Timers.Play(v); });
        form.Slider("Lautstärke", null, 0, 1, 0.05, () => S.Timers.Volume, Set<double>(none, (s, v) => s.Timers.Volume = v), Percent);
        form.Button("Probe hören", null, "Abspielen", () => host.Timers.Play(""));
        form.Group("Timer-Vorlagen");
        foreach (var preset in S.Timers.Presets.ToList())
        {
            var dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = ThemeService.Solid(ThemeService.Parse(preset.Color, host.Theme.Accent)) };
            form.Row(preset.Name, TimerItem.Format(preset.Seconds), Ui.Row(8, dot, Ui.Icon("\uE70F", () => EditPreset(preset), $"{preset.Name} bearbeiten", 13, 34), Ui.Icon("\uE74D", () =>
            {
                host.Settings.Update(none, s => s.Timers.Presets.Remove(preset));
                host.Timers.Update(() => { });
                window.Reload();
            }, $"{preset.Name} löschen", 13, 34)));
        }
        form.Button("Weitere Vorlage", null, "Hinzufügen", () =>
        {
            var preset = new TimerPreset { Name = "Neuer Timer", Seconds = 600, Color = S.Theme.Accent };
            host.Settings.Update(none, s => s.Timers.Presets.Add(preset));
            EditPreset(preset);
        });

        form.Group("Lyrics");
        form.Toggle("Online suchen", "Fragt lrclib.net nach Titel, Interpret, Album und Länge. Aus: nur eigene Dateien.", () => S.Lyrics.Online, v =>
        {
            if (v) { if (!host.Lyrics.AskForOnline()) window.Reload(); return; }
            host.Settings.Update(none, s => s.Lyrics.Online = false);
            host.Lyrics.Retry();
        });
        var folder = S.Lyrics.Folder.Length > 0 ? S.Lyrics.Folder : VortexPaths.Lyrics;
        form.Row("Ordner mit .lrc-Dateien", $"{folder}\nDateiname: „Interpret - Titel.lrc“", Ui.Row(8, Ui.Button("Öffnen", () => { Directory.CreateDirectory(folder); Launcher.Open(folder); }), Ui.Button("Ändern …", () =>
        {
            var dialog = new OpenFolderDialog { Title = "Ordner mit .lrc-Dateien" };
            if (dialog.ShowDialog(window) != true) return;
            host.Settings.Update(none, s => s.Lyrics.Folder = dialog.FolderName);
            host.Lyrics.Retry();
            window.Reload();
        })));

        SteamSection(form);
        form.Root.Children.Add(DiscordSection());

#if !MAC
        form.Group("Website-Widgets");
        form.Info(WebService.RuntimeVersion is { } version
            ? $"Webseiten laufen in Microsoft WebView2 ({version}) mit eigenem Profil: getrennt von deinem Browser, ohne Zugriff auf Kamera, Mikrofon, Standort oder VortexUI. Anmeldungen speichert die Engine lokal in diesem Profil, VortexUI liest sie nie aus."
            : "Die WebView2-Laufzeit von Microsoft fehlt auf diesem PC. Website-Widgets und Videos aus dem Internet funktionieren erst nach ihrer Installation.");
        var size = Ui.Text("", 13, "TextDimBrush");
        async void Measure() { var bytes = await Task.Run(host.Web.StoredBytes); size.Text = bytes == 0 ? "Nichts gespeichert" : $"{bytes / 1048576.0:0.0} MB"; }
        Measure();
        form.Row("Gespeicherte Webdaten", "Cookies, Anmeldungen und Cache", Ui.Row(12, size, Ui.Button("Löschen", async () =>
        {
            if (!VxDialog.Confirm("Webdaten löschen?", "Alle Anmeldungen in Website-Widgets gehen verloren, auch Cookies und der Cache. Dein normaler Browser ist nicht betroffen.", "Löschen", danger: true)) return;
            if (!await host.Web.ClearAsync()) VxDialog.Info("Nicht vollständig gelöscht", "Einige Dateien sind noch in Benutzung. Nach einem Neustart von VortexUI klappt es.");
            Measure();
        }, "DangerButton")));
#endif

        form.Group("Verbindungen ins Internet").Info(
            "Von selbst fragt VortexUI nur bei der Release-Quelle nach Updates, abschaltbar unter „Updates“. Alles andere kommt erst dazu, wenn du es einrichtest oder erlaubst:\n" +
            "•  Nutzerzahlen: vortextools.de, höchstens einmal am Tag, wenn du unter „Allgemein“ zugestimmt hast. Gesendet werden Programm, Version, " + Os.Name + " und ob es die erste Meldung überhaupt oder in diesem Monat ist\n" +
            "•  Wetter: open-meteo.com, sobald ein Ort gewählt ist\n" +
            "•  Lyrics: lrclib.net, wenn „Online suchen“ an ist\n" +
            Os.Pick("•  Website-Widgets und Videos: die Adressen, die du einträgst, und Microsoft für die Sicherheitsprüfung mit SmartScreen\n", "•  Webseiten-Symbole: die Adressen, die du als Verknüpfung einträgst\n") +
            "•  Discord: discord.com zum Anmelden und cdn.discordapp.com für Profilbilder, wenn du das Discord-Widget verbindest\n" +
            "Jeder dieser Dienste sieht dabei deine IP-Adresse. Ein Konto gibt es nicht.");
        return form.Root;
    }

    private bool _askedSteam;

    private void SteamSection(Form form)
    {
        form.Group("Steam");
        if (SteamInstall.Root() is null) { form.Info($"Steam ist auf diesem {Os.Machine} nicht installiert. Die Gaming-Widgets zeigen dann einen Hinweis."); return; }
        var data = host.Steam.Data;
        if (data is null && !_askedSteam)
        {
            _askedSteam = true;
            void Loaded() { host.Steam.Changed -= Loaded; window.Reload(); }
            host.Steam.Changed += Loaded;
            host.Steam.Refresh();
        }
        form.Row("Steam gefunden", data is null ? "Daten werden gelesen …" : $"{data.Games.Count} Spiele, {data.Games.Count(g => g.Installed)} davon installiert", Ui.Button("Neu einlesen", host.Steam.Refresh));
        if (data?.Accounts.Count > 1)
            form.Choice("Konto", "Wessen Spielzeiten die Widgets zeigen", [("", "Zuletzt angemeldetes"), .. data.Accounts.Select(a => (a.SteamId, a.PersonaName))], () => S.Steam.Account, host.Steam.SelectAccount);
        form.Info($"VortexUI liest nur Dateien, die Steam auf diesem {Os.Machine} ablegt: Spiele, Spielzeiten, Erfolge und Cover. Zugangsdaten werden weder abgefragt noch gelesen, und nichts davon verlässt deinen {Os.Machine}. Gezählt werden Spiele, die hier installiert sind oder schon gespielt wurden.");
    }

    /// <summary>Folgt dem Dienst, weil Verbinden und Trennen etwas dauern und auch über das Widget gehen.</summary>
    private StackPanel DiscordSection()
    {
        var discord = host.Discord;
        var panel = new StackPanel();
        void Build()
        {
            var form = new Form().Group("Discord");
            form.Root.Margin = new Thickness(0);
            if (discord.IsLinked)
                form.Button("Verbindung", discord.State == DiscordState.Connected && discord.MyName.Length > 0 ? $"Verbunden als {discord.MyName}" : discord.Error.Length > 0 ? discord.Error : "Eingerichtet, aktiv sobald das Widget auf dem Desktop liegt und Discord läuft", "Trennen", () =>
                {
                    if (VxDialog.Confirm("Verbindung zu Discord trennen?", "Der gespeicherte Zugang wird gelöscht und bei Discord ungültig gemacht. Dein laufender Anruf geht weiter.", "Trennen")) _ = discord.UnlinkAsync();
                });
            else if (discord.CanLink)
                form.Button("Verbindung", discord.Error.Length > 0 ? discord.Error : discord.State == DiscordState.Waiting ? "Bestätige die Anfrage im Discord-Fenster" : "Einmal in Discord zustimmen, dann zeigt das Widget deinen Anruf", "Mit Discord verbinden", () => _ = discord.LinkAsync());
            form.TextBox("Anwendungs-ID", DiscordService.HasBuiltInId ? "Leer lassen für die eingebaute. Eine eigene geht auch." : "Eine lange Zahl aus dem Discord Developer Portal. Sie ist öffentlich, kein Passwort.", () => S.Discord.ClientId, v =>
            {
                v = v.Trim();
                if (v == S.Discord.ClientId) return;
                if (v.Length > 0 && !DiscordPerson.IsId(v)) { VxDialog.Info("Das ist keine Anwendungs-ID", "Gemeint ist die Zahl mit 17 bis 20 Stellen, die im Developer Portal unter „Application ID“ steht. Das „Client Secret“ gehört nicht hierher und sollte niemand sehen."); Build(); return; }
                host.Settings.Update(SettingsSection.None, s => s.Discord.ClientId = v);
                discord.Restart();
            }, 230);
            form.Button("Eigene Anwendungs-ID anlegen", "Kostenlos, dauert etwa zwei Minuten", "Anleitung", () =>
            {
                if (VxDialog.ConfirmList("Eigene Anwendungs-ID", "Discord lässt nicht freigegebene Anwendungen nur für ihren Besitzer und bis zu 50 eingeladene Tester zu. Mit einer eigenen ID bist du selbst der Besitzer.",
                [
                    "1.  Im Developer Portal „New Application“ wählen, Name zum Beispiel „Mein Desktop“",
                    "2.  Links „OAuth2“ öffnen, bei „Redirects“ eintragen: http://127.0.0.1",
                    "3.  Dort auch „Public Client“ einschalten und speichern",
                    "4.  Die „Application ID“ kopieren und hier einfügen",
                ], "Developer Portal öffnen")) Launcher.Open("https://discord.com/developers/applications", "Discord Developer Portal");
            });
            form.Info("VortexUI spricht mit Discord nur über dessen offizielle lokale Schnittstelle. " + Os.Pick("Ohne Verbindung zeigt das Widget, ob Discord dein Mikrofon benutzt, und regelt die Lautstärke über Windows.", "Ohne Verbindung zeigt das Widget nur, ob Discord läuft.") + " Discord setzt Stummschaltungen zurück, die eine verbundene Anwendung gesetzt hat, sobald diese sich trennt.");
            panel.Children.Clear();
            panel.Children.Add(form.Root);
        }
        var shown = ("", "", DiscordState.NotRunning, false);
        void Follow() { var now = (discord.Error, discord.MyName, discord.State, discord.IsLinked); if (now == shown) return; shown = now; Build(); }
        panel.Loaded += (_, _) => { discord.Changed += Follow; Follow(); };
        panel.Unloaded += (_, _) => discord.Changed -= Follow;
        Build();
        return panel;
    }

    private void EditPreset(TimerPreset preset)
    {
        void Change(Action change) { host.Settings.Update(SettingsSection.None, _ => change()); host.Timers.Update(() => { }); }
        var form = new Form();
        form.TextBox("Name", null, () => preset.Name, v => Change(() => preset.Name = v.Trim().Length > 0 ? v.Trim() : "Timer"), 200);
        form.TextBox("Dauer", "Zum Beispiel 5, 1:30, 90s oder 1h 20m", () => TimerItem.Format(preset.Seconds), v => { if (TimerItem.TryParseDuration(v, out var s)) Change(() => preset.Seconds = (int)s); }, 130);
        form.Color("Farbe", null, () => preset.Color, v => Change(() => preset.Color = v));
        VxDialog.ShowForm("Timer-Vorlage", form.Root);
        window.Reload();
    }
}
