namespace VortexUI.App;

/// <summary>Eine Schaltfläche der Leiste: angeheftetes Programm, laufende Fenster oder beides.</summary>
public sealed class BarItem
{
    public required string Key { get; init; }
    public PinnedApp? Pin { get; init; }
    public List<AppWindow> Windows { get; } = [];

    public string? AppId => Pin?.Id ?? (Windows.Count > 0 ? AppCatalog.FindFor(Windows[0])?.Id : null);
    public string Name => Pin?.Name ?? (Windows.Count > 0 ? AppCatalog.FindFor(Windows[0])?.Name ?? FileName(Windows[0]) : "");

    private static string FileName(AppWindow w)
    {
        if (Os.IsMac) return w.Title;
        try { if (w.ExePath is { } path && System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } text) return text; }
        catch (IOException) { }
        return w.ExePath is { } exe ? Path.GetFileNameWithoutExtension(exe) : w.Title;
    }

    /// <summary>Führt angeheftete Programme mit offenen Fenstern zusammen. Was nicht angeheftet ist, folgt dahinter.</summary>
    public static List<BarItem> Merge(IEnumerable<PinnedApp> pins, IEnumerable<AppWindow> windows)
    {
        var items = pins.Select(p => new BarItem { Key = "pin:" + p.Id, Pin = p }).ToList();
        foreach (var window in windows)
        {
            var target = items.Find(i => i.Pin is not null && AppCatalog.Matches(i.Pin.Id, window)) ?? items.Find(i => i.Pin is null && i.Key == window.GroupKey);
            if (target is null) items.Add(target = new BarItem { Key = window.GroupKey });
            target.Windows.Add(window);
        }
        return items;
    }
}

/// <summary>Kontextmenüs, die Taskleiste und Dock gemeinsam haben.</summary>
public static class BarMenus
{
    /// <summary>Rechtsklick auf ein Programm.</summary>
    public static ContextMenu App(VortexHost host, BarItem item)
    {
        var settings = host.Settings;
        var menu = new ContextMenu();
        foreach (var w in item.Windows.Take(12)) menu.Items.Add(Ui.MenuItem(w.Title.Length > 48 ? w.Title[..47] + "…" : w.Title, "\uE737", () => host.Bars.Show(w)));
        if (item.Windows.Count > 0) menu.Items.Add(new Separator());
        if (item.Windows.Count == 0 || !Os.IsMac) menu.Items.Add(Ui.MenuItem(item.Windows.Count > 0 ? "Neues Fenster" : "Öffnen", "\uE8A7", () => host.Bars.Launch(item)));
        if (!Os.IsMac) menu.Items.Add(Ui.MenuItem("Als Administrator ausführen", "\uE7EF", () => host.Bars.Launch(item, asAdmin: true)));
        var pins = settings.Current.Taskbar.Pinned;
        if (item.Pin is { } pin)
        {
            menu.Items.Add(Ui.MenuItem("Eigenes Symbol wählen …", "\uE8B9", () => { if (Form.PickImage(null) is { } file) { pin.CustomIcon = file; settings.Notify(SettingsSection.Taskbar); } }));
            if (pin.CustomIcon is not null) menu.Items.Add(Ui.MenuItem("Originalsymbol verwenden", "\uE777", () => { pin.CustomIcon = null; settings.Notify(SettingsSection.Taskbar); }));
            menu.Items.Add(Ui.MenuItem("Von Leiste lösen", "\uE77A", () => Pins.Toggle(settings, SettingsSection.Taskbar, pins, pin.Id, pin.Name)));
        }
        else if ((item.AppId ?? item.Windows.FirstOrDefault()?.ExePath) is { } id)
            menu.Items.Add(Ui.MenuItem("An Leiste anheften", "\uE718", () => Pins.Toggle(settings, SettingsSection.Taskbar, pins, id, item.Name)));
        if (item.Windows.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem(Os.IsMac ? "Beenden" : item.Windows.Count > 1 ? "Alle Fenster schließen" : "Fenster schließen", "\uE711", () => { foreach (var w in item.Windows) host.Bars.CloseWindow(w); }));
        }
        return menu;
    }

    /// <summary>Rechtsklick auf das Startsymbol, unter Windows als Ersatz für das Win+X-Menü.</summary>
    public static ContextMenu Start(VortexHost host)
    {
        var menu = new ContextMenu();
        foreach (var link in SystemLinks.Main) menu.Items.Add(Ui.MenuItem(link.Name, link.Glyph, link.Open));
        menu.Items.Add(new Separator());
#if !MAC
        menu.Items.Add(Ui.MenuItem("Originales Startmenü", "\uE71D", () => KeyboardHook.SendWinCombo()));
#endif
        menu.Items.Add(Ui.MenuItem("VortexUI beenden", "\uE7E8", host.Exit));
        return menu;
    }

    /// <summary>Sperren, Abmelden, Ausschalten.</summary>
    public static void AddPower(VortexHost host, ContextMenu menu)
    {
        const string warning = "Alle offenen Programme werden geschlossen. Nicht gespeicherte Arbeit geht verloren.";
        void Add(string name, string glyph, Action action, string? question = null) => menu.Items.Add(Ui.MenuItem(name, glyph, () =>
        {
            host.Menu?.Hide(true);
            if (question is null || VxDialog.Confirm(name + "?", question, name, danger: true)) action();
        }));
        Add("Sperren", "\uE72E", Power.Lock);
        if (Power.CanSleep) Add("Energie sparen", "\uE708", Power.Sleep);
        if (Power.CanHibernate) Add("Ruhezustand", "\uE823", Power.Hibernate);
        menu.Items.Add(new Separator());
        Add("Abmelden", "\uF3B1", Power.SignOut, warning);
        Add("Neu starten", "\uE777", Power.Restart, warning);
        Add(Os.IsMac ? "Ausschalten" : "Herunterfahren", "\uE7E8", Power.ShutDown, warning);
        menu.Items.Add(new Separator());
        Add("VortexUI beenden", "\uE8BB", host.Exit);
    }

    /// <summary>Rechtsklick auf eine freie Stelle.</summary>
    public static ContextMenu Bar(VortexHost host)
    {
        var bar = host.Settings.Current.Taskbar;
        var dock = bar.Kind == BarKind.Dock;
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem(Os.TaskManager, "\uE9D9", SystemLinks.TaskManager.Open));
        menu.Items.Add(Ui.MenuItem("Desktop anzeigen", "\uE7C4", host.ToggleShowDesktop, Os.IsMac ? null : "Win+D"));
        var position = Ui.MenuItem("Position", "\uE90E", null);
        foreach (var (edge, name) in new[] { (DockEdge.Bottom, "Unten"), (DockEdge.Top, "Oben"), (DockEdge.Left, "Links"), (DockEdge.Right, "Rechts"), (DockEdge.Free, "Frei") })
        {
            if (dock && edge == DockEdge.Free || Os.IsMac && edge == DockEdge.Top) continue; // Oben steht auf dem Mac die Menüleiste.
            var item = Ui.MenuItem(name, null, () => host.Settings.Update(SettingsSection.Taskbar, s => s.Taskbar.Edge = edge));
            item.IsChecked = bar.Edge == edge;
            position.Items.Add(item);
        }
        menu.Items.Add(position);
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem(dock ? "Dock-Einstellungen" : "Taskleisten-Einstellungen", "\uE713", () => host.ShowSettings("taskbar")));
        menu.Items.Add(Ui.MenuItem("VortexUI beenden", "\uE7E8", host.Exit));
        return menu;
    }
}
