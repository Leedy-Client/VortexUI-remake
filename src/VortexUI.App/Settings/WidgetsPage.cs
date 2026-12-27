using System.Globalization;

namespace VortexUI.App;

public sealed partial class SettingsPages
{
    private string _query = "";
    private WidgetCategory? _category;
    private bool _placed;

    // ---------------------------------------------------------------- Bibliothek

    private UIElement Widgets()
    {
        var layouts = host.Settings.Layouts;
        var root = new StackPanel { Margin = new Thickness(0, 0, 10, 20) };
        root.Children.Add(Ui.Text("Widgets", 26, weight: FontWeights.SemiBold));
        root.Children.Add(Ui.Text($"Aktuelles Layout: {layouts.Active.Name}", 13, "TextDimBrush").With(t => t.Margin = new Thickness(0, 4, 0, 14)));

        var tabs = Segments([(false, "Bibliothek"), (true, $"Auf dem Desktop ({layouts.Active.Widgets.Count})")], _placed, v => { _placed = v; window.Reload(); });
        root.Children.Add(tabs);
        root.Children.Add(_placed ? Placed() : Library());
        return root;
    }

    private static int _group;

    private static Border Segments<T>(IReadOnlyList<(T Value, string Name)> options, T current, Action<T> set)
    {
        var panel = new WrapPanel();
        var group = $"bib{_group++}";
        foreach (var (value, name) in options)
        {
            var button = new RadioButton { Content = name, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(value, current) }.Res(FrameworkElement.StyleProperty, "Segment");
            button.Checked += (_, _) => set(value);
            panel.Children.Add(button);
        }
        return new Border { Child = panel, Padding = new Thickness(3), CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Left }.Res(Border.BackgroundProperty, "CardBrush");
    }

    private UIElement Library()
    {
        var box = new TextBox { Text = _query, MinWidth = 260, Padding = new Thickness(36, 8, 10, 8) };
        System.Windows.Automation.AutomationProperties.SetName(box, "Widget suchen");
        var search = Ui.WithHint(box, "Widget suchen, z. B. Spotify, Timer, Spiel");
        search.Children.OfType<TextBlock>().First().Margin = new Thickness(39, 0, 8, 0);
        var lens = Ui.Glyph("\uE721", 14, "TextFaintBrush");
        (lens.HorizontalAlignment, lens.Margin, lens.IsHitTestVisible) = (HorizontalAlignment.Left, new Thickness(13, 0, 0, 0), false);
        search.Children.Add(lens);
        search.Margin = new Thickness(0, 14, 0, 10);

        var results = new StackPanel();
        var chips = Segments<WidgetCategory?>([(null, "Alle"), .. Enum.GetValues<WidgetCategory>().Select(c => ((WidgetCategory?)c, WidgetRegistry.CategoryName(c)))], _category, v => { _category = v; Fill(); });
        void Fill()
        {
            results.Children.Clear();
            var found = WidgetRegistry.Library(host).Where(i => (_category is null || i.Category == _category) && Matches(i, _query)).ToList();
            foreach (var group in found.GroupBy(i => i.Category).OrderBy(g => g.Key))
            {
                results.Children.Add(Ui.Text(WidgetRegistry.CategoryName(group.Key), 13, "TextDimBrush", FontWeights.SemiBold).With(t => t.Margin = new Thickness(2, 18, 0, 8)));
                var tiles = new TilePanel { MinTileWidth = 236, TileHeight = 78, Gap = 8 };
                foreach (var info in group) tiles.Children.Add(LibraryCard(info));
                if (group.Key == WidgetCategory.Creative && _query.Trim().Length == 0)
                    tiles.Children.Add(LibraryCard("\uE710", "Eigenes Widget bauen", "Mit dem visuellen Baukasten, ohne Programmieren", "Baukasten öffnen", () => window.Navigate("builder")));
                results.Children.Add(tiles);
            }
            if (found.Count == 0)
            {
                var none = Ui.Column(10, Ui.Glyph("\uE721", 26, "TextFaintBrush"), Ui.Text($"Kein Widget passt zu „{_query.Trim()}“.", 13.5, "TextDimBrush").With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
                var build = Ui.Button("Selbst bauen", () => window.Navigate("builder"), "AccentButton");
                (build.HorizontalAlignment, build.Margin) = (HorizontalAlignment.Center, new Thickness(0, 8, 0, 0));
                none.Children.Add(build);
                none.Margin = new Thickness(0, 50, 0, 0);
                results.Children.Add(none);
            }
        }
        box.TextChanged += (_, _) => { _query = box.Text; Fill(); };
        Fill();
        return Ui.Column(0, search, chips, results);
    }

    private static bool Matches(WidgetInfo info, string query)
    {
        var text = $"{info.Name} {info.Description} {info.Keywords} {WidgetRegistry.CategoryName(info.Category)}";
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
    }

    private Button LibraryCard(WidgetInfo info) => LibraryCard(info.Glyph, info.Name, info.Description, $"{info.Name} hinzufügen", () =>
    {
        host.Desktop.AddWidget(info);
        host.Desktop.ShowToast($"{info.Name} hinzugefügt");
    });

    private static Button LibraryCard(string glyph, string name, string hint, string tip, Action click)
    {
        var badge = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(12), Child = Ui.Glyph(glyph, 18) }.Res(Border.BackgroundProperty, "AccentGradient");
        ((TextBlock)badge.Child).Foreground = Brushes.White;
        var description = Ui.Text(hint, 11.5, "TextFaintBrush");
        (description.TextWrapping, description.MaxHeight) = (TextWrapping.Wrap, 32);
        var text = Ui.Column(1, Ui.Text(name, 13.5, weight: FontWeights.SemiBold), description);
        (text.VerticalAlignment, text.Margin) = (VerticalAlignment.Center, new Thickness(13, 0, 8, 0));
        var card = Ui.Button(Ui.Columns((Ui.Auto, badge), (Ui.Star, text), (Ui.Auto, Ui.Glyph("\uE710", 13, "AccentBrightBrush"))), click, "CardButton", tip);
        card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return card;
    }

