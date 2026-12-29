using System.Text.Json;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

public sealed class NotesWidget : Widget
{
    private readonly TextBox _box = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 13.5 };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(600) };

    protected override void Build()
    {
        _box.Res(StyleProperty, "PlainTextBox");
        _box.Text = Option("text");
        _box.TextChanged += (_, _) => { _save.Stop(); _save.Start(); };
        _box.LostFocus += (_, _) => Save();
        _save.Tick += (_, _) => Save();
        var hint = Ui.Text("Hier schreiben …", 13.5, "TextFaintBrush");
        hint.VerticalAlignment = VerticalAlignment.Top;
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(3, 0, 0, 0);
        void Hint() => hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _box.TextChanged += (_, _) => Hint();
        Hint();
        Rows(16, (Ui.Auto, Header("\uE70B", Option("title", "Notizen"))), (Ui.Star, new Grid { Margin = new Thickness(0, 10, 0, 0), Children = { hint, _box } }));
    }

    private void Save() { _save.Stop(); SetOption("text", _box.Text); }
    public override void Stop() => Save();

    public override void BuildConfig(Form form) => form.TextBox("Überschrift", null, () => Option("title", "Notizen"), v =>
    {
        SetOption("title", v);
        Children.RemoveAt(0);
        Children.Insert(0, Header("\uE70B", v));
    });
}

public sealed class TodoWidget : Widget
{
    public sealed class Item { public string Text { get; set; } = ""; public bool Done { get; set; } }

    private readonly StackPanel _list = new();
    private readonly TextBox _input = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
    private List<Item> _items = [];

    protected override void Build()
    {
        try { _items = JsonSerializer.Deserialize<List<Item>>(Option("items", "[]")) ?? []; }
        catch (JsonException ex) { Log.Warn("To-Do-Liste: " + ex.Message); }
        _input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _input.Visibility = Visibility.Collapsed; Render(); return; }
            if (e.Key != Key.Enter || _input.Text.Trim().Length == 0) return;
            _items.Add(new Item { Text = _input.Text.Trim() });
            _input.Clear();
            Save();
        };
        _input.LostKeyboardFocus += (_, _) =>
        {
            if (_input.Text.Length > 0) return;
            _input.Visibility = Visibility.Collapsed;
            if (_items.Count == 0) Render(); // Sonst verschwände das Häkchen, auf das gerade jemand klickt, vor dem Loslassen der Taste.
        };
        Rows(16,
            (Ui.Auto, Header("\uE73A", "To-Do", Ui.Icon("\uE74D", ClearDone, "Erledigte entfernen", 13, 30), Ui.Icon("\uE710", BeginAdd, "Aufgabe hinzufügen", 14, 30))),
            (Ui.Star, new Border { Margin = new Thickness(0, 10, 0, 0), Child = Ui.Scroll(_list) }), (Ui.Auto, _input));
        Render();
    }

    private void BeginAdd() { _input.Visibility = Visibility.Visible; Render(); _input.Focus(); }
    private void ClearDone() { if (_items.RemoveAll(i => i.Done) > 0) Save(); }
    private void Save() { SetOption("items", JsonSerializer.Serialize(_items)); Render(); }

    private void Render()
    {
        _list.Children.Clear();
        if (_items.Count == 0 && _input.Visibility != Visibility.Visible)
        {
            var empty = Ui.Button(Ui.Text("Erste Aufgabe hinzufügen", 13, "TextFaintBrush"), BeginAdd, "GhostButton");
            empty.HorizontalAlignment = HorizontalAlignment.Left;
            empty.Margin = new Thickness(-8, 0, 0, 0);
            _list.Children.Add(empty);
        }
        foreach (var item in _items)
        {
            var check = new CheckBox { IsChecked = item.Done }.Res(StyleProperty, "Check");
            check.Click += (_, _) => { item.Done = check.IsChecked == true; Save(); };
            var text = Ui.Text(item.Text, 13.5, item.Done ? "TextFaintBrush" : "TextBrush");
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(12, 0, 6, 0);
            if (item.Done) text.TextDecorations = TextDecorations.Strikethrough;
            var delete = Ui.Icon("\uE711", () => { _items.Remove(item); Save(); }, "Entfernen", 9, 22);
            delete.Opacity = 0;
            var row = Ui.Columns((Ui.Auto, check), (Ui.Star, text), (Ui.Auto, delete));
            row.Background = Brushes.Transparent;
            row.MinHeight = 32;
            row.MouseEnter += (_, _) => delete.Opacity = 0.8;
            row.MouseLeave += (_, _) => delete.Opacity = 0;
            _list.Children.Add(row);
        }
    }
}

