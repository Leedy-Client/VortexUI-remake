namespace VortexUI.App;

/// <summary>Seiten, die unter macOS anders aussehen. Gegenstück: VortexUI.App/Settings/SystemPages.cs.</summary>
public sealed partial class SettingsPages
{
    /// <summary>Seiten der Navigation. Ohne Id ist es eine Zwischenüberschrift.</summary>
    public static readonly (string Id, string Glyph, string Name)[] Entries =
    [
        ("home", "\uE80F", "Start"), ("general", "\uE713", "Allgemein"),
        ("", "", "Desktop"), ("desktop", "\uE8A9", "Desktop"), ("background", "\uE91B", "Hintergrund"), ("widgets", "\uECA5", "Widgets"), ("builder", "\uE70F", "Eigene Widgets"),
        ("", "", "Dock und Menü"), ("taskbar", "\uE90E", "Dock"), ("branding", "\uE771", "Startsymbol"), ("startmenu", "\uE71D", "Startmenü"),
        ("", "", "Aussehen"), ("theme", "\uE790", "Design"), ("glass", "\uEB42", "Glas"), ("animations", "\uE945", "Animationen"),
        ("", "", "System"), ("services", "\uE774", "Dienste"), ("hotkeys", "\uE765", "Tastenkombinationen"), ("monitors", "\uE7F4", "Bildschirme"), ("integration", "\uE770", "Systemintegration"), ("recovery", "\uEA18", "Wiederherstellung"), ("updates", "\uE895", "Updates"), ("legal", "\uE8A5", "Rechtliches"),
    ];

    public UIElement Create(string page) => page switch
    {
        "general" => General(), "background" => Background(), "desktop" => Desktop(), "glass" => Glass(), "taskbar" => Taskbar(), "branding" => Branding(), "startmenu" => StartMenu(), "widgets" => Widgets(), "builder" => Builder(), "services" => Services(), "theme" => Theme(),
        "animations" => Animations(), "hotkeys" => Hotkeys(), "monitors" => MonitorPage(), "integration" => Integration(), "recovery" => Recovery(), "updates" => Updates(), "legal" => Legal(), _ => Home(),
    };

    /// <summary>App-Designs gibt es nur unter Windows.</summary>
    public void LeaveApp() { }
    public bool ShowsAppList => true;

    // ---------------------------------------------------------------- Start

    private UIElement Home()
    {
        var form = new Form();
        var active = host.IsActive;
        form.Title(active ? "VortexUI ist aktiv" : "VortexUI ist ausgeschaltet", active
            ? "Desktop, Dock und Startmenü werden gerade von VortexUI gestellt."
            : "VortexUI legt einen eigenen Desktop über den Schreibtisch und bringt ein eigenes Dock mit. Der Finder läuft weiter, und beim Zurückkehren ist alles wie vorher.");
        var button = active
            ? Ui.Button("Zu macOS zurückkehren", host.Deactivate, "CardButton")
            : Ui.Button(Ui.Row(10, Ui.Glyph("\uE768", 14), Ui.Text("VortexUI aktivieren", 14, weight: FontWeights.SemiBold)), () => { if (host.Activate()) window.Close(); }, "AccentButton");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 18, 0, 4);
        form.Root.Children.Add(button);

        if (IsTemporary) form.Group().Info("VortexUI liegt noch nicht im Ordner „Programme“. Beende es, ziehe es im Finder dorthin und öffne es von dort. Erst danach gehen der Start beim Anmelden und Updates von selbst.");

        Startup(form.Group("Start"));

