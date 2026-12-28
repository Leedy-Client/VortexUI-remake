using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Input;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>Inhalte des Startmenüs: Startseite, alle Apps, Systemwerkzeuge und Suchergebnisse.</summary>
public sealed class StartMenuPages(VortexHost host, StartMenuWindow menu)
{
    private readonly Dictionary<string, UIElement> _cache = [];
    private readonly List<Hit> _hits = [];
    private int _selected;
    private CancellationTokenSource? _fileSearch;

    private sealed record Hit(Button Row, Action<bool> Open);

    public void Invalidate() => _cache.Clear();
    public void RefreshHome() => _cache.Remove("home"); // Zuletzt verwendete Programme ändern sich laufend.

    public UIElement Get(string id)
    {
        if (_cache.TryGetValue(id, out var page)) return page;
        return _cache[id] = id switch { "apps" => AllApps(), "system" => SystemTools(), _ => Home() };
    }

    // ---------------------------------------------------------------- Startseite

    private ScrollViewer Home()
    {
        var settings = host.Settings.Current.StartMenu;
        var root = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };

        root.Children.Add(Heading("Angeheftet", Ui.Button(Ui.Row(6, Ui.Text("Alle anzeigen", 12.5, "AccentBrightBrush"), Ui.Glyph("\uE76C", 9, "AccentBrightBrush")), () => menu.Navigate("apps"), "GhostButton")));
        var tiles = new TilePanel { MinTileWidth = 98, TileHeight = 92 };
        foreach (var pin in settings.Pinned) tiles.Children.Add(Tile(pin.Id, pin.Name, pin));
        if (settings.Pinned.Count > 0) root.Children.Add(tiles);
        else root.Children.Add(Hint(AppCatalog.Apps.Count == 0 ? "Programme werden eingelesen …" : "Noch nichts angeheftet. Rechtsklick auf ein Programm unter „Alle Apps“."));

        if (settings.ShowRecents && host.Settings.Current.Integration.WindowsRecents)
        {
            var recents = RecentApps.Read().Select(r => AppCatalog.FindById(r.Id)).OfType<AppEntry>()
                .Where(a => !Pins.Contains(settings.Pinned, a.Id)).DistinctBy(a => a.Id).Take(6).ToList();
            if (recents.Count > 0)
            {
                root.Children.Add(Heading("Zuletzt verwendet"));
                var list = new TilePanel { MinTileWidth = 240, TileHeight = 44 };
                foreach (var app in recents) list.Children.Add(Row(app.Id, app.Name, 24));
                root.Children.Add(list);
            }
        }

