using System.Diagnostics;

namespace VortexUI.App;

/// <summary>Seiten, die es nur unter Windows gibt oder dort anders aussehen. Gegenstück: VortexUI.Mac/App/SystemPages.cs.</summary>
public sealed partial class SettingsPages
{
    /// <summary>Seiten der Navigation. Ohne Id ist es eine Zwischenüberschrift.</summary>
    public static readonly (string Id, string Glyph, string Name)[] Entries =
    [
        ("home", "\uE80F", "Start"), ("general", "\uE713", "Allgemein"),
        ("", "", "Desktop"), ("desktop", "\uE8A9", "Desktop"), ("background", "\uE91B", "Hintergrund"), ("widgets", "\uECA5", "Widgets"), ("builder", "\uE70F", "Eigene Widgets"),
        ("", "", "Leiste und Menü"), ("taskbar", "\uE90E", "Taskleiste"), ("branding", "\uE771", "Startsymbol"), ("taskmotion", "\uE7C9", "Hover-Animationen"), ("startmenu", "\uE71D", "Startmenü"),
        ("", "", "Aussehen"), ("theme", "\uE790", "Design"), ("glass", "\uEB42", "Glas"), ("animations", "\uE945", "Animationen"), ("windowmotion", "\uE8A7", "Fensteranimationen"), ("apps", "\uECAA", "App-Designs"),
        ("", "", "System"), ("services", "\uE774", "Dienste"), ("hotkeys", "\uE765", "Tastenkombinationen"), ("monitors", "\uE7F4", "Monitore"), ("integration", "\uE770", "Systemintegration"), ("recovery", "\uEA18", "Wiederherstellung"), ("updates", "\uE895", "Updates"), ("legal", "\uE8A5", "Rechtliches"),
    ];

    public UIElement Create(string page) => page switch
    {
        "general" => General(), "background" => Background(), "desktop" => Desktop(), "glass" => Glass(), "taskbar" => Taskbar(), "branding" => Branding(), "taskmotion" => TaskbarMotionPage(), "windowmotion" => WindowMotionPage(), "startmenu" => StartMenu(), "widgets" => Widgets(), "builder" => Builder(), "services" => Services(), "theme" => Theme(),
        "animations" => Animations(), "hotkeys" => Hotkeys(), "monitors" => MonitorPage(), "integration" => Integration(), "recovery" => Recovery(), "updates" => Updates(), "legal" => Legal(), "apps" => AppDesigns(), _ => Home(),
    };

    // ---------------------------------------------------------------- Start

    private UIElement Home()
    {
        var form = new Form();
        var active = host.IsActive;
        form.Title(active ? "VortexUI ist aktiv" : "VortexUI ist ausgeschaltet", active
            ? "Taskleiste, Startmenü und Desktop werden gerade von VortexUI gestellt."
            : "VortexUI legt einen eigenen Desktop über Windows und blendet die Windows-Taskleiste aus. Der Explorer läuft im Hintergrund weiter, ein Wächter stellt bei Problemen alles wieder her.");
        var button = active
            ? Ui.Button("Zu Windows zurückkehren", host.Deactivate, "CardButton")
            : Ui.Button(Ui.Row(10, Ui.Glyph("\uE768", 14), Ui.Text("VortexUI aktivieren", 14, weight: FontWeights.SemiBold)), () => { if (host.Activate()) window.Close(); }, "AccentButton");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 18, 0, 4);
        form.Root.Children.Add(button);

        Startup(form.Group("Start"));