        form.Group("Tastenkombinationen");
        form.Row("Startmenü", null, KeyCap(Display(S.Hotkeys.StartMenu)));
        form.Row("Notfall: sofort zurück zu macOS", null, KeyCap(Display(S.Hotkeys.Emergency)));
        form.Row("Desktop bearbeiten", "Widgets verschieben, skalieren, hinzufügen. Auch per Rechtsklick auf den Desktop.", KeyCap(Display(S.Hotkeys.EditMode)));
        form.Group().Info("Rechts in der Menüleiste steht das Symbol von VortexUI. Von dort erreichst du die Einstellungen, auch wenn der Desktop verdeckt ist.");
        return form.Root;
    }

    /// <summary>Aus dem Download-Ordner startet macOS Programme an einem Ort, den es nach dem Beenden nicht mehr gibt.</summary>
    private static bool IsTemporary => Environment.ProcessPath!.Contains("/AppTranslocation/", StringComparison.Ordinal);

    /// <summary>Steht auf den Seiten "Start" und "Allgemein".</summary>
    private void Startup(Form form)
    {
        form.Toggle("Beim Anmelden starten", "Desktop und Dock von VortexUI erscheinen direkt nach der Anmeldung.", () => Autostart.IsEnabled, v =>
        {
            if (v && IsTemporary)
                VxDialog.Info("Erst in den Ordner „Programme“ verschieben", "Ziehe VortexUI im Finder in den Ordner „Programme“ und öffne es von dort. Danach lässt sich der Start beim Anmelden einschalten.");
            else
            {
                try { Autostart.Set(v); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Start beim Anmelden", ex); VxDialog.Info("Nicht möglich", ex.Message); }
            }
            window.Reload();
        });
        form.Toggle("Beim Öffnen sofort aktivieren", "Gilt, wenn du VortexUI selbst öffnest. Aus: Es zeigt sich nur dieses Fenster, der Schreibtisch bleibt unverändert", () => S.General.ActivateOnStart, Set<bool>(SettingsSection.General, (s, v) => s.General.ActivateOnStart = v));
    }

    // ---------------------------------------------------------------- Dock

    private UIElement Taskbar()
    {
        const SettingsSection section = SettingsSection.Taskbar;
        var form = new Form().Title("Dock");
        form.Group("Position und Größe");
        form.Segments("Position", null, [(DockEdge.Bottom, "Unten"), (DockEdge.Left, "Links"), (DockEdge.Right, "Rechts")], () => S.Taskbar.Edge, Set<DockEdge>(section, (s, v) => s.Taskbar.Edge = v));
        form.Slider("Höhe", null, 36, 96, 2, () => S.Taskbar.Size, Set<double>(section, (s, v) => s.Taskbar.Size = v), Pixels);
        form.Slider("Abstand zum Rand", null, 0, 40, 1, () => S.Taskbar.Margin, Set<double>(section, (s, v) => s.Taskbar.Margin = v), Pixels);

        form.Group("Aussehen");
        form.Segments("Design", null, [(BarStyle.Glass, "Glas"), (BarStyle.Neon, "Neon"), (BarStyle.Solid, "Einfarbig"), (BarStyle.Minimal, "Minimal")], () => S.Taskbar.Style, Set<BarStyle>(section, (s, v) => s.Taskbar.Style = v));
        form.Slider("Deckkraft", "Niedriger ist durchsichtiger", 0, 1, 0.02, () => S.Taskbar.Opacity, Set<double>(section, (s, v) => s.Taskbar.Opacity = v), Percent);
        form.Button("Startsymbol", $"Aktuell: {host.Brand.Name(S.Taskbar.Brand)}", "Symbol anpassen", () => window.Navigate("branding"));
        DockOptions(form);

        form.Group("Verhalten");
        form.Toggle("Automatisch ausblenden", "Erscheint, sobald die Maus den Bildschirmrand berührt", () => S.Taskbar.AutoHide, Set<bool>(section, (s, v) => s.Taskbar.AutoHide = v));
        form.Info("macOS hält nur für sein eigenes Dock Platz frei. Füllt ein Fenster den ganzen Bildschirm, liegt das Dock von VortexUI darüber. „Automatisch ausblenden“ gibt den Platz frei.");
        return form.Root;
    }

    // ---------------------------------------------------------------- Tastenkombinationen

    private UIElement Hotkeys()
    {
        const SettingsSection section = SettingsSection.Hotkeys;
        var form = new Form().Title("Tastenkombinationen", "Zum Ändern anklicken und neue Kombination drücken. Die Rücktaste löscht die Belegung, Esc bricht ab.");
        string? Unique(string candidate, string self)
        {
            var h = S.Hotkeys;
            var others = new List<string> { h.Emergency, h.StartMenu, h.EditMode, h.NextLayout, h.NextWallpaper, h.OpenSettings };
            others.Remove(self);
            return others.Contains(candidate) ? "Diese Kombination ist schon belegt." : null;
        }
        form.Group("Notfall");
        form.HotkeyBox("Sofort zurück zu macOS", "Beendet VortexUI. Kann nicht gelöscht werden.", () => S.Hotkeys.Emergency, Set<string>(section, (s, v) => s.Hotkeys.Emergency = v), c => Unique(c, S.Hotkeys.Emergency), optional: false);
        form.Group("VortexUI");
        form.HotkeyBox("Startmenü", null, () => S.Hotkeys.StartMenu, Set<string>(section, (s, v) => s.Hotkeys.StartMenu = v), c => Unique(c, S.Hotkeys.StartMenu), optional: true);
        form.HotkeyBox("Desktop bearbeiten", null, () => S.Hotkeys.EditMode, Set<string>(section, (s, v) => s.Hotkeys.EditMode = v), c => Unique(c, S.Hotkeys.EditMode), optional: true);
        form.HotkeyBox("Nächstes Layout", null, () => S.Hotkeys.NextLayout, Set<string>(section, (s, v) => s.Hotkeys.NextLayout = v), c => Unique(c, S.Hotkeys.NextLayout), optional: true);
        form.HotkeyBox("Nächster Hintergrund", null, () => S.Hotkeys.NextWallpaper, Set<string>(section, (s, v) => s.Hotkeys.NextWallpaper = v), c => Unique(c, S.Hotkeys.NextWallpaper), optional: true);
        form.HotkeyBox("Einstellungen öffnen", null, () => S.Hotkeys.OpenSettings, Set<string>(section, (s, v) => s.Hotkeys.OpenSettings = v), c => Unique(c, S.Hotkeys.OpenSettings), optional: true);
        return form.Root;
    }

    // ---------------------------------------------------------------- Bildschirme, Systemintegration

    private UIElement MonitorPage()
    {
        const SettingsSection section = SettingsSection.Monitors;
        var form = new Form().Title("Bildschirme").Group("Angeschlossen");
        foreach (var m in Monitors.GetAll())
        {
            var text = $"{m.WidthDip:0} × {m.HeightDip:0} Punkte{(m.Scale > 1 ? ", Retina" : "")}{(m.IsPrimary ? ", Hauptbildschirm" : "")}";
            if (m.IsPrimary) form.Row(m.FriendlyName, text, KeyCap("Immer aktiv"));
            else form.Toggle(m.FriendlyName, text, () => !S.Monitors.Disabled.Contains(m.Key), v => host.Settings.Update(section, s => { s.Monitors.Disabled.Remove(m.Key); if (!v) s.Monitors.Disabled.Add(m.Key); }));
        }
        form.Group("Verteilung");
        form.Toggle("Dock auf allen Bildschirmen", null, () => S.Monitors.TaskbarOnAll, Set<bool>(section, (s, v) => s.Monitors.TaskbarOnAll = v));
        form.Segments("Startmenü öffnet sich", null, [(MenuMonitor.Mouse, "Bei der Maus"), (MenuMonitor.Primary, "Auf dem Hauptbildschirm")], () => S.Monitors.Menu, Set<MenuMonitor>(section, (s, v) => s.Monitors.Menu = v));
        form.Group().Info("Widgets merken sich ihren Bildschirm. Ist er nicht angeschlossen, bleiben sie gespeichert und erscheinen wieder, sobald er da ist.");
        return form.Root;
    }

    private UIElement Integration()
    {
        const SettingsSection section = SettingsSection.Integration;
        var form = new Form().Title("Systemintegration");
        form.Group("Einbindung");
        if (SystemDock.IsSupported) form.Toggle("Dock von macOS ausblenden", "Es erscheint weiter, wenn die Maus den Bildschirmrand berührt. Beim Beenden gilt wieder deine eigene Einstellung", () => S.Integration.HideSystemDock, Set<bool>(section, (s, v) => s.Integration.HideSystemDock = v));
        form.Toggle("Dateien in der Suche", "Sucht mit Spotlight in deinem Benutzerordner", () => S.Integration.FileSearch, Set<bool>(section, (s, v) => s.Integration.FileSearch = v));
        form.Toggle("Verlauf von macOS für „Zuletzt verwendet“", "Liest lokal, welche Programme du zuletzt gestartet hast. Nichts verlässt den Mac.", () => S.Integration.WindowsRecents, Set<bool>(section, (s, v) => s.Integration.WindowsRecents = v));
        form.Group("Werkzeuge von macOS");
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
        form.Group("Nur unter Windows");
        form.Info("Diese Teile von VortexUI brauchen Funktionen, die es unter macOS nicht gibt: App-Designs, Fensteranimationen, Lautstärke einzelner Programme, der Klang-Visualisierer und Symbole anderer Programme aus der Menüleiste. Eingebettete Webseiten und Videohintergründe fehlen in der Mac-Fassung noch.");
        return form.Root;
    }

    // ---------------------------------------------------------------- Wiederherstellung

    private UIElement Recovery()
    {
        const SettingsSection section = SettingsSection.Recovery;
        var form = new Form().Title("Wiederherstellung");
        form.Group("Sofort zurück zu macOS");
        form.Row("Notfall-Tastenkombination", null, KeyCap(Display(S.Hotkeys.Emergency)));
        if (SystemDock.IsSupported) form.Button("Dock von macOS wieder einblenden", "Nimmt die Desktop-Ersetzung zurück, dieses Fenster bleibt offen", "Einblenden", () => { if (host.IsActive) host.Deactivate(); else SystemDock.Restore(); window.Reload(); });
        form.Button("VortexUI beenden", null, "Beenden", host.Exit, "DangerButton");

        form.Group("Bei Problemen");
        form.Toggle("Nächster Start im sicheren Modus", "VortexUI öffnet dann nur dieses Fenster", () => S.Recovery.SafeStartNext, Set<bool>(section, (s, v) => s.Recovery.SafeStartNext = v));

        form.Group("Zurücksetzen");
        form.Button("Einstellungen zurücksetzen", "Layouts und Widget-Inhalte bleiben erhalten", "Zurücksetzen", () =>
        {
            if (VxDialog.Confirm("Einstellungen zurücksetzen?", "Design, Dock, Startmenü, Anheftungen und Tastenkombinationen werden auf den Auslieferungszustand gesetzt.", "Zurücksetzen", danger: true)) { host.Settings.ResetSettings(); Pins.EnsureDefaults(host.Settings); if (host.IsActive) { host.Bars.Refresh(); host.Menu?.Refresh(); } window.Reload(); }
        }, "DangerButton");
        form.Button("Layouts zurücksetzen", "Löscht alle eigenen Layouts samt Notizen und Aufgaben", "Zurücksetzen", () =>
        {
            if (VxDialog.Confirm("Layouts zurücksetzen?", "Alle Layouts, Notizen und To-Do-Listen werden gelöscht und durch die Standardlayouts ersetzt.", "Löschen", danger: true)) { host.Settings.ResetLayouts(); window.Reload(); }
        }, "DangerButton");
        form.Button("Protokolle", VortexPaths.Logs, "Öffnen", () => { Directory.CreateDirectory(VortexPaths.Logs); Launcher.Open(VortexPaths.Logs); });
        return form.Root;
    }
}
