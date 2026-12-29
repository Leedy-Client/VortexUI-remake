using Microsoft.Win32;

namespace VortexUI.App;

public sealed partial class SettingsPages
{
    private void ChangeUpdates(Action<UpdateSettings> change) => host.Settings.Update(SettingsSection.General, s => change(s.Updates));

    /// <summary>Kopf der Seite: laufende Version, Stand der Suche und, falls vorhanden, das Update selbst. Baut sich bei jeder Änderung neu auf.</summary>
    private Border UpdateCard()
    {
        var updates = host.Updates;
        var card = Ui.Card(null, 20);
        card.Margin = new Thickness(0, 18, 0, 0);
        ProgressLine? line = null;
        TextBlock? percent = null;
        void Build()
        {
            (line, percent) = (null, null);
            var state = updates.State;
            var offered = updates.IsOffered;
            var status = updates.Phase switch
            {
                UpdatePhase.Checking => "Es wird nach Updates gesucht …",
                UpdatePhase.Downloading => $"Version {updates.Available!.Version} wird geladen …",
                UpdatePhase.Installing => "VortexUI startet gleich neu …",
                _ when updates.Error.Length > 0 => updates.Error,
                UpdatePhase.Ready => $"Version {updates.Available!.Version} ist geladen und geprüft." + (S.Updates.AskBeforeInstall ? "" : $" Installiert wird sie von selbst, sobald du fünf Minuten nicht am {Os.Machine} bist."),
                _ when updates.Source.Length == 0 => "Noch keine Release-Quelle eingestellt. Ohne sie kann VortexUI keine neuen Versionen finden.",
                _ when offered => $"Version {updates.Available!.Version} ist verfügbar." + (updates.DownloadText.Length > 0 ? $" Download: {updates.DownloadText}." : ""),
                _ when updates.Available is { } skipped => $"Version {skipped.Version} ist verfügbar, wird aber übersprungen.",
                _ when state.LastCheckUtc == default => "Noch nicht gesucht.",
                _ => "VortexUI ist auf dem neuesten Stand.",
            };
            var checkedAt = state.LastCheckUtc == default ? "" : $"Zuletzt geprüft: {state.LastCheckUtc.ToLocalTime().ToString("d. MMMM, HH:mm", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} Uhr";
            var text = Ui.Text(status, 13, "TextDimBrush");
            (text.TextWrapping, text.TextTrimming, text.Margin) = (TextWrapping.Wrap, TextTrimming.None, new Thickness(0, 3, 0, 0));
            var search = Ui.Button("Nach Updates suchen", async () => { await updates.CheckAsync(); }, offered ? "CardButton" : "AccentButton");
            search.IsEnabled = updates.Phase is UpdatePhase.Idle or UpdatePhase.Ready && updates.Source.Length > 0;
            search.VerticalAlignment = VerticalAlignment.Center;
            var head = Ui.Columns((Ui.Auto, Ui.Logo(52).With(l => l.Margin = new Thickness(0, 0, 18, 0))),
                (Ui.Star, Ui.Column(0, Ui.Text($"VortexUI {UpdateService.Current}", 20, weight: FontWeights.SemiBold), text, Ui.Text(checkedAt.Length > 0 ? $"{updates.KindName} · {checkedAt}" : updates.KindName, 11.5, "TextFaintBrush").With(t => t.Margin = new Thickness(0, 3, 0, 0))).With(p => p.VerticalAlignment = VerticalAlignment.Center)),
                (Ui.Auto, search.With(b => b.Margin = new Thickness(16, 0, 0, 0))));
            var root = Ui.Column(0, head);
            if (updates.Phase == UpdatePhase.Downloading)
            {
                line = new ProgressLine { Value = updates.Progress, Margin = new Thickness(0, 0, 14, 0) };
                percent = Ui.Text(Percent(), 12, "TextDimBrush").With(t => (t.VerticalAlignment, t.Margin, t.MinWidth) = (VerticalAlignment.Center, new Thickness(0, 0, 14, 0), 34));
                root.Children.Add(Ui.Columns((Ui.Star, line), (Ui.Auto, percent), (Ui.Auto, Ui.Button("Abbrechen", updates.CancelDownload))).With(g => g.Margin = new Thickness(0, 16, 0, 0)));
            }
            if (updates.Available is { } release && offered)
            {
                root.Children.Add(Ui.Divider(16));
                root.Children.Add(ReleaseNotes.Full(release));
                var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                void Add(string name, Action click, string style = "CardButton") => row.Children.Add(Ui.Button(name, click, style).With(b => b.Margin = new Thickness(0, 6, 8, 0)));
                if (updates.HasPackage && updates.Phase is UpdatePhase.Idle or UpdatePhase.Ready) Add(updates.Phase == UpdatePhase.Ready ? "Neu starten und installieren" : "Jetzt aktualisieren", async () => { await updates.UpdateNowAsync(); }, "AccentButton");
                else if (Os.IsMac) Add("Download-Seite öffnen", async () => { await updates.UpdateNowAsync(); }, "AccentButton");
                if (updates.Phase is UpdatePhase.Idle or UpdatePhase.Ready) Add("Dieses Update überspringen", () => updates.Skip(release.Version));
                if (updates.Newer.Count > 1) Add($"Alle Änderungen seit {UpdateService.Current}", () => updates.ShowChanges(updates.Newer));
                root.Children.Add(row);
                if (!updates.HasPackage)
                {
                    var note = Ui.Text(updates.Kind == InstallKind.Folder
                        ? Os.Pick("Diese Ausgabe besteht aus einem Ordner mit mehreren Dateien und lässt sich nicht selbst austauschen. Lade die neue Version aus der Release-Quelle und ersetze den Ordner.", "Lade die neue Fassung, beende VortexUI und ziehe sie in den Ordner „Programme“. Deine Einstellungen bleiben erhalten.")
                        : "Für diese Art der Installation liegt in der Release-Quelle keine Datei.", 12.5, "TextDimBrush");
                    (note.TextWrapping, note.TextTrimming, note.Margin) = (TextWrapping.Wrap, TextTrimming.None, new Thickness(0, 12, 0, 0));
                    root.Children.Add(note);
                }
            }
            card.Child = root;
        }
        string Percent() => $"{updates.Progress * 100:0} %";
        void OnProgress() { if (line is not null && percent is not null) (line.Value, percent.Text) = (updates.Progress, Percent()); }
        card.Loaded += (_, _) => { updates.Changed += Build; updates.ProgressChanged += OnProgress; Build(); };
        card.Unloaded += (_, _) => { updates.Changed -= Build; updates.ProgressChanged -= OnProgress; };
        Build();
        return card;
    }