        if (settings.ShowQuickAccess)
        {
            root.Children.Add(Heading("Schnellzugriff"));
            var folders = new TilePanel { MinTileWidth = 160, TileHeight = 40 };
            foreach (var (name, glyph, path) in SystemLinks.Folders)
                folders.Children.Add(LinkRow(name, glyph, () => menu.Launch(() => Launcher.Open(path, name))));
            root.Children.Add(folders);
        }
        return Ui.Scroll(root);
    }

    private static DockPanel Heading(string text, UIElement? right = null)
    {
        var panel = new DockPanel { Height = 34, Margin = new Thickness(6, 8, 0, 4) };
        if (right is not null) panel.Children.Add(right.Dock(Dock.Right));
        panel.Children.Add(Ui.Text(text, 14, weight: FontWeights.SemiBold, display: true));
        return panel;
    }

    private static TextBlock Hint(string text)
    {
        var block = Ui.Text(text, 13, "TextFaintBrush");
        block.Margin = new Thickness(6, 8, 6, 8);
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }

    private Image Icon(string id, string? custom, double size)
    {
        var image = new Image { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        IconService.Assign(image, host.Icons.ForAppAsync(id, custom, null));
        return image;
    }

    private Button Tile(string id, string name, PinnedApp? pin)
    {
        var label = Ui.Text(name, 11.5);
        label.TextAlignment = TextAlignment.Center;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxHeight = 31;
        var tile = Ui.Button(Ui.Column(8, Icon(id, pin?.CustomIcon, 38), label), () => menu.Launch(() => Launcher.StartId(id, name)), "GhostButton", name);
        tile.ToolTip = null;
        tile.Padding = new Thickness(4, 9, 4, 2);
        tile.VerticalContentAlignment = VerticalAlignment.Top;
        tile.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.OpenMenu(AppMenu(id, name, pin), tile); };
        return tile;
    }

    private Button Row(string id, string name, double icon)
    {
        var row = Ui.Button(Ui.Row(13, Icon(id, null, icon), Ui.Text(name, 13)), () => menu.Launch(() => Launcher.StartId(id, name)), "GhostButton");
        row.HorizontalContentAlignment = HorizontalAlignment.Left;
        row.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.OpenMenu(AppMenu(id, name, null), row); };
        return row;
    }

    private static Button LinkRow(string name, string glyph, Action open)
    {
        var icon = Ui.Glyph(glyph, 16, "AccentBrightBrush");
        icon.Width = 22;
        var row = Ui.Button(Ui.Row(11, icon, Ui.Text(name, 13)), open, "GhostButton");
        row.HorizontalContentAlignment = HorizontalAlignment.Left;
        return row;
    }

    private ContextMenu AppMenu(string id, string name, PinnedApp? pin)
    {
        var settings = host.Settings;
        var bar = settings.Current.Taskbar.Pinned;
        var pins = settings.Current.StartMenu.Pinned;
        var menuPin = pin ?? pins.Find(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        var context = new ContextMenu();
        context.Items.Add(Ui.MenuItem("Öffnen", "\uE8A7", () => menu.Launch(() => Launcher.StartId(id, name))));
        context.Items.Add(Ui.MenuItem("Als Administrator ausführen", "\uE7EF", () => menu.Launch(() => Launcher.StartId(id, name, asAdmin: true))));
        if (AppCatalog.FindById(id)?.TargetPath is { } path && File.Exists(path))
            context.Items.Add(Ui.MenuItem("Dateipfad öffnen", "\uE838", () => menu.Launch(() => Launcher.Open("explorer.exe", name, $"/select,\"{path}\""))));
        context.Items.Add(new Separator());
        context.Items.Add(Ui.MenuItem(menuPin is null ? "An Startmenü anheften" : "Vom Startmenü lösen", menuPin is null ? "\uE718" : "\uE77A", () => Pins.Toggle(settings, SettingsSection.StartMenu, pins, id, name)));
        var inBar = Pins.Contains(bar, id);
        context.Items.Add(Ui.MenuItem(inBar ? "Von Leiste lösen" : "An Leiste anheften", inBar ? "\uE77A" : "\uE718", () => Pins.Toggle(settings, SettingsSection.Taskbar, bar, id, name)));
        if (menuPin is not null)
        {
            var index = pins.IndexOf(menuPin);
            context.Items.Add(Ui.MenuItem("Nach vorn", "\uE76B", () => Pins.Shift(settings, SettingsSection.StartMenu, pins, menuPin, -1), enabled: index > 0));
            context.Items.Add(Ui.MenuItem("Nach hinten", "\uE76C", () => Pins.Shift(settings, SettingsSection.StartMenu, pins, menuPin, 1), enabled: index < pins.Count - 1));
            context.Items.Add(Ui.MenuItem("Eigenes Symbol wählen …", "\uE8B9", () => { if (Form.PickImage(null) is { } file) { menuPin.CustomIcon = file; settings.Notify(SettingsSection.StartMenu); } }));
            if (menuPin.CustomIcon is not null) context.Items.Add(Ui.MenuItem("Originalsymbol verwenden", "\uE777", () => { menuPin.CustomIcon = null; settings.Notify(SettingsSection.StartMenu); }));
        }
        context.Items.Add(new Separator());
        context.Items.Add(Ui.MenuItem("Deinstallieren …", "\uE74D", () => menu.Launch(() => Launcher.Open("ms-settings:appsfeatures"))));
        return context;
    }

    // ---------------------------------------------------------------- Alle Apps, System

    private UIElement AllApps()
    {
        var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        list.Children.Add(Heading($"Alle Apps ({AppCatalog.Apps.Count})"));
        foreach (var group in AppCatalog.Apps.GroupBy(a => Initial(a.Name)).OrderBy(g => g.Key == '#' ? '\0' : g.Key))
        {
            var letter = Ui.Text(group.Key.ToString(), 13, "AccentBrightBrush", FontWeights.Bold);
            letter.Margin = new Thickness(10, 12, 0, 4);
            list.Children.Add(letter);
            foreach (var app in group) list.Children.Add(Row(app.Id, app.Name, 26));
        }
        return Ui.Scroll(list);
    }

    private static char Initial(string name)
    {
        var folded = SearchRanker.Fold(name);
        return folded.Length > 0 && char.IsAsciiLetter(folded[0]) ? char.ToUpperInvariant(folded[0]) : '#';
    }

    private UIElement SystemTools()
    {
        var root = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        void Section(string title, IEnumerable<SystemLink> links)
        {
            root.Children.Add(Heading(title));
            var panel = new TilePanel { MinTileWidth = 220, TileHeight = 42 };
            foreach (var link in links) panel.Children.Add(LinkRow(link.Name, link.Glyph, () => menu.Launch(link.Open)));
            root.Children.Add(panel);
        }
        Section("Windows-Werkzeuge", SystemLinks.Main);
        Section("Weitere Werkzeuge und Einstellungen", SystemLinks.More);
        return Ui.Scroll(root);
    }

    // ---------------------------------------------------------------- Suche

    public UIElement Search(string text)
    {
        _fileSearch?.Cancel();
        _hits.Clear();
        _selected = 0;
        var root = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };

        var apps = AppCatalog.Apps.Select(a => (App: a, Score: SearchRanker.Score(text, a.Name))).Where(r => r.Score > 0).OrderByDescending(r => r.Score).Take(7).ToList();
        apps.RemoveAll(r => r.Score < apps[0].Score * 0.45); // Vage Treffer nur zeigen, wenn es keine guten gibt.
        var links = SystemLinks.All.Select(l => (Link: l, Score: Math.Max(SearchRanker.Score(text, l.Name), l.Keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(k => SearchRanker.Score(text, k) * 8 / 10).DefaultIfEmpty().Max())))
            .Where(r => r.Score >= 380).OrderByDescending(r => r.Score).Take(5).ToList();

        void Apps()
        {
            if (apps.Count == 0) return;
            root.Children.Add(Heading("Apps"));
            foreach (var (app, _) in apps)
            {
                var row = Row(app.Id, app.Name, 28);
                Register(root, row, admin => Launcher.Start(app, admin));
            }
        }
        void Links()
        {
            if (links.Count == 0) return;
            root.Children.Add(Heading("System"));
            foreach (var (link, _) in links) Register(root, LinkRow(link.Name, link.Glyph, () => menu.Launch(link.Open)), _ => link.Open());
        }
        // Der bessere Treffer steht oben, damit die Eingabetaste das Erwartete öffnet.
        if (links.Count > 0 && (apps.Count == 0 || links[0].Score > apps[0].Score)) { Links(); Apps(); } else { Apps(); Links(); }

        var command = Command(text);
        if (command is not null)
        {
            root.Children.Add(Heading("Befehl"));
            Register(root, LinkRow($"Ausführen: {text}", "\uE756", () => menu.Launch(() => command(false))), command);
        }

        var files = new StackPanel();
        root.Children.Add(files);
        if (host.Settings.Current.Integration.FileSearch && text.Length >= 2) SearchFiles(text, files, root);
        else if (_hits.Count == 0) root.Children.Add(Hint("Keine Treffer."));

        root.Children.Add(Heading("Weitersuchen"));
        Register(root, LinkRow($"„{text}“ in der Windows-Suche öffnen", "\uE721", () => menu.Launch(() => WindowsSearch(text))), _ => WindowsSearch(text));
        Highlight();
        return Ui.Scroll(root);
    }

    private static void WindowsSearch(string text) => Launcher.Open("ms-search:query=" + Uri.EscapeDataString(text), "Windows-Suche");

    private async void SearchFiles(string text, StackPanel target, StackPanel root)
    {
        var source = _fileSearch = new CancellationTokenSource();
        try
        {
            await Task.Delay(120, source.Token);
            var hits = await FileSearch.FindAsync(text, 6, source.Token);
            if (source.IsCancellationRequested) return;
            if (hits.Count == 0) { if (_hits.Count == 1) target.Children.Add(Hint("Keine Treffer.")); return; } // Übrig ist nur "Weitersuchen".
            target.Children.Add(Heading("Dateien"));
            foreach (var hit in hits)
            {
                var image = new Image { Width = 26, Height = 26 };
                IconService.Assign(image, host.Icons.GetAsync(hit.Path, 48));
                var row = Ui.Button(Ui.Row(13, image, Ui.Column(0, Ui.Text(hit.Name, 13), Ui.Text(Path.GetDirectoryName(hit.Path) ?? "", 11, "TextFaintBrush"))), () => menu.Launch(() => Launcher.Open(hit.Path, hit.Name)), "GhostButton");
                row.HorizontalContentAlignment = HorizontalAlignment.Left;
                row.MouseRightButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    var context = new ContextMenu();
                    context.Items.Add(Ui.MenuItem("Öffnen", "\uE8A7", () => menu.Launch(() => Launcher.Open(hit.Path, hit.Name))));
                    context.Items.Add(Ui.MenuItem("Dateipfad öffnen", "\uE838", () => menu.Launch(() => Launcher.Open("explorer.exe", hit.Name, $"/select,\"{hit.Path}\""))));
                    Ui.OpenMenu(context, row);
                };
                Register(target, row, _ => Launcher.Open(hit.Path, hit.Name), beforeLast: true);
            }
            Highlight();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("Dateisuche", ex); }
    }

    private void Register(Panel panel, Button row, Action<bool> open, bool beforeLast = false)
    {
        panel.Children.Add(row);
        var hit = new Hit(row, open);
        // Dateien kommen nach, stehen aber optisch vor "Weitersuchen". Die Pfeiltasten folgen der sichtbaren Reihenfolge.
        if (beforeLast && _hits.Count > 0) _hits.Insert(_hits.Count - 1, hit); else _hits.Add(hit);
    }

    /// <summary>Erkennt ausführbare Eingaben: vorhandene Pfade, Programme im Suchpfad und bekannte Adressarten.</summary>
    private static Action<bool>? Command(string text)
    {
        var expanded = Environment.ExpandEnvironmentVariables(text);
        if (File.Exists(expanded) || Directory.Exists(expanded)) return admin => Launcher.Open(expanded, text, asAdmin: admin);
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return _ => Launcher.Open(text);
        var split = expanded.IndexOf(' ');
        var name = split < 0 ? expanded : expanded[..split];
        var arguments = split < 0 ? null : expanded[(split + 1)..];
        if (name.Length < 2 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var folder in folders)
            foreach (var extension in Path.HasExtension(name) ? new[] { "" } : [".exe", ".msc", ".cpl", ".cmd", ".bat"])
            {
                string file;
                try { file = Path.Combine(folder.Trim('"'), name + extension); } catch (ArgumentException) { continue; }
                if (File.Exists(file)) return admin => Launcher.Open(file, name, arguments, admin);
            }
        return null;
    }

    public void MoveSelection(int by)
    {
        if (_hits.Count == 0) return;
        _selected = (_selected + by + _hits.Count) % _hits.Count;
        Highlight();
        _hits[_selected].Row.BringIntoView();
    }

    private void Highlight()
    {
        for (var i = 0; i < _hits.Count; i++)
        {
            if (i == _selected) _hits[i].Row.SetResourceReference(Control.BackgroundProperty, "AccentSoftBrush");
            else _hits[i].Row.Background = Brushes.Transparent;
        }
    }

    public void OpenSelection(bool asAdmin)
    {
        if (_selected >= _hits.Count) return;
        var hit = _hits[_selected];
        menu.Launch(() => hit.Open(asAdmin));
    }
}

public static class UserInfo
{
    [DllImport("secur32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetUserNameExW")]
    private static extern bool GetUserNameEx(int format, StringBuilder name, ref uint size);

    public static string DisplayName { get; } = ReadName();
    public static ImageSource? Picture { get; } = ReadPicture();

    private static string ReadName()
    {
        uint size = 256;
        var text = new StringBuilder((int)size);
        return GetUserNameEx(3 /* NameDisplay */, text, ref size) && text.Length > 0 ? text.ToString() : Environment.UserName is { Length: > 0 } user ? user : "Benutzer";
    }

    private static ImageSource? ReadPicture()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{WindowsIdentity.GetCurrent().User?.Value}");
            foreach (var name in new[] { "Image96", "Image192", "Image64" })
                if (key?.GetValue(name) is string path && File.Exists(path)) return IconService.LoadFile(path, 96);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        return null;
    }
}
