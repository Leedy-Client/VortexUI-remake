namespace VortexUI.App;

public sealed partial class SettingsPages
{
    private const SettingsSection Motions = SettingsSection.Motion;
    private TaskbarMotionSettings Hover => S.Taskbar.Motion;

    /// <summary>Kacheln zur Auswahl eines Stils.</summary>
    private TilePanel StyleTiles<T>(IEnumerable<T> styles, Func<T, string> name, Func<T, string> describe, Func<T> get, Action<T> set, Func<T, bool>? simplified = null) where T : struct, Enum
    {
        var panel = new TilePanel { MinTileWidth = 210, TileHeight = 64, Gap = 8 };
        foreach (var style in styles)
        {
            var text = Ui.Column(2, Ui.Text(name(style), 13.5, weight: FontWeights.SemiBold), Ui.Text(describe(style), 11.5, "TextFaintBrush"));
            var tile = Ui.Button(text, () => { set(style); window.Reload(); }, "CardButton", name(style));
            tile.Padding = new Thickness(13, 8, 13, 8);
            tile.HorizontalContentAlignment = HorizontalAlignment.Left;
            tile.ToolTip = describe(style);
            if (get().Equals(style)) { tile.BorderThickness = new Thickness(2); tile.SetResourceReference(Control.BorderBrushProperty, "AccentBrightBrush"); }
            panel.Children.Add(tile);
        }
        return panel;
    }

    /// <summary>Gründe, aus denen Bewegungen gerade insgesamt ruhen. Ohne diesen Hinweis wirkten die Regler defekt.</summary>
    private void MotionNotice(Form form)
    {
        if (!SystemParameters.ClientAreaAnimation) form.Group().Info("In Windows sind Animationseffekte abgeschaltet (Einstellungen > Barrierefreiheit > Visuelle Effekte). VortexUI richtet sich danach, deshalb bewegt sich gerade nichts.");
        else if (!S.Animations.Enabled) form.Group().Button("Animationen sind insgesamt aus", "Solange das so ist, wirkt nichts auf dieser Seite", "Einschalten", () => { host.Settings.Update(SettingsSection.Animations | Motions, s => s.Animations.Enabled = true); window.Reload(); });
    }

    private void PerformanceToggle(Form form) =>
        form.Toggle("Performance-Modus", "Gilt für alles: einfache Bewegungen ohne Verformung und Lichteffekte, Glas in reduzierter Darstellung", () => S.Animations.Performance,
            v => { host.Settings.Update(Motions | SettingsSection.Animations | SettingsSection.Theme, s => s.Animations.Performance = v); window.Reload(); });

    // ---------------------------------------------------------------- Taskleiste