    private void ChooseSource()
    {
        var updates = host.Updates;
        var choice = VxDialog.Choose("Release-Quelle", $"Woher soll VortexUI neue Versionen beziehen? Möglich ist eine https-Adresse, zum Beispiel ein öffentlicher Release-Bereich, oder ein Ordner auf diesem {Os.Machine} oder im Netzwerk.\n\nInstalliert wird in jedem Fall nur, was mit dem VortexUI-Schlüssel signiert ist.",
            ("Zurücksetzen", "CardButton"), ("Ordner", "CardButton"), ("Adresse", "AccentButton"));
        string? source = null;
        if (choice == 0) source = "";
        else if (choice == 1)
        {
            var dialog = new OpenFolderDialog { Title = "Ordner mit der Release-Liste auswählen" };
            if (dialog.ShowDialog(window) == true) source = dialog.FolderName;
        }
        else if (choice == 2) source = VxDialog.Prompt("Adresse der Release-Quelle", $"Dort müssen {ReleaseFeed.FileName} und {ReleaseFeed.SignatureName} liegen.", UpdatePolicy.IsFolder(updates.State.Source) ? "https://" : updates.State.Source is { Length: > 0 } own ? own : "https://");
        if (source is null) return;
        if (!updates.SetSource(source)) { VxDialog.Info("Adresse nicht möglich", "Erlaubt sind Adressen mit https:// und Ordner. Unverschlüsselte Verbindungen und Adressen mit Zugangsdaten werden abgelehnt."); return; }
        window.Reload();
        if (updates.Source.Length > 0) _ = updates.CheckAsync();
    }

    /// <summary>Übersprungene und gescheiterte Versionen. Folgt auch Änderungen, die über den Hinweis unten rechts gemacht werden.</summary>
    private StackPanel HiddenUpdates()
    {
        var updates = host.Updates;
        var panel = new StackPanel();
        void Build()
        {
            var hidden = updates.State.Skipped.Concat(updates.State.Failed).Distinct().Where(v => Version.TryParse(v, out _)).OrderByDescending(Version.Parse).ToList();
            var form = new Form().Group("Übersprungene Updates");
            form.Root.Margin = new Thickness(0);
            if (hidden.Count == 0) form.Info("Kein Update wird übersprungen.");
            foreach (var version in hidden)
                form.Button("Version " + version, updates.State.Failed.Contains(version) ? "Ließ sich nicht installieren und wird deshalb nicht mehr von selbst angeboten" : "Wird nicht mehr angeboten", "Wieder anzeigen", () => updates.Unskip(version));
            panel.Children.Clear();
            panel.Children.Add(form.Root);
        }
        panel.Loaded += (_, _) => { updates.Changed += Build; Build(); };
        panel.Unloaded += (_, _) => updates.Changed -= Build;
        Build();
        return panel;
    }