    // ---------------------------------------------------------------- Auf dem Desktop

    private UIElement Placed()
    {
        var active = host.Settings.Layouts.Active;
        var form = new Form();
        form.Root.Margin = new Thickness(0);
        form.Group();
        if (active.Widgets.Count == 0) form.Info("Dieses Layout ist leer. Wähle in der Bibliothek ein Widget aus.");
        foreach (var widget in active.Widgets.ToList())
        {
            if (WidgetRegistry.For(host, widget) is not { } info) continue;
            var shown = new CheckBox { IsChecked = widget.Visible, ToolTip = "Anzeigen", VerticalAlignment = VerticalAlignment.Center }.Res(FrameworkElement.StyleProperty, "Switch");
            shown.Click += (_, _) => host.Desktop.SetVisible(widget, shown.IsChecked == true);
            var configure = Ui.Icon("\uE713", () => host.Desktop.FindHost(widget.Id)?.Configure(), "Konfigurieren", 14, 34);
            configure.IsEnabled = host.Desktop.FindHost(widget.Id) is not null;
            var name = widget.Options.GetValueOrDefault("name") is { Length: > 0 } own && own != info.Name ? $"{info.Name}: {own}" : info.Name;
            form.Row(name, widget.Visible ? $"{WidgetRegistry.CategoryName(info.Category)}, {widget.Width:0} × {widget.Height:0}" : "Ausgeblendet", Ui.Row(6, configure, Ui.Icon("\uE74D", () => host.Desktop.RemoveWidget(widget), "Entfernen", 14, 34), shown));
        }
        if (host.HasDesktop) form.Button("Anordnen", "Verschieben und skalieren direkt auf dem Desktop", "Desktop bearbeiten", () => { window.WindowState = WindowState.Minimized; host.Desktop.SetEditMode(true); });
        return form.Root;
    }

    // ---------------------------------------------------------------- Eigene Widgets