    private UIElement TaskbarMotionPage()
    {
        void Change(Action<TaskbarMotionSettings> change) => host.Settings.Update(Motions, s => change(s.Taskbar.Motion));
        var form = new Form().Title("Taskbar Motion Settings", "So reagiert die Leiste auf die Maus. Jede Änderung führt sie sofort an einem Symbol vor.");
        MotionNotice(form);
        form.Group();
        form.Toggle("Hover-Animationen", "Aus: Das Symbol wird nur ruhig hervorgehoben", () => Hover.Enabled, v => { Change(m => m.Enabled = v); window.Reload(); });
        PerformanceToggle(form);
        if (!Hover.Enabled) return form.Root;

        form.Group("Animationsstil").Custom(StyleTiles(Enum.GetValues<HoverStyle>().OrderByDescending(s => s == HoverStyle.PremiumGlass), HoverCharacter.NameOf, HoverCharacter.Describe, () => Hover.Style, v => Change(m => m.Style = v)));
        if (S.Animations.Performance) form.Info("Im Performance-Modus läuft unabhängig vom gewählten Stil „Minimal“.");

        form.Group("Bewegung");
        form.Slider("Animationsgeschwindigkeit", null, 0.4, 2.5, 0.1, () => Hover.Speed, v => Change(m => m.Speed = v), v => $"{v:0.0}×");
        form.Slider("Symbol-Vergrößerung", null, 1, 1.4, 0.01, () => Hover.Scale, v => Change(m => m.Scale = v), Percent);
        form.Slider("Bewegungsintensität", "Wie weit sich die Leiste wölbt und das Symbol anhebt", 0, 1, 0.05, () => Hover.Strength, v => Change(m => m.Strength = v), Percent);
        form.Limit(S.Animations.Performance, null);

        form.Group("Licht und Glas");
        form.Slider("Neon-Intensität", null, 0, 1, 0.05, () => Hover.Neon, v => Change(m => m.Neon = v), Percent);
        form.Row("Neon-Farbe", "Ohne eigene Farbe folgt sie dem Design", new ColorField(Hover.NeonColor, v => Change(m => m.NeonColor = v), "Wie Design"));
        form.Slider("Hover-Transparenz", "Mehr lässt die Glasfläche hinter dem Symbol verschwinden", 0, 1, 0.05, () => 1 - Hover.Opacity, v => Change(m => m.Opacity = 1 - v), Percent);
        form.Slider("Rundungen", null, 0, 28, 1, () => Hover.Radius, v => Change(m => m.Radius = v), Pixels);

        form.Group();
        if (host.HasDesktop) form.Button("Vorführen", "Zeigt die Bewegung an einem Symbol der Leiste", "Abspielen", host.Bars.RefreshMotion);
        form.Button("Zurücksetzen", "Stil und alle Werte dieser Seite", "Standard wiederherstellen", () => { host.Settings.Update(Motions, s => s.Taskbar.Motion = new TaskbarMotionSettings()); window.Reload(); });
        return form.Root;
    }

    // ---------------------------------------------------------------- Fenster

    private const SettingsSection Flights = SettingsSection.WindowMotion;
    private WindowMotionSettings Flying => S.Animations.Windows;

