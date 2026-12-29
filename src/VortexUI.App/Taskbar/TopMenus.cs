namespace VortexUI.App;

/// <summary>Linke Seite der oberen Leiste: Systemmenü, aktives Programm, sein Fenster und die eigenen Ordner.</summary>
public sealed class TopMenus : StackPanel
{
    private readonly VortexHost _host;
    private readonly Action<ContextMenu, FrameworkElement> _open;
    private readonly TextBlock _name = Ui.Text("Desktop", 13, weight: FontWeights.SemiBold);
    private BarItem? _item;
    private IntPtr _window;

    public TopMenus(VortexHost host, Action<ContextMenu, FrameworkElement> open)
    {
        (_host, _open) = (host, open);
        Orientation = Orientation.Horizontal;
        _name.MaxWidth = 260;
        Add(host.Brand.Element(host.Settings.Current.Taskbar.Brand, 18), "VortexUI und PC", SystemMenu);
        Add(_name, "Aktives Programm", ProgramMenu);
        Add(Ui.Text("Fenster"), "Fenster", ArrangeMenu);
        Add(Ui.Text("Gehe zu"), "Gehe zu", FolderMenu);
        Update();
    }

    private void Add(FrameworkElement content, string name, Func<ContextMenu> create)
    {
        Button button = null!;
        button = Ui.Button(content, () => _open(create(), button), "GhostButton");
        (button.Focusable, button.Padding, button.Margin) = (false, new Thickness(10, 0, 10, 0), new Thickness(0, 3, 0, 3));
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        Children.Add(button);
    }

    /// <summary>Übernimmt das Programm im Vordergrund. Liegt dort gerade ein Menü von VortexUI, bleibt es beim bisherigen.</summary>
    public void Update()
    {
        var front = Native.GetForegroundWindow();
        var item = _host.Bars.Items.Find(i => i.Windows.Any(w => w.Handle == front && !w.IsMinimized));
        Native.GetWindowThreadProcessId(front, out var pid);
        if (item is null && pid == Environment.ProcessId && _host.Desktop.Windows.All(w => w.Handle != front)) return;
        (_item, _window) = (item, front);
        _name.Text = item?.Name ?? "Desktop";
    }

    private ContextMenu SystemMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem("VortexUI-Einstellungen", "\uE713", () => _host.ShowSettings()));
        foreach (var link in new[] { SystemLinks.WindowsSettings, SystemLinks.TaskManager, SystemLinks.Explorer }) menu.Items.Add(Ui.MenuItem(link.Name, link.Glyph, link.Open));
        menu.Items.Add(new Separator());
        BarMenus.AddPower(_host, menu);
        return menu;
    }

    private ContextMenu ProgramMenu()
    {
        if (_item is { } item)
        {
            var menu = BarMenus.App(_host, item);
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuItem($"{item.Name} ausblenden", "\uE921", () => Hide(w => item.Windows.Contains(w))));
            menu.Items.Add(Ui.MenuItem("Andere ausblenden", "\uE8BB", () => Hide(w => !item.Windows.Contains(w))));
            return menu;
        }
        var desktop = new ContextMenu();
        desktop.Items.Add(Ui.MenuItem("Desktop bearbeiten", "\uE70F", () => _host.Desktop.SetEditMode(!_host.Desktop.EditMode)));
        desktop.Items.Add(Ui.MenuItem("Nächstes Layout", "\uE80A", _host.NextLayout));
        desktop.Items.Add(Ui.MenuItem("Nächster Hintergrund", "\uE72A", () => _host.Wallpaper.Next()));
        desktop.Items.Add(new Separator());
        desktop.Items.Add(Ui.MenuItem("Hintergrund bearbeiten", "\uE91B", () => _host.ShowSettings("background")));
        return desktop;
    }

    private void Hide(Func<AppWindow, bool> which)
    {
        foreach (var w in _host.Windows.Windows.Where(w => !w.IsMinimized && which(w)).ToList()) WindowActions.Minimize(w.Handle);
    }

    private ContextMenu ArrangeMenu()
    {
        var (menu, hwnd, on) = (new ContextMenu(), _window, _item is not null);
        void Entry(string name, string glyph, Action action) => menu.Items.Add(Ui.MenuItem(name, glyph, action, enabled: on));
        Entry("Minimieren", "\uE921", () => _host.Motion.Minimize(hwnd));
        Entry(on && Native.IsZoomed(hwnd) ? "Wiederherstellen" : "Maximieren", "\uE922", () => WindowActions.ToggleMaximize(hwnd));
        Entry("Linke Hälfte", "\uE90C", () => WindowActions.Snap(hwnd, left: true));
        Entry("Rechte Hälfte", "\uE90D", () => WindowActions.Snap(hwnd, left: false));
        menu.Items.Add(new Separator());
        var top = Ui.MenuItem("Immer im Vordergrund", null, () => WindowActions.SetTopmost(hwnd, !WindowActions.IsTopmost(hwnd)), enabled: on);
        top.IsChecked = on && WindowActions.IsTopmost(hwnd);
        menu.Items.Add(top);
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Desktop anzeigen", "\uE7C4", _host.ToggleShowDesktop, "Win+D"));
        return menu;
    }

    private static ContextMenu FolderMenu()
    {
        var menu = new ContextMenu();
        foreach (var (name, glyph, path) in SystemLinks.Folders) menu.Items.Add(Ui.MenuItem(name, glyph, () => Launcher.Open(path, name)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Papierkorb", "\uE74D", () => Launcher.Open("shell:RecycleBinFolder", "Papierkorb")));
        menu.Items.Add(Ui.MenuItem("Dieser PC", "\uE7F4", () => Launcher.Open("shell:MyComputerFolder", "Dieser PC")));
        return menu;
    }
}