    private UIElement Builder()
    {
        var root = new StackPanel { Margin = new Thickness(0, 0, 10, 20) };
        var title = Ui.Column(4, Ui.Text("Eigene Widgets", 26, weight: FontWeights.SemiBold), Ui.Text("Baue Widgets aus Texten, Bildern, Schaltflächen und Live-Werten.", 13, "TextDimBrush"));
        var import = Ui.Button("Importieren …", () => { if (BuilderWindow.Import(host, window) is not null) window.Reload(); });
        import.VerticalAlignment = VerticalAlignment.Bottom;
        root.Children.Add(Ui.Columns((Ui.Star, title), (Ui.Auto, import)));

        root.Children.Add(Ui.Text("Neu beginnen", 13, "TextDimBrush", FontWeights.SemiBold).With(t => t.Margin = new Thickness(2, 22, 0, 8)));
        var templates = new TilePanel { MinTileWidth = 168, TileHeight = 156, Gap = 10 };
        foreach (var (name, hint, create) in WidgetTemplates.All)
        {
            var sample = create();
            var text = Ui.Column(0, Ui.Text(name, 13, weight: FontWeights.SemiBold), Ui.Text(hint, 11.5, "TextFaintBrush"));
            text.Margin = new Thickness(2, 8, 0, 0);
            UIElement picture = sample.Elements.Count > 0 ? Thumbnail(sample, 88) : new Border { Height = 88, CornerRadius = new CornerRadius(10), Child = Ui.Glyph("\uE710", 26, "AccentBrightBrush") }.Res(Border.BackgroundProperty, "CardBrush");
            var card = Ui.Button(Ui.Column(0, picture, text), () => host.OpenBuilder(create(), isNew: true), "CardButton", $"Vorlage {name}");
            (card.HorizontalContentAlignment, card.Padding) = (HorizontalAlignment.Stretch, new Thickness(10));
            templates.Children.Add(card);
        }
        root.Children.Add(templates);

        root.Children.Add(Ui.Text("Deine Widgets", 13, "TextDimBrush", FontWeights.SemiBold).With(t => t.Margin = new Thickness(2, 24, 0, 8)));
        var all = host.CustomWidgets.All;
        if (all.Count == 0)
        {
            var empty = Ui.Text("Noch keine gespeichert. Wähle oben eine Vorlage oder die leere Fläche.", 13, "TextDimBrush");
            root.Children.Add(Ui.Card(empty));
            return root;
        }
        var own = new TilePanel { MinTileWidth = 250, TileHeight = 232, Gap = 10 };
        foreach (var widget in all.ToList())
        {
            var tools = Ui.Row(2, Ui.Icon("\uE70F", () => host.OpenBuilder(widget), "Bearbeiten", 14, 32), Ui.Icon("\uE8C8", () => { if (host.CustomWidgets.Duplicate(widget) is not null) window.Reload(); }, "Duplizieren", 14, 32),
                Ui.Icon("\uE72D", () => BuilderWindow.Export(host, widget, window), "Exportieren", 14, 32), Ui.Icon("\uE74D", () => DeleteCustom(widget), "Löschen", 14, 32));
            var place = Ui.Button("Hinzufügen", () => { host.Desktop.AddWidget(WidgetRegistry.ForCustom(widget)); host.Desktop.ShowToast($"{widget.Name} hinzugefügt"); }, "AccentButton", $"{widget.Name} auf den Desktop legen");
            place.Padding = new Thickness(12, 6, 12, 6);
            var name = Ui.Text(widget.Name, 13.5, weight: FontWeights.SemiBold);
            name.Margin = new Thickness(2, 10, 0, 8);
            own.Children.Add(Ui.Card(Ui.Column(0, Thumbnail(widget, 124), name, Ui.Columns((Ui.Star, tools), (Ui.Auto, place))), 12));
        }
        root.Children.Add(own);
        return root;
    }

    private Border Thumbnail(CustomWidget widget, double height)
    {
        var view = new CustomWidgetView(host, widget, design: true);
        var stage = new Grid { Children = { view } };
        // Glas ist hier nur angedeutet: Echte Glasflächen brauchen den Desktop dahinter.
        if (widget.Background == BackgroundKind.Glass) stage.Background = new LinearGradientBrush(Color.FromArgb(0x55, 0x8A, 0x5B, 0xE8), Color.FromArgb(0x35, 0x30, 0x14, 0x60), 60);
        return new Border { Height = height, CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = new Viewbox { Child = stage, Margin = new Thickness(6), Stretch = Stretch.Uniform } }.Res(Border.BackgroundProperty, "CardBrush");
    }

    private void DeleteCustom(CustomWidget widget)
    {
        var used = host.Settings.Layouts.Layouts.Sum(l => l.Widgets.Count(w => IsUse(w)));
        bool IsUse(WidgetInstance w) => w.Type == WidgetRegistry.Custom.Type && w.Options.GetValueOrDefault("id") == widget.Id;
        var text = $"„{widget.Name}“ wird endgültig gelöscht." + (used > 0 ? $" Es verschwindet auch von deinem Desktop ({(used == 1 ? "eine Stelle" : $"{used} Stellen")})." : "") + " Zum Aufheben kannst du es vorher exportieren.";
        if (!VxDialog.Confirm("Eigenes Widget löschen?", text, "Löschen", danger: true)) return;
        if (used > 0) host.Settings.UpdateLayouts(l => { foreach (var layout in l.Layouts) layout.Widgets.RemoveAll(w => IsUse(w)); });
        host.CustomWidgets.Delete(widget.Id);
        window.Reload();
    }
}