/// <summary>Kachel mit Symbol und Name, für Schnellzugriff und Desktop-Dateien.</summary>
public static class FileTile
{
    public static Button Create(VortexHost app, string name, string shellPath, Action open)
    {
        var image = new Image { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        IconService.Assign(image, app.Icons.GetAsync(shellPath, 64));
        var label = Ui.Text(name, 11.5);
        label.TextAlignment = TextAlignment.Center;
        Ui.TwoLines(label);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var button = Ui.Button(Ui.Column(6, image, label), open, "GhostButton", name);
        button.Padding = new Thickness(4, 8, 4, 4);
        button.VerticalContentAlignment = VerticalAlignment.Top;
        return button;
    }
}

public sealed class QuickAccessWidget : Widget
{
    public sealed class Link { public string Name { get; set; } = ""; public string Path { get; set; } = ""; }

    private readonly TilePanel _tiles = new() { MinTileWidth = 88, TileHeight = 88 };
    private List<Link> _links = [];

    protected override void Build()
    {
        try { _links = JsonSerializer.Deserialize<List<Link>>(Option("links", "null")) ?? SystemLinks.Folders.Select(f => new Link { Name = f.Name, Path = f.Path }).ToList(); }
        catch (JsonException ex) { Log.Warn("Schnellzugriff: " + ex.Message); }
        var add = Ui.Icon("\uE710", () => { }, "Hinzufügen", 14, 30);
        add.Click += (_, _) => OpenAddMenu(add);
        Rows(16, (Ui.Auto, Header("\uE734", "Schnellzugriff", add)), (Ui.Star, new Border { Margin = new Thickness(-4, 8, -4, 0), Child = Ui.Scroll(_tiles) }));
        this.AllowDrop = true;
        Background = Brushes.Transparent;
        this.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            foreach (var file in files) Add(System.IO.Path.GetFileNameWithoutExtension(file), file);
        };
        Render();
    }

    private void OpenAddMenu(FrameworkElement owner)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.MenuItem("Ordner …", "\uE8B7", () => { var d = new OpenFolderDialog { Title = "Ordner auswählen" }; if (d.ShowDialog() == true) Add(System.IO.Path.GetFileName(d.FolderName.TrimEnd('\\')) is { Length: > 0 } n ? n : d.FolderName, d.FolderName); }));
        menu.Items.Add(Ui.MenuItem("Datei oder Programm …", "\uE8A5", () => { var d = new OpenFileDialog { Title = "Datei auswählen" }; if (d.ShowDialog() == true) Add(System.IO.Path.GetFileNameWithoutExtension(d.FileName), d.FileName); }));
        var apps = Ui.MenuItem("Installierte App", "\uECAA", null);
        foreach (var app in AppCatalog.Apps) apps.Items.Add(Ui.MenuItem(app.Name, null, () => Add(app.Name, app.ShellPath)));
        menu.Items.Add(apps);
        Ui.OpenMenu(menu, owner);
    }

    private void Add(string name, string path)
    {
        if (_links.Any(l => l.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        _links.Add(new Link { Name = name, Path = path });
        Save();
    }

    private void Save() { SetOption("links", JsonSerializer.Serialize(_links)); Render(); }

    private void Render()
    {
        _tiles.Children.Clear();
        foreach (var link in _links)
        {
            var tile = FileTile.Create(App, link.Name, link.Path, () => Launcher.Open(link.Path, link.Name));
            tile.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                var index = _links.IndexOf(link);
                var menu = new ContextMenu();
                menu.Items.Add(Ui.MenuItem("Öffnen", "\uE8A7", () => Launcher.Open(link.Path, link.Name)));
                menu.Items.Add(Ui.MenuItem("Umbenennen …", "\uE8AC", () => { if (VxDialog.Prompt("Umbenennen", "Anzeigename:", link.Name) is { } n) { link.Name = n; Save(); } }));
                menu.Items.Add(Ui.MenuItem("Nach vorn", "\uE76B", () => { _links.RemoveAt(index); _links.Insert(index - 1, link); Save(); }, enabled: index > 0));
                menu.Items.Add(Ui.MenuItem("Nach hinten", "\uE76C", () => { _links.RemoveAt(index); _links.Insert(index + 1, link); Save(); }, enabled: index < _links.Count - 1));
                menu.Items.Add(Ui.MenuItem("Aus Schnellzugriff entfernen", "\uE74D", () => { _links.Remove(link); Save(); }));
                Ui.OpenMenu(menu, tile);
            };
            _tiles.Children.Add(tile);
        }
    }

    public override void BuildConfig(Form form) => form.Button("Standardordner wiederherstellen", "Ersetzt die aktuelle Liste", "Zurücksetzen", () =>
    {
        _links = SystemLinks.Folders.Select(f => new Link { Name = f.Name, Path = f.Path }).ToList();
        Save();
    });
}