    private UIElement WindowMotionPage()
    {
        void Change(Action<WindowMotionSettings> change) => host.Settings.Update(Flights, s => change(s.Animations.Windows));
        static bool Near(WindowMotionStyle style) => style is WindowMotionStyle.FadeScale or WindowMotionStyle.MinimalMotion;
        void Show() => host.Motion.Demo(new System.Windows.Interop.WindowInteropHelper(window).Handle);
        var form = new Form().Title("Window Motion Settings", "Programme kommen aus ihrem Symbol in der Leiste und kehren in es zurück. Sie sind dabei sofort bedienbar.");
        MotionNotice(form);
        if (!host.HasDesktop) form.Group().Info("Wirkt, sobald VortexUI aktiv ist. Einstellen kannst du alles schon jetzt.");
        form.Group();
        form.Toggle("Öffnungsanimation", "Neue Fenster entfalten sich aus dem Symbol", () => Flying.Open, v => { Change(m => m.Open = v); window.Reload(); });
        form.Toggle("Schließanimation", "Geschlossene Fenster ziehen sich in das Symbol zurück", () => Flying.Close, v => { Change(m => m.Close = v); window.Reload(); });
        form.Toggle("Minimieren und Wiederherstellen", null, () => Flying.Minimize, v => { Change(m => m.Minimize = v); window.Reload(); });
        PerformanceToggle(form);
        if (Flying is { Open: false, Close: false, Minimize: false }) return form.Root;

        form.Group("Bewegungsstil").Custom(StyleTiles(Enum.GetValues<WindowMotionStyle>(), WindowMotionSettings.NameOf, WindowMotionSettings.Describe, () => Flying.Style, v =>
        {
            var before = Near(Flying.Style);
            Change(m => m.Style = v);
            if (before != Near(v)) window.Reload();
            Show();
        }));
        if (S.Animations.Performance) form.Info("Im Performance-Modus fliegt das Fenster in einem Stück, ohne Verformung und Leuchtkante, und nur etwa 0,2 Sekunden lang.");

        form.Group("Bewegung");
        form.Slider("Animationsdauer", null, 120, 900, 20, () => Flying.Duration, v => Change(m => m.Duration = v), v => $"{v / 1000:0.00} s");
        form.Slider("Bewegungsintensität", "Wie stark sich das Fenster unterwegs verformt", 0, 1, 0.05, () => Flying.Strength, v => Change(m => m.Strength = v), Percent);
        form.Limit(S.Animations.Performance, null);
        form.Slider("Fenster-Skalierung", "Größe am Anfang und Ende. 0 % ist so klein wie das Symbol", 0, 0.6, 0.02, () => Flying.Scale, v => Change(m => m.Scale = v), Percent);
        if (Near(Flying.Style)) form.Limit(true, "Dieser Stil bleibt immer nah an der vollen Größe.");
        form.Slider("Transparenz während der Animation", "Am Ziel ist das Fenster immer voll zu sehen", 0, 0.7, 0.05, () => Flying.Transparency, v => Change(m => m.Transparency = v), Percent);
        (MotionOrigin, string)[] places = [(MotionOrigin.Icon, "Symbol"), (MotionOrigin.BarCenter, "Leistenmitte"), (MotionOrigin.Mouse, "Mauszeiger"), (MotionOrigin.WindowCenter, "Fenstermitte")];
        form.Segments("Startposition", "Woher Fenster beim Öffnen kommen", places, () => Flying.From, v => Change(m => m.From = v));
        form.Segments("Endposition", "Wohin sie beim Schließen verschwinden", places, () => Flying.To, v => Change(m => m.To = v));

        form.Group("Animationen für bestimmte Apps deaktivieren");
        foreach (var app in Flying.Excluded.ToList())
            form.Button(app.Name, null, "Entfernen", () => { Change(m => m.Excluded.RemoveAll(e => e.Key == app.Key)); window.Reload(); });
        Button add = null!;
        add = Ui.Button("App hinzufügen", () => Ui.OpenMenu(ExclusionMenu(Change), add));
        form.Row(Flying.Excluded.Count == 0 ? "Keine App ausgenommen" : "Weitere App", "Ausgenommene Apps behalten die normale Animation von Windows", add);
        form.Info("Spiele, Vollbildprogramme und Programme mit Administratorrechten bleiben immer unberührt.");

        form.Group();
        if (host.Motion.IsRunning) form.Button("Vorführen", "Dieses Fenster fliegt einmal in die Leiste und zurück", "Abspielen", Show);
        form.Button("Zurücksetzen", "Stil und alle Werte dieser Seite, ausgenommene Apps bleiben", "Standard wiederherstellen", () => { Change(m => { var keep = m.Excluded; Defaults(m); m.Excluded = keep; }); window.Reload(); });
        return form.Root;

        void Defaults(WindowMotionSettings m)
        {
            var fresh = new WindowMotionSettings();
            (m.Open, m.Close, m.Minimize, m.Style, m.Duration, m.Strength) = (fresh.Open, fresh.Close, fresh.Minimize, fresh.Style, fresh.Duration, fresh.Strength);
            (m.From, m.To, m.Scale, m.Transparency) = (fresh.From, fresh.To, fresh.Scale, fresh.Transparency);
        }
    }

    /// <summary>Offene Programme zuerst, für alles andere die Datei selbst.</summary>
    private ContextMenu ExclusionMenu(Action<Action<WindowMotionSettings>> change)
    {
        void Add(string key, string name) { change(m => { if (!m.Excluded.Exists(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) m.Excluded.Add(new MotionExclusion { Key = key, Name = name }); }); window.Reload(); }
        var menu = new ContextMenu();
        var open = OpenWindows().Where(w => AppSupport.Blocked(w.ExePath) is null).Select(ItemFor).Where(i => i.Key.Length > 0 && !Flying.Excluded.Exists(e => e.Key.Equals(i.Key, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(i => i.Key.ToLowerInvariant()).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Take(14);
        foreach (var item in open) menu.Items.Add(Ui.MenuItem(item.Name, "\uE737", () => Add(item.Key, item.Name)));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Programmdatei wählen …", "\uE8E5", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Programm auswählen", Filter = "Programme|*.exe" };
            if (dialog.ShowDialog(window) == true) Add(dialog.FileName, System.IO.Path.GetFileNameWithoutExtension(dialog.FileName));
        }));
        return menu;
    }
}