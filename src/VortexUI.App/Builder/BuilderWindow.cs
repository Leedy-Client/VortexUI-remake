using System.Text.Json;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>Visueller Baukasten für eigene Widgets: links Bausteine und Ebenen, in der Mitte die Fläche, rechts die Eigenschaften.</summary>
public sealed class BuilderWindow : Window
{
    private readonly VortexHost _host;
    private readonly BuilderCanvas _canvas;
    private readonly BuilderInspector _inspector;
    private readonly StackPanel _layers = new();
    private readonly TextBox _name = new() { Width = 230, Height = 34, Padding = new Thickness(11, 0, 11, 0), VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 80 };
    private readonly TextBlock _zoom = Ui.Text("", 12, "TextDimBrush");
    private readonly TextBlock _state = Ui.Text("", 12, "TextFaintBrush");
    private readonly List<CustomWidget> _undo = [], _redo = [];
    private readonly Button _undoButton, _redoButton;
    private CustomWidget _widget, _committed;
    private string _saved, _lastKey = "";
    private long _lastCommit;
    private List<CustomElement> _clipboard = [];
    private bool _force;

    public CustomWidget Widget => _widget;
    /// <summary>Eine nur geöffnete, unveränderte Vorlage gilt nicht als Änderung.</summary>
    private bool Unsaved => Dirty && (_saved.Length > 0 || _undo.Count > 0);
    private bool Dirty => JsonSerializer.Serialize(_widget) != _saved;

    public BuilderWindow(VortexHost host, CustomWidget widget, bool isNew)
    {
        _host = host;
        _widget = widget.Clone(newId: false);
        _committed = _widget.Clone(newId: false);
        _saved = isNew ? "" : JsonSerializer.Serialize(_widget);
        Title = "Widget-Builder";
        Icon = AppFiles.WindowIcon;
        (Width, Height, MinWidth, MinHeight) = (Math.Min(1320, SystemParameters.WorkArea.Width - 40), Math.Min(840, SystemParameters.WorkArea.Height - 40), 980, 600);
        (WindowStartupLocation, WindowStyle, Background) = (WindowStartupLocation.CenterScreen, WindowStyle.None, ThemeService.Solid(host.Theme.Panel));
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            int round = 2, dark = 1;
            Native.DwmSetWindowAttribute(handle, 33, ref round, 4);
            Native.DwmSetWindowAttribute(handle, 20, ref dark, 4);
        };