    private UIElement Updates()
    {
        var updates = host.Updates;
        var german = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var form = new Form().Title("Updates", "Neue Versionen finden, prüfen und sicher installieren");
        form.Root.Children.Add(UpdateCard());

        form.Group("Automatik");
        form.Toggle("Automatisch nach Updates suchen", "Läuft im Hintergrund. Übertragen wird dabei nur der Abruf der Release-Liste.", () => S.Updates.AutoCheck, v => ChangeUpdates(u => u.AutoCheck = v));
        const int live = -1;
        form.Choice("Prüfintervall", "Laufend: Neue Versionen kommen bei allen fast gleichzeitig an", [(live, "Laufend, alle 10 Minuten"), ((int)UpdateInterval.EveryStart, "Bei jedem Start"), ((int)UpdateInterval.SixHours, "Alle 6 Stunden"), ((int)UpdateInterval.Daily, "Täglich"), ((int)UpdateInterval.Weekly, "Wöchentlich")],
            () => S.Updates.Live ? live : (int)S.Updates.Interval, v => ChangeUpdates(u => { u.Live = v == live; if (!u.Live) u.Interval = (UpdateInterval)v; }));
        form.Toggle("Benachrichtigungen", "Hinweis unten rechts, sobald es etwas Neues gibt. Während Spielen und Vollbildvideos wartet er.", () => S.Updates.Notify, v => ChangeUpdates(u => u.Notify = v));
        if (updates.Kind != InstallKind.Folder)
        {
        form.Toggle("Updates automatisch herunterladen", "Nur laden und prüfen, nicht installieren. In getakteten Netzen pausiert das.", () => S.Updates.AutoDownload, v => ChangeUpdates(u => u.AutoDownload = v));
        form.Toggle("Vor der Installation nachfragen", $"Aus: Geladene Updates werden ohne Rückfrage installiert, sobald du fünf Minuten nicht am {Os.Machine} bist, oder beim nächsten Start", () => S.Updates.AskBeforeInstall, v =>
        {
            if (v) ChangeUpdates(u => u.AskBeforeInstall = true); else host.Updates.AgreeToAutomatic();
            window.Reload();
        });
        }

        form.Root.Children.Add(HiddenUpdates());

        form.Group("Release-Quelle");
        form.Button("Quelle", updates.Source.Length == 0 ? "Keine eingestellt" : updates.UsesOfficialSource ? "Eingebaute Quelle: " + updates.Source : updates.Source, "Ändern …", ChooseSource);
        form.Row("Prüfschlüssel", "Jede Release-Liste muss mit dem passenden geheimen Schlüssel signiert sein", Ui.Text(UpdateService.KeyFingerprint, 12.5, "TextDimBrush"));

        form.Group("Wiederherstellung");
        if (UpdateService.PreviousVersion is { } previous) form.Button("Vorherige Version", $"VortexUI {previous} ist noch vorhanden", $"Zu {previous} zurückkehren", () => updates.ReturnToPrevious(previous));
        form.Button("Wiederherstellungspunkt", $"Sichert Einstellungen, Layouts, eigene Widgets und Symbole. Die letzten {RestorePoint.Keep} bleiben erhalten.", "Jetzt anlegen", () =>
        {
            host.Settings.Flush();
            try { RestorePoint.Create(UpdateService.Current.ToString(), "Von dir angelegt"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { VxDialog.Info("Sicherung nicht möglich", ex.Message); }
            window.Reload();
        });
        foreach (var point in RestorePoint.List())
            form.Button(point.CreatedUtc.ToLocalTime().ToString("dddd, d. MMMM yyyy, HH:mm", german) + " Uhr", $"{point.Reason} · Version {point.Version}", "Wiederherstellen", () => updates.RestoreConfiguration(point));

        var original = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VortexUI");
        var shared = original.Equals(VortexPaths.Data, StringComparison.OrdinalIgnoreCase);
        form.Group("Import");
        form.Button(Os.Pick("Daten der Originalversion", "Daten von einem Windows-PC"), Os.IsMac ? "Übernimmt Einstellungen, Layouts, Timer, eigene Widgets, Symbole und Liedtexte aus einer Kopie des Ordners %APPDATA%\\VortexUI" : shared
            ? "Auf diesem PC schon übernommen, beide Versionen benutzen denselben Ordner. Von einem anderen PC oder aus einer Kopie kannst du hier importieren."
            : "Übernimmt Einstellungen, Layouts, Timer, eigene Widgets, Symbole, Liedtexte und den Discord-Zugang", "Ordner wählen …", () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Os.Pick("Datenordner der Originalversion auswählen", "Ordner „VortexUI“ vom Windows-PC auswählen") };
            if (!shared && Directory.Exists(original)) dialog.InitialDirectory = original;
            if (dialog.ShowDialog(window) == true) updates.ImportConfiguration(dialog.FolderName);
        });

        form.Group("Versionsverlauf");
        form.Custom(Ui.Column(20, [.. ReleaseNotes.History.Where(r => r.Number <= UpdateService.Current).Select(ReleaseNotes.Full)]), 18);
        return form.Root;
    }
}