/// <summary>Zeigt die echten Dateien des Windows-Desktops, die VortexUI sonst verdecken würde.</summary>
public sealed class DesktopFilesWidget : Widget
{
    private readonly TilePanel _tiles = new() { MinTileWidth = 88, TileHeight = 88 };
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly DispatcherTimer _reload = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };

    private static readonly string[] Folders =
        [Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)];

    protected override void Build()
    {
        Rows(16, (Ui.Auto, Header("\uE8FC", "Desktop", Ui.Icon("\uE838", () => Launcher.Open("shell:Desktop"), "Ordner öffnen", 14, 30))), (Ui.Star, new Border { Margin = new Thickness(-4, 8, -4, 0), Child = Ui.Scroll(_tiles) }));
        _reload.Tick += (_, _) => { _reload.Stop(); Load(); };
    }

    public override void Start()
    {
        foreach (var folder in Folders.Where(Directory.Exists))
        {
            var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            void Changed(object s, FileSystemEventArgs e) => App.Ui(() => { _reload.Stop(); _reload.Start(); });
            watcher.Created += Changed; watcher.Deleted += Changed; watcher.Renamed += (s, e) => Changed(s, e);
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
        Load();
    }

    public override void Stop()
    {
        _reload.Stop();
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }

    private async void Load()
    {
        try
        {
            var entries = await Task.Run(() => Folders.Where(Directory.Exists)
                .SelectMany(f => new DirectoryInfo(f).EnumerateFileSystemInfos())
                .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderByDescending(f => f is DirectoryInfo).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(f => (Name: f.Extension.ToLowerInvariant() is ".lnk" or ".url" ? System.IO.Path.GetFileNameWithoutExtension(f.Name) : f.Name, f.FullName)).ToList());
            _tiles.Children.Clear();
            _tiles.Children.Add(FileTile.Create(App, "Papierkorb", "shell:RecycleBinFolder", () => Launcher.Open("shell:RecycleBinFolder")));
            foreach (var (name, path) in entries)
            {
                var tile = FileTile.Create(App, name, path, () => Launcher.Open(path, name));
                tile.MouseRightButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    var menu = new ContextMenu();
                    menu.Items.Add(Ui.MenuItem("Öffnen", "\uE8A7", () => Launcher.Open(path, name)));
                    menu.Items.Add(Ui.MenuItem($"Im {Os.Files} anzeigen", "\uE838", () => Launcher.Open("explorer.exe", name, $"/select,\"{path}\"")));
                    Ui.OpenMenu(menu, tile);
                };
                _tiles.Children.Add(tile);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Desktop-Dateien: " + ex.Message); }
    }
}