        _canvas = new BuilderCanvas(host, _widget);
        _inspector = new BuilderInspector(host, this);
        _undoButton = Ui.Icon("\uE7A7", Undo, $"Rückgängig ({Os.Control}+Z)", 14, 34);
        _redoButton = Ui.Icon("\uE7A6", Redo, $"Wiederholen ({Os.Control}+Y)", 14, 34);
        Content = Build();
        _canvas.SelectionChanged += () => { RefreshLayers(); _inspector.Show(_widget, [.. _canvas.Selected]); };
        _canvas.Editing += () => _inspector.UpdateNumbers();
        _canvas.Edited += () => Commit("");
        _canvas.Activated += _ => _inspector.FocusText();
        _canvas.Dropped += OnDropped;
        _canvas.ZoomChanged += () => _zoom.Text = $"{_canvas.Zoom * 100:0} %";
        this.PreviewKeyDown += OnKey;
        host.Steam.Acquire(); // Für die Spieleauswahl bei der Aktion "Steam-Spiel starten".
        Closed += (_, _) => { host.Steam.Release(); host.CustomWidgets.RemoveUnusedImages(); };
        RefreshAll();
    }

    // ---------------------------------------------------------------- Aufbau

    private UIElement Build()
    {
        T Live<T>(T element) where T : FrameworkElement { WindowChrome.SetIsHitTestVisibleInChrome(element, true); element.VerticalAlignment = VerticalAlignment.Center; return element; }

        _name.Text = _widget.Name;
        System.Windows.Automation.AutomationProperties.SetName(_name, "Name des Widgets");
        _name.LostFocus += (_, _) => Rename();
        _name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Rename(); _canvas.Focus(); } };
        var left = Ui.Row(10, Ui.Logo(28), Ui.Text("Widget-Builder", 15, weight: FontWeights.SemiBold), Live(_name).With(n => n.Margin = new Thickness(16, 0, 0, 0)), _state);
        left.Margin = new Thickness(16, 0, 0, 0);
        var right = Ui.Row(4, Live(_undoButton), Live(_redoButton),
            Live(Ui.Icon("\uE71F", () => _canvas.SetZoom(_canvas.Zoom / 1.2), "Kleiner", 13, 34)).With(b => b.Margin = new Thickness(12, 0, 0, 0)), _zoom, Live(Ui.Icon("\uE8A3", () => _canvas.SetZoom(_canvas.Zoom * 1.2), "Größer", 13, 34)),
            Live(Ui.Icon("\uE9A6", () => _canvas.SetZoom(1, automatic: true), "Einpassen", 13, 34)),
            Live(Ui.Button("Auf den Desktop", PlaceOnDesktop)).With(b => { b.Margin = new Thickness(14, 0, 4, 0); b.Height = 34; b.Padding = new Thickness(14, 0, 14, 0); }), Live(Ui.Button("Speichern", () => Save(), "AccentButton", "Speichern")).With(b => { b.Height = 34; b.Padding = new Thickness(16, 0, 16, 0); }));
        if (!Os.IsMac)
        {
            right.Children.Add(Live(Ui.Icon("\uE921", () => WindowState = WindowState.Minimized, "Minimieren", 10, 36)).With(b => b.Margin = new Thickness(12, 0, 0, 0)));
            right.Children.Add(Live(Ui.Icon("\uE922", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, "Maximieren", 10, 36)));
            right.Children.Add(Live(Ui.Icon("\uE8BB", Close, "Schließen", 10, 36)));
        }
        _zoom.Width = 44;
        _zoom.TextAlignment = TextAlignment.Center;
        right.Margin = new Thickness(0, 0, 8, 0);
        var bar = Ui.Columns((Ui.Star, left), (Ui.Auto, right));
        bar.Height = 52;

        var palette = new TilePanel { MinTileWidth = 86, TileHeight = 66, Gap = 6 };
        foreach (var (id, name, hint, glyph, _) in WidgetTemplates.Elements) palette.Children.Add(PaletteTile(id, name, hint, glyph));
        var side = new DockPanel { Width = 214, Margin = new Thickness(14, 4, 12, 14) };
        side.Children.Add(Section("Bausteine").Dock(Dock.Top));
        side.Children.Add(palette.Dock(Dock.Top));
        var tip = Ui.Text($"Klicken oder auf die Fläche ziehen. Bilder, Dateien und Links gehen auch direkt aus {Os.Files} und Browser.", 11.5, "TextFaintBrush");
        (tip.TextWrapping, tip.Margin) = (TextWrapping.Wrap, new Thickness(2, 8, 0, 4));
        side.Children.Add(tip.Dock(Dock.Top));
        side.Children.Add(Section("Ebenen").Dock(Dock.Top));
        side.Children.Add(Ui.Scroll(_layers));

        var frame = new Border { Child = _canvas, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 14) }.Res(Border.BorderBrushProperty, "CardStrokeBrush");
        var body = Ui.Columns((Ui.Auto, side), (Ui.Star, frame), (new GridLength(326), _inspector));
        var root = new DockPanel();
        root.Children.Add(bar.Dock(Dock.Top));
        root.Children.Add(body);
        // Unter Windows ragt ein maximiertes Fenster sieben Punkte über den Rand. Auf dem Mac liegt oben die Titelzeile von macOS.
        StateChanged += (_, _) => root.Margin = new Thickness(WindowState == WindowState.Maximized && !Os.IsMac ? 7 : 0);
        return Os.IsMac ? new Border { Child = root, Padding = new Thickness(0, 24, 0, 0) } : root;
    }

    private static TextBlock Section(string name) => Ui.Text(name, 12.5, "TextDimBrush", FontWeights.SemiBold).With(t => t.Margin = new Thickness(2, 8, 0, 8));

    private Button PaletteTile(string id, string name, string hint, string glyph)
    {
        var label = Ui.Text(name, 11.5);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = Ui.Button(Ui.Column(6, Ui.Glyph(glyph, 18, "AccentBrightBrush"), label), () => AddElement(id, null), "CardButton", name);
        (tile.Padding, tile.ToolTip) = (new Thickness(4), hint);
        Point? press = null;
        tile.PreviewMouseLeftButtonDown += (_, e) => press = e.GetPosition(this);
        tile.PreviewMouseLeftButtonUp += (_, _) => press = null;
        tile.PreviewMouseMove += (_, e) =>
        {
            if (press is not { } start || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - start).Length < 6) return;
            press = null;
            tile.ReleaseMouseCapture();
            DragDrop.DoDragDrop(tile, new DataObject(BuilderCanvas.PaletteFormat, id), DragDropEffects.Copy);
        };
        return tile;
    }

    // ---------------------------------------------------------------- Inhalte hinzufügen

    private void AddElement(string id, Point? center)
    {
        var item = WidgetTemplates.Elements.FirstOrDefault(x => x.Id == id);
        if (item.Create is null) return;
        var element = item.Create();
        if (element.Kind == ElementKind.Image)
        {
            if (Form.PickImage(this) is not { } file || _host.CustomWidgets.AddImage(file) is not { } name) return;
            ApplyImage(element, name, 160);
        }
        Insert(element, center);
    }

    /// <summary>Setzt ein Bild und passt die Fläche an sein Seitenverhältnis an.</summary>
    private void ApplyImage(CustomElement element, string name, double size)
    {
        element.Image = name;
        if (_host.CustomWidgets.GetImage(name) is not { Width: > 0, Height: > 0 } image) return;
        var scale = size / Math.Max(image.Width, image.Height);
        (element.Width, element.Height) = (Math.Max(12, Math.Round(image.Width * scale)), Math.Max(12, Math.Round(image.Height * scale)));
    }

    private void Insert(CustomElement element, Point? center)
    {
        var count = _widget.Elements.Count;
        var p = center ?? new Point(_widget.Width / 2 + count % 5 * 8, _widget.Height / 2 + count % 5 * 8);
        (element.X, element.Y) = (Math.Round(p.X - element.Width / 2), Math.Round(p.Y - element.Height / 2));
        _widget.Elements.Add(element);
        _canvas.Render();
        _canvas.Select(element.Id);
        Commit("");
        _canvas.Focus();
    }

    private async void OnDropped(IDataObject data, Point at)
    {
        if (data.GetData(BuilderCanvas.PaletteFormat) is string id) { AddElement(id, at); return; }
        if (data.GetData(DataFormats.FileDrop) is string[] files)
        {
            var offset = 0;
            foreach (var file in files.Take(12))
            {
                var spot = new Point(at.X + offset, at.Y + offset);
                offset += 18;
                if (WallpaperService.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()) && _host.CustomWidgets.AddImage(file) is { } name)
                {
                    var picture = new CustomElement { Kind = ElementKind.Image, Radius = 14 };
                    ApplyImage(picture, name, 160);
                    Insert(picture, spot);
                }
                else await InsertFile(file, spot);
            }
            return;
        }
        if (data.GetData(DataFormats.UnicodeText) is not string { Length: > 0 } text) return;
        text = text.Trim();
        if (WebAddress.LooksLikeUrl(text) && WebAddress.Parse(text.Split('\n')[0], out _) is { } address)
            Insert(new CustomElement { Kind = ElementKind.Button, Text = address.Host, Glyph = "\uE774", Width = 170, Height = 42, FontSize = 14, Radius = 12, Action = ElementAction.OpenUrl, Target = address.Uri.AbsoluteUri }, at);
        else Insert(new CustomElement { Kind = ElementKind.Text, Text = text[..Math.Min(text.Length, 2000)], Width = 240, Height = 80, FontSize = 14 }, at);
    }

    private async Task InsertFile(string file, Point at)
    {
        var element = new CustomElement { Kind = ElementKind.Button, Text = Path.GetFileNameWithoutExtension(file), Glyph = Directory.Exists(file) ? "\uE8B7" : "\uE8A5", Width = 170, Height = 44, FontSize = 14, Radius = 12, Action = ElementAction.OpenPath, Target = file };
        if (Path.GetExtension(file).Equals(".url", StringComparison.OrdinalIgnoreCase) && File.ReadLines(file).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) is { } line && WebAddress.Parse(line[4..], out _) is { } address)
            (element.Action, element.Target, element.Glyph) = (ElementAction.OpenUrl, address.Uri.AbsoluteUri, "\uE774");
        else if (await _host.Icons.GetAsync(file, 96) is BitmapSource icon && _host.CustomWidgets.AddImage(icon) is { } name) element.Image = name;
        Insert(element, at);
    }

    // ---------------------------------------------------------------- Änderungen

    /// <summary>Hält den Stand für "Rückgängig" fest. Gleiche Schlüssel kurz hintereinander zählen als eine Änderung.</summary>
    public void Commit(string key)
    {
        var now = Environment.TickCount64;
        if (key.Length == 0 || key != _lastKey || now - _lastCommit > 900)
        {
            _undo.Add(_committed);
            if (_undo.Count > 80) _undo.RemoveAt(0);
            _redo.Clear();
        }
        (_lastKey, _lastCommit) = (key, now);
        _committed = _widget.Clone(newId: false);
        if (key.Length == 0) _inspector.Show(_widget, [.. _canvas.Selected]);
        RefreshLayers();
        RefreshState();
    }

    /// <summary>Änderung aus dem Eigenschaftenbereich.</summary>
    public void Apply(string key) { _canvas.Render(); Commit(key); }

    private void Undo() => Travel(_undo, _redo);
    private void Redo() => Travel(_redo, _undo);

    private void Travel(List<CustomWidget> from, List<CustomWidget> to)
    {
        if (from.Count == 0) return;
        to.Add(_committed);
        _widget = from[^1].Clone(newId: false);
        from.RemoveAt(from.Count - 1);
        _committed = _widget.Clone(newId: false);
        _lastKey = "";
        RefreshAll();
    }

    private void RefreshAll()
    {
        _canvas.Show(_widget);
        _name.Text = _widget.Name;
        _inspector.Show(_widget, [.. _canvas.Selected]);
        RefreshLayers();
        RefreshState();
    }

    private void RefreshState()
    {
        _undoButton.IsEnabled = _undo.Count > 0;
        _redoButton.IsEnabled = _redo.Count > 0;
        _state.Text = Dirty ? "Nicht gespeichert" : "Gespeichert";
    }

    private void Rename()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0) { _name.Text = _widget.Name; return; }
        if (name == _widget.Name) return;
        _widget.Name = name;
        Commit("name");
    }

    // ---------------------------------------------------------------- Ebenen

    private static string Describe(CustomElement e) => e.Kind switch
    {
        ElementKind.Value => LiveValues.All.FirstOrDefault(v => v.Id == e.Value).Name ?? "Live-Wert",
        ElementKind.Image => "Bild", ElementKind.Icon => "Symbol",
        ElementKind.Shape => e.Shape switch { ShapeKind.Ellipse => "Kreis", ShapeKind.Line => "Linie", _ => "Fläche" },
        _ => e.Text.Trim().Length > 0 ? e.Text.Trim().Split('\n')[0] : e.Kind == ElementKind.Button ? "Schaltfläche" : "Text",
    };

    private void RefreshLayers()
    {
        _layers.Children.Clear();
        foreach (var e in Enumerable.Reverse(_widget.Elements))
        {
            var glyph = e.Kind switch { ElementKind.Text => "\uE8D2", ElementKind.Image => "\uE8B9", ElementKind.Button => "\uE7C9", ElementKind.Icon => "\uE734", ElementKind.Value => "\uE9D9", _ => e.Shape switch { ShapeKind.Ellipse => "\uEA3A", ShapeKind.Line => "\uE738", _ => "\uE739" } };
            var name = Ui.Text(Describe(e), 12.5);
            name.Margin = new Thickness(10, 0, 4, 0);
            var row = Ui.Button(Ui.Columns((Ui.Auto, Ui.Glyph(glyph, 13, "TextDimBrush")), (Ui.Star, name)), () => { _canvas.Select(e.Id); _canvas.Focus(); }, "GhostButton", "Ebene " + Describe(e));
            (row.HorizontalContentAlignment, row.Padding, row.ToolTip) = (HorizontalAlignment.Stretch, new Thickness(9, 6, 6, 6), null);
            if (_canvas.Selection.Contains(e.Id)) row.Res(BackgroundProperty, "AccentSoftBrush");
            _layers.Children.Add(row);
        }
        if (_widget.Elements.Count == 0) _layers.Children.Add(Ui.Text("Noch nichts auf der Fläche", 12, "TextFaintBrush").With(t => t.Margin = new Thickness(4, 2, 0, 0)));
    }

    public void MoveLayer(int step)
    {
        var chosen = _canvas.Selected.ToList();
        if (step == int.MaxValue) { _widget.Elements.RemoveAll(chosen.Contains); _widget.Elements.AddRange(chosen); }
        else if (step == int.MinValue) { _widget.Elements.RemoveAll(chosen.Contains); _widget.Elements.InsertRange(0, chosen); }
        else foreach (var e in step > 0 ? Enumerable.Reverse(chosen) : chosen)
        {
            int index = _widget.Elements.IndexOf(e), target = Math.Clamp(index + step, 0, _widget.Elements.Count - 1);
            _widget.Elements.RemoveAt(index);
            _widget.Elements.Insert(target, e);
        }
        Apply("");
    }

    /// <summary>Richtet die Auswahl an der Fläche aus. x und y: 0 = Anfang, 0,5 = Mitte, 1 = Ende.</summary>
    public void Align(double? x, double? y)
    {
        var chosen = _canvas.Selected.ToList();
        if (chosen.Count == 0) return;
        double l = chosen.Min(e => e.X), t = chosen.Min(e => e.Y), w = chosen.Max(e => e.X + e.Width) - l, h = chosen.Max(e => e.Y + e.Height) - t;
        foreach (var e in chosen)
        {
            if (x is { } ax) e.X = Math.Round(e.X - l + (_widget.Width - w) * ax, 1);
            if (y is { } ay) e.Y = Math.Round(e.Y - t + (_widget.Height - h) * ay, 1);
        }
        Apply("");
    }

    public void DeleteSelection()
    {
        if (_canvas.Selection.Count == 0) return;
        _widget.Elements.RemoveAll(e => _canvas.Selection.Contains(e.Id));
        _canvas.Select();
        Apply("");
    }

    public void DuplicateSelection() => Paste([.. _canvas.Selected.Select(e => e.Clone())]);

    private void Paste(List<CustomElement> items)
    {
        if (items.Count == 0) return;
        var copies = items.Select(e => e.Clone()).ToList();
        foreach (var e in copies) (e.X, e.Y) = (e.X + 14, e.Y + 14);
        _widget.Elements.AddRange(copies);
        _canvas.Render();
        _canvas.Select([.. copies.Select(e => e.Id)]);
        Commit("");
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(Ui.Command);
        if (ctrl && e.Key == Key.S) { Rename(); Save(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox or ComboBox or Slider) return; // Beim Tippen gelten die Tasten dem Eingabefeld.
        if (ctrl && e.Key == Key.Y || ctrl && e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Redo();
        else if (ctrl && e.Key == Key.Z) Undo();
        else if (ctrl && e.Key == Key.C) _clipboard = [.. _canvas.Selected.Select(x => x.Clone())];
        else if (ctrl && e.Key == Key.X) { _clipboard = [.. _canvas.Selected.Select(x => x.Clone())]; DeleteSelection(); }
        else if (ctrl && e.Key == Key.V) { Paste(_clipboard); _clipboard = [.. _canvas.Selected.Select(x => x.Clone())]; }
        else if (ctrl && e.Key == Key.D) DuplicateSelection();
        else if (ctrl && e.Key == Key.A) _canvas.Select([.. _widget.Elements.Select(x => x.Id)]);
        else if (e.Key is Key.Delete or Key.Back) DeleteSelection();
        else if (e.Key == Key.Escape && _canvas.Selection.Count > 0) _canvas.Select();
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && _canvas.Selection.Count > 0)
        {
            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            foreach (var x in _canvas.Selected)
                (x.X, x.Y) = (x.X + (e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0), x.Y + (e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0));
            Apply("tasten");
            _inspector.UpdateNumbers();
        }
        else return;
        e.Handled = true;
    }

    // ---------------------------------------------------------------- Speichern und Schließen

    private bool Save()
    {
        if (!_host.CustomWidgets.Save(_widget.Clone(newId: false))) { VxDialog.Info("Speichern fehlgeschlagen", "Das Widget ließ sich nicht auf die Festplatte schreiben. Einzelheiten stehen im Protokoll."); return false; }
        _saved = JsonSerializer.Serialize(_widget);
        RefreshState();
        return true;
    }

    private void PlaceOnDesktop()
    {
        if (Dirty && !Save()) return;
        if (_host.Settings.Layouts.Active.Widgets.Any(w => w.Type == WidgetRegistry.Custom.Type && w.Options.GetValueOrDefault("id") == _widget.Id && w.Visible)) { _state.Text = "Liegt schon auf dem Desktop"; return; }
        _host.Desktop.AddWidget(WidgetRegistry.ForCustom(_widget));
        _state.Text = "Auf dem Desktop abgelegt";
    }

    /// <summary>Schließt ohne Rückfrage, z. B. beim Beenden von VortexUI. Ungespeicherte Änderungen werden dabei gesichert.</summary>
    public void CloseForGood()
    {
        if (Unsaved && _widget.Elements.Count > 0) Save();
        _force = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_force || !Unsaved || _saved.Length == 0 && _widget.Elements.Count == 0) return;
        switch (VxDialog.Choose("Änderungen speichern?", $"„{_widget.Name}“ hat Änderungen, die noch nicht gespeichert sind.", ("Zurück", "CardButton"), ("Verwerfen", "CardButton"), ("Speichern", "AccentButton")))
        {
            case 1: return;
            case 2 when Save(): return;
            default: e.Cancel = true; return;
        }
    }

    public void Present()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        WindowActions.ForceForeground(new WindowInteropHelper(this).Handle);
        Activate();
        _canvas.Focus();
    }

    // ---------------------------------------------------------------- Austausch

    public static void Export(VortexHost host, CustomWidget widget, Window? owner)
    {
        var name = string.Concat(widget.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dialog = new SaveFileDialog { Title = "Widget exportieren", Filter = "VortexUI-Widget|*.vxwidget", FileName = name + ".vxwidget" };
        if (dialog.ShowDialog(owner) != true) return;
        try
        {
            host.CustomWidgets.Export(widget, dialog.FileName);
            var links = widget.ExternalTargets.ToList();
            if (links.Count == 0) VxDialog.Info("Widget exportiert", "Die Datei enthält das Widget und seine Bilder.");
            else VxDialog.ConfirmList("Widget exportiert", "Die Datei enthält das Widget, seine Bilder und diese Ziele. Prüfe vor dem Weitergeben, ob etwas Persönliches dabei ist:", links, "OK", cancel: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { VxDialog.Info("Export fehlgeschlagen", ex.Message); }
    }

    public static CustomWidget? Import(VortexHost host, Window? owner)
    {
        var dialog = new OpenFileDialog { Title = "Widget importieren", Filter = "VortexUI-Widget|*.vxwidget" };
        return dialog.ShowDialog(owner) == true ? ImportFile(host, dialog.FileName) : null;
    }

    public static CustomWidget? ImportFile(VortexHost host, string path)
    {
        try
        {
            var package = CustomWidgetStore.Read(path);
            var links = package.Widget!.ExternalTargets.ToList();
            var text = $"„{package.Widget.Name}“ mit {package.Widget.Elements.Count} Elementen." + (links.Count == 0 ? "" : "\n\nSchaltflächen darin öffnen diese Ziele. Übernimm das Widget nur, wenn du ihnen vertraust:");
            return VxDialog.ConfirmList("Widget übernehmen?", text, links, "Übernehmen") ? host.CustomWidgets.Accept(package) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { VxDialog.Info("Import nicht möglich", ex.Message); return null; }
    }
}