        form.Group("Tastenkombinationen");
        form.Row("Windows-Taste", "Öffnet das VortexUI-Startmenü. Kombinationen wie Win+E oder Win+V bleiben wie gewohnt.", KeyCap("Win"));
        form.Row("Notfall: sofort zurück zu Windows", "Funktioniert auch, wenn VortexUI nicht mehr reagiert.", KeyCap(Display(S.Hotkeys.Emergency)));
        form.Row("Desktop bearbeiten", "Widgets verschieben, skalieren, hinzufügen. Auch per Rechtsklick auf den Desktop.", KeyCap(Display(S.Hotkeys.EditMode)));
        form.Row("Desktop anzeigen", null, KeyCap("Win+D"));
        return form.Root;
    }

    /// <summary>Steht auf den Seiten "Start" und "Allgemein".</summary>
    private void Startup(Form form)
    {
        form.Toggle("Mit dem PC starten", "Desktop, Taskleiste und Startmenü von VortexUI erscheinen direkt nach der Anmeldung.", () => Autostart.IsEnabled, v =>
        {
            try { Autostart.Set(v); }
            catch (Exception ex)
            {
                Log.Error("Start mit dem PC", ex);
                VxDialog.Info("Nicht möglich", "Windows hat die Änderung abgelehnt.\n\n" + ex.Message);
            }
            window.Reload();
        });
        if (!Autostart.IsEnabled && Autostart.Target is { } other && File.Exists(other)) form.Info($"Beim Anmelden startet zurzeit ein anderes VortexUI:\n{other}\nEinschalten nimmt stattdessen dieses hier.");
        form.Toggle("Beim Öffnen sofort aktivieren", "Gilt, wenn du VortexUI selbst öffnest. Aus: Es zeigt sich nur dieses Fenster, Windows bleibt unverändert", () => S.General.ActivateOnStart, Set<bool>(SettingsSection.General, (s, v) => s.General.ActivateOnStart = v));
    }

    // ---------------------------------------------------------------- Taskleiste

    private UIElement Taskbar()
    {
        const SettingsSection section = SettingsSection.Taskbar;
        var form = new Form().Title("Taskleiste");
        var dock = S.Taskbar.Kind == BarKind.Dock;
        form.Group("Art");
        form.Segments("Leiste", dock ? "Symbole wachsen unter der Maus in einer Welle" : "Programme, Infobereich und Uhr in einer Leiste", [(BarKind.Taskbar, "Taskleiste"), (BarKind.Dock, "Dock")], () => S.Taskbar.Kind, v =>
        {
            // Das Dock hat keinen Platz für Uhr und Infobereich, die obere Leiste übernimmt sie.
            host.Settings.Update(section, s => { s.Taskbar.Kind = v; if (v == BarKind.Dock) s.Taskbar.TopBar = true; });
            window.Reload();
        });
        form.Toggle("Obere Leiste", "Menüs, Infobereich und Uhr. Macht Fenstern Platz und kommt zurück, wenn die Maus oben am Rand stehen bleibt", () => S.Taskbar.TopBar, v => { host.Settings.Update(section, s => s.Taskbar.TopBar = v); window.Reload(); });
        if (dock && !S.Taskbar.TopBar) form.Info("Ohne die obere Leiste sind Uhr und Infobereich beim Dock nicht zu sehen.");

        form.Group("Position und Größe");
        List<(DockEdge, string)> edges = [(DockEdge.Bottom, "Unten"), (DockEdge.Top, "Oben"), (DockEdge.Left, "Links"), (DockEdge.Right, "Rechts")];
        if (!dock) edges.Add((DockEdge.Free, "Frei"));
        form.Segments("Position", S.Taskbar.Edge == DockEdge.Free ? "An einer freien Stelle anfassen und ziehen" : null, [.. edges], () => S.Taskbar.Edge, v => { host.Settings.Update(section, s => s.Taskbar.Edge = v); window.Reload(); });
        if (S.Taskbar.Edge == DockEdge.Free) form.Toggle("Senkrecht", null, () => S.Taskbar.FreeVertical, Set<bool>(section, (s, v) => s.Taskbar.FreeVertical = v));
        form.Slider("Höhe", null, 36, 96, 2, () => S.Taskbar.Size, Set<double>(section, (s, v) => s.Taskbar.Size = v), Pixels);
        form.Slider("Abstand zum Rand", "0 lässt die Leiste bündig abschließen, mehr lässt sie schweben", 0, 40, 1, () => S.Taskbar.Margin, Set<double>(section, (s, v) => s.Taskbar.Margin = v), Pixels);
        if (!dock)
        {
            form.Toggle("Nur so breit wie nötig", "Kompakt statt über die volle Breite", () => S.Taskbar.FitToContent, Set<bool>(section, (s, v) => s.Taskbar.FitToContent = v));
            form.Segments("Ausrichtung der Symbole", null, [(BarAlignment.Start, "Am Anfang"), (BarAlignment.Center, "Zentriert")], () => S.Taskbar.Alignment, Set<BarAlignment>(section, (s, v) => s.Taskbar.Alignment = v));
        }

        form.Group("Aussehen");
        form.Segments("Design", null, [(BarStyle.Glass, "Glas"), (BarStyle.Neon, "Neon"), (BarStyle.Solid, "Einfarbig"), (BarStyle.Minimal, "Minimal")], () => S.Taskbar.Style, Set<BarStyle>(section, (s, v) => s.Taskbar.Style = v));
        form.Slider("Deckkraft", "Niedriger ist durchsichtiger", 0, 1, 0.02, () => S.Taskbar.Opacity, Set<double>(section, (s, v) => s.Taskbar.Opacity = v), Percent);
        if (!dock)
        {
            form.Slider("Symbolgröße", null, 0.35, 0.8, 0.01, () => S.Taskbar.IconScale, Set<double>(section, (s, v) => s.Taskbar.IconScale = v), Percent);
            form.Toggle("Beschriftungen", "Zeigt Fenstertitel neben den Symbolen (waagerechte Leiste)", () => S.Taskbar.ShowLabels, Set<bool>(section, (s, v) => s.Taskbar.ShowLabels = v));
            form.Button("Hover-Animationen", Hover.Enabled ? $"Stil: {HoverCharacter.NameOf(Hover.Style)}" : "Ausgeschaltet", "Bewegung einstellen", () => window.Navigate("taskmotion"));
        }
        form.Button("Startsymbol", $"Aktuell: {host.Brand.Name(S.Taskbar.Brand)}", "Symbol anpassen", () => window.Navigate("branding"));
        if (dock) DockOptions(form);

        form.Group("Verhalten");
        form.Toggle("Automatisch ausblenden", "Erscheint, sobald die Maus den Bildschirmrand berührt", () => S.Taskbar.AutoHide, Set<bool>(section, (s, v) => s.Taskbar.AutoHide = v));
        form.Toggle("Platz freihalten", "Maximierte Fenster enden vor der Leiste", () => S.Taskbar.ReserveSpace, Set<bool>(section, (s, v) => s.Taskbar.ReserveSpace = v));
        if (!dock) form.Toggle("Fenstervorschau", "Live-Bild beim Überfahren eines Symbols", () => S.Taskbar.ShowPreviews, Set<bool>(section, (s, v) => s.Taskbar.ShowPreviews = v));

        if (dock && !S.Taskbar.TopBar) return form.Root;
        form.Group(S.Taskbar.TopBar ? "Rechts in der oberen Leiste" : "Rechter Bereich");
        form.Toggle("Symbole anderer Programme", "Infobereich, z. B. Discord oder Steam", () => S.Taskbar.ShowTray, Set<bool>(section, (s, v) => s.Taskbar.ShowTray = v));
        form.Toggle("Netzwerk", null, () => S.Taskbar.ShowNetwork, Set<bool>(section, (s, v) => s.Taskbar.ShowNetwork = v));
        form.Toggle("Lautstärke", null, () => S.Taskbar.ShowVolume, Set<bool>(section, (s, v) => s.Taskbar.ShowVolume = v));
        form.Toggle("Akku", BatteryState.Read().Present ? null : "Dieser PC hat keinen Akku, das Symbol bleibt deshalb aus", () => S.Taskbar.ShowBattery, Set<bool>(section, (s, v) => s.Taskbar.ShowBattery = v));
        form.Toggle("Uhrzeit und Datum", null, () => S.Taskbar.ShowClock, Set<bool>(section, (s, v) => s.Taskbar.ShowClock = v));
        form.Toggle("Sekunden", null, () => S.Taskbar.ShowSeconds, Set<bool>(section, (s, v) => s.Taskbar.ShowSeconds = v));
        form.Toggle("Benachrichtigungen", "Öffnet das Windows-Benachrichtigungscenter", () => S.Taskbar.ShowNotifications, Set<bool>(section, (s, v) => s.Taskbar.ShowNotifications = v));
        return form.Root;
    }

    // ---------------------------------------------------------------- Tastenkombinationen

    private UIElement Hotkeys()
    {
        const SettingsSection section = SettingsSection.Hotkeys;
        var form = new Form().Title("Tastenkombinationen", "Zum Ändern anklicken und neue Kombination drücken. Entf löscht die Belegung, Esc bricht ab.");
        form.Group("Notfall");
        string? Unique(string candidate, string self)
        {
            var h = S.Hotkeys;
            var others = new List<string> { h.Emergency, h.EditMode, h.NextLayout, h.NextWallpaper, h.OpenSettings };
            others.Remove(self);
            return others.Contains(candidate) ? "Diese Kombination ist schon belegt." : null;
        }
        form.HotkeyBox("Sofort zurück zu Windows", "Wird zusätzlich vom Wächterprozess überwacht. Kann nicht gelöscht werden.", () => S.Hotkeys.Emergency, Set<string>(section, (s, v) => s.Hotkeys.Emergency = v), c => Unique(c, S.Hotkeys.Emergency), optional: false);
        form.Group("Windows-Taste");
        form.Toggle("Windows-Taste öffnet VortexUI-Menü", "Aus: Es erscheint das originale Startmenü", () => S.Hotkeys.WinKeyOpensMenu, Set<bool>(section, (s, v) => s.Hotkeys.WinKeyOpensMenu = v));
        form.Toggle("Win+D zeigt den VortexUI-Desktop", null, () => S.Hotkeys.WinDShowsDesktop, Set<bool>(section, (s, v) => s.Hotkeys.WinDShowsDesktop = v));
        form.Toggle("Win+1 bis Win+9 für angeheftete Programme", null, () => S.Hotkeys.WinDigitsLaunchPins, Set<bool>(section, (s, v) => s.Hotkeys.WinDigitsLaunchPins = v));
        form.Group("VortexUI");
        form.HotkeyBox("Desktop bearbeiten", null, () => S.Hotkeys.EditMode, Set<string>(section, (s, v) => s.Hotkeys.EditMode = v), c => Unique(c, S.Hotkeys.EditMode), optional: true);
        form.HotkeyBox("Nächstes Layout", null, () => S.Hotkeys.NextLayout, Set<string>(section, (s, v) => s.Hotkeys.NextLayout = v), c => Unique(c, S.Hotkeys.NextLayout), optional: true);
        form.HotkeyBox("Nächster Hintergrund", null, () => S.Hotkeys.NextWallpaper, Set<string>(section, (s, v) => s.Hotkeys.NextWallpaper = v), c => Unique(c, S.Hotkeys.NextWallpaper), optional: true);
        form.HotkeyBox("Einstellungen öffnen", null, () => S.Hotkeys.OpenSettings, Set<string>(section, (s, v) => s.Hotkeys.OpenSettings = v), c => Unique(c, S.Hotkeys.OpenSettings), optional: true);
        form.Group().Info("Ist ein Fenster mit Administratorrechten im Vordergrund (z. B. der Task-Manager), gibt Windows Tasten nicht an VortexUI weiter. Die Windows-Taste öffnet dann das originale Startmenü.");
        return form.Root;
    }

    // ---------------------------------------------------------------- Monitore, Systemintegration

    private UIElement MonitorPage()
    {
        const SettingsSection section = SettingsSection.Monitors;
        var form = new Form().Title("Monitore").Group("Angeschlossen");
        foreach (var m in Monitors.GetAll())
        {
            var text = $"{m.Bounds.Width} × {m.Bounds.Height}, Skalierung {m.Scale * 100:0} %{(m.IsPrimary ? ", Hauptmonitor" : "")}";
            var name = $"{m.DeviceName.Replace(@"\\.\DISPLAY", "Monitor ")} · {m.FriendlyName}";
            if (m.IsPrimary) form.Row(name, text, KeyCap("Immer aktiv"));
            else form.Toggle(name, text, () => !S.Monitors.Disabled.Contains(m.Key), v => host.Settings.Update(section, s => { s.Monitors.Disabled.Remove(m.Key); if (!v) s.Monitors.Disabled.Add(m.Key); }));
        }
        form.Group("Verteilung");
        form.Toggle("Taskleiste auf allen Monitoren", null, () => S.Monitors.TaskbarOnAll, Set<bool>(section, (s, v) => s.Monitors.TaskbarOnAll = v));
        form.Segments("Startmenü öffnet sich", null, [(MenuMonitor.Mouse, "Bei der Maus"), (MenuMonitor.Primary, "Auf dem Hauptmonitor")], () => S.Monitors.Menu, Set<MenuMonitor>(section, (s, v) => s.Monitors.Menu = v));
        form.Group("Aktive Ecken");
        (CornerAction, string)[] actions = [(CornerAction.None, "Nichts"), (CornerAction.StartMenu, "Startmenü öffnen"), (CornerAction.TaskView, "Task-Ansicht zeigen"), (CornerAction.ShowDesktop, "Desktop zeigen"), (CornerAction.Lock, "PC sperren"), (CornerAction.EditMode, "Desktop bearbeiten"), (CornerAction.NextWallpaper, "Nächster Hintergrund"), (CornerAction.Settings, "Einstellungen öffnen")];
        void Corner(string name, string? hint, Func<CornerAction> get, Action<CornerSettings, CornerAction> set) => form.Choice(name, hint, actions, get, v => { host.Settings.Update(SettingsSection.None, s => set(s.Corners, v)); host.Corners.Refresh(); });
        Corner("Oben links", "Maus kurz in die Ecke halten. In Vollbildprogrammen und beim Ziehen passiert nichts.", () => S.Corners.TopLeft, (c, v) => c.TopLeft = v);
        Corner("Oben rechts", null, () => S.Corners.TopRight, (c, v) => c.TopRight = v);
        Corner("Unten links", null, () => S.Corners.BottomLeft, (c, v) => c.BottomLeft = v);
        Corner("Unten rechts", null, () => S.Corners.BottomRight, (c, v) => c.BottomRight = v);
        form.Group().Info("Widgets merken sich ihren Monitor. Ist er nicht angeschlossen, bleiben sie gespeichert und erscheinen wieder, sobald er da ist. Auf Monitoren ohne VortexUI bleibt auch die Windows-Taskleiste ausgeblendet, solange VortexUI aktiv ist.");
        return form.Root;
    }

    private UIElement Integration()
    {
        const SettingsSection section = SettingsSection.Integration;
        var form = new Form().Title("Systemintegration", "Windows bleibt vollständig nutzbar. Alle Werkzeuge findest du auch im Startmenü unter „System“ und per Rechtsklick auf das Startsymbol.");
        form.Group("Einbindung");
        form.Toggle("Symbole des Infobereichs übernehmen", "Liest mit, welche Symbole Programme anmelden, und reicht alles an Windows weiter", () => S.Integration.TrayIcons, Set<bool>(section, (s, v) => s.Integration.TrayIcons = v));
        form.Toggle("Dateien in der Suche", "Nutzt den Windows-Suchindex", () => S.Integration.FileSearch, Set<bool>(section, (s, v) => s.Integration.FileSearch = v));
        form.Toggle("Verlauf von Windows für „Zuletzt verwendet“", "Liest lokal, welche Programme du zuletzt gestartet hast. Nichts verlässt den PC.", () => S.Integration.WindowsRecents, Set<bool>(section, (s, v) => s.Integration.WindowsRecents = v));
        form.Group("Windows-Werkzeuge");
        var links = new TilePanel { MinTileWidth = 200, TileHeight = 42, Gap = 6 };
        foreach (var link in SystemLinks.Main)
        {
            var icon = Ui.Glyph(link.Glyph, 15, "AccentBrightBrush");
            icon.Width = 20;
            var b = Ui.Button(Ui.Row(11, icon, Ui.Text(link.Name, 13)), link.Open, "GhostButton");
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            links.Children.Add(b);
        }
        form.Custom(links);
        form.Button("Originales Startmenü", "Öffnet das Windows-Startmenü, ohne VortexUI zu beenden", "Öffnen", () => KeyboardHook.SendWinCombo());
        return form.Root;
    }

    // ---------------------------------------------------------------- Wiederherstellung

    private UIElement Recovery()
    {
        const SettingsSection section = SettingsSection.Recovery;
        var form = new Form().Title("Wiederherstellung");
        form.Group("Zustand");
        void Status(string label, bool ok, string text) => form.Row(label, null, Ui.Row(8, Ui.Glyph(ok ? "\uE73E" : "\uE7BA", 13, ok ? "AccentBrightBrush" : "DangerBrush"), Ui.Text(text, 13, "TextDimBrush")));
        var guard = Process.GetProcessesByName("VortexGuard").Length > 0;
        Status("Wächterprozess", guard || !host.IsActive, guard ? "Läuft" : host.IsActive ? "Läuft nicht" : "Startet beim Aktivieren");
        Status("Windows-Explorer", ExplorerTaskbar.ExplorerIsShell(), ExplorerTaskbar.ExplorerIsShell() ? "Läuft als Windows-Shell" : "Läuft nicht");
        Status("Windows-Taskleiste", host.IsActive || ExplorerTaskbar.AnyVisible(), ExplorerTaskbar.AnyVisible() ? "Sichtbar" : host.IsActive ? "Von VortexUI ausgeblendet" : "Nicht sichtbar");

        form.Group("Sofort zurück zu Windows");
        form.Row("Notfall-Tastenkombination", "Beendet VortexUI, auch wenn es nicht mehr reagiert", KeyCap(Display(S.Hotkeys.Emergency)));
        form.Button("Windows-Taskleiste wiederherstellen", "Nimmt die Desktop-Ersetzung zurück, dieses Fenster bleibt offen", "Wiederherstellen", () => { if (host.IsActive) host.Deactivate(); else ExplorerTaskbar.Restore(); window.Reload(); });
        form.Button("VortexUI beenden", null, "Beenden", host.Exit, "DangerButton");

        form.Group("Bei Problemen");
        form.Choice("Nach einem Absturz", "Die Windows-Taskleiste wird in jedem Fall wiederhergestellt", [(CrashAction.SafeMode, "Sicher neu starten"), (CrashAction.Full, "Wieder aktivieren"), (CrashAction.None, "Nichts starten")], () => S.Recovery.AfterCrash, Set<CrashAction>(section, (s, v) => s.Recovery.AfterCrash = v));
        form.Toggle("Eingefrorene Oberfläche erkennen", "Der Wächter beendet VortexUI, wenn es nicht mehr reagiert", () => S.Recovery.DetectHang, Set<bool>(section, (s, v) => s.Recovery.DetectHang = v));
        form.Slider("Eingreifen nach", null, 15, 120, 5, () => S.Recovery.HangTimeoutSeconds, Set<double>(section, (s, v) => s.Recovery.HangTimeoutSeconds = (int)v), v => $"{v:0} s");
        form.Toggle("Nächster Start im sicheren Modus", "Auch möglich: Umschalttaste beim Start gedrückt halten", () => S.Recovery.SafeStartNext, Set<bool>(section, (s, v) => s.Recovery.SafeStartNext = v));

        form.Group("Zurücksetzen");
        form.Button("Einstellungen zurücksetzen", "Layouts und Widget-Inhalte bleiben erhalten", "Zurücksetzen", () =>
        {
            if (VxDialog.Confirm("Einstellungen zurücksetzen?", "Design, Leiste, Startmenü, Anheftungen und Tastenkombinationen werden auf den Auslieferungszustand gesetzt.", "Zurücksetzen", danger: true)) { host.Settings.ResetSettings(); Pins.EnsureDefaults(host.Settings); if (host.IsActive) { host.Bars.Refresh(); host.Menu?.Refresh(); } window.Reload(); }
        }, "DangerButton");
        form.Button("Layouts zurücksetzen", "Löscht alle eigenen Layouts samt Notizen und Aufgaben", "Zurücksetzen", () =>
        {
            if (VxDialog.Confirm("Layouts zurücksetzen?", "Alle Layouts, Notizen und To-Do-Listen werden gelöscht und durch die Standardlayouts ersetzt.", "Löschen", danger: true)) { host.Settings.ResetLayouts(); window.Reload(); }
        }, "DangerButton");
        form.Button("Protokolle", VortexPaths.Logs, "Öffnen", () => { Directory.CreateDirectory(VortexPaths.Logs); Launcher.Open(VortexPaths.Logs); });
        form.Group().Info("Letzte Rückfallebene ohne VortexUI: Mit Strg+Umschalt+Esc den Task-Manager öffnen und dort „Windows-Explorer“ neu starten. Auch der Aufruf „VortexUI.exe --restore“ beendet alles und holt die Taskleiste zurück.");
        return form.Root;
    }
}
