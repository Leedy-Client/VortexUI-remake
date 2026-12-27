using System.Windows.Input;
using System.Windows.Media.Effects;

namespace VortexUI.App;

/// <summary>Spielkachel mit Cover. Beim Überfahren hebt sie sich an und zeigt Titel und Startsymbol.</summary>
public sealed class GameTile : Grid
{
    public SteamGame Game { get; }

    public GameTile(VortexHost app, SteamGame game, SteamArt art = SteamArt.Cover, int decode = 300, string? caption = null)
    {
        Game = game;
        Cursor = Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = null;
        RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(1, 1);
        RenderTransform = scale;
        System.Windows.Automation.AutomationProperties.SetName(this, game.Name);

        var radius = new CornerRadius(10);
        var picture = new Border { CornerRadius = radius };
        // Ohne Bild trägt die Kachel den Namen auf einem Verlauf, dessen Farbe zum Spiel gehört und immer gleich bleibt.
        var hue = ThemeService.Mix(app.Theme.Accent, app.Theme.Accent2, game.AppId * 0.618 % 1);
        picture.Background = new LinearGradientBrush(ThemeService.Mix(hue, Colors.Black, 0.35), ThemeService.Mix(hue, Colors.Black, 0.8), 60);
        var name = Ui.Text(game.Name, 13, weight: FontWeights.SemiBold);
        (name.TextWrapping, name.TextAlignment, name.Margin, name.Foreground, name.HorizontalAlignment) = (TextWrapping.Wrap, TextAlignment.Center, new Thickness(8), Brushes.White, HorizontalAlignment.Center);
        var glow = new Border { CornerRadius = radius, Opacity = 0, IsHitTestVisible = false, BorderThickness = new Thickness(1.5) }.Res(Border.BorderBrushProperty, "AccentBrightBrush");
        var overlay = new Border { CornerRadius = radius, Opacity = 0, Background = new LinearGradientBrush(Color.FromArgb(0x30, 5, 2, 12), Color.FromArgb(0xEA, 5, 2, 12), 90) };
        var title = Ui.Text(game.Name, 12, weight: FontWeights.SemiBold);
        var detail = Ui.Text(caption ?? (game.Installed ? SteamService.Hours(game.Playtime) : "Nicht installiert"), 11);
        (title.Foreground, detail.Foreground, detail.Opacity) = (Brushes.White, Brushes.White, 0.75);
        var info = Ui.Column(0, title, detail);
        (info.VerticalAlignment, info.Margin) = (VerticalAlignment.Bottom, new Thickness(9, 0, 9, 8));
        var play = Ui.Glyph(game.Installed ? "\uE768" : "\uE896", 22);
        play.Foreground = Brushes.White;
        overlay.Child = new Grid { Children = { play, info } };
        var star = Ui.Glyph("\uE735", 11, "AccentBrightBrush");
        (star.HorizontalAlignment, star.VerticalAlignment, star.Margin, star.Visibility) = (HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(7), app.Steam.IsFavorite(game.AppId) ? Visibility.Visible : Visibility.Collapsed);
        if (!game.Installed) picture.Opacity = 0.62;
        foreach (var child in new UIElement[] { picture, name, overlay, glow, star }) Children.Add(child);

        void Hover(bool on)
        {
            Panel.SetZIndex(this, on ? 1 : 0);
            var grow = on && app.Settings.Current.Animations.HoverEffects ? 1.045 : 1;
            Anim.To(scale, ScaleTransform.ScaleXProperty, grow, 200);
            Anim.To(scale, ScaleTransform.ScaleYProperty, grow, 200);
            Anim.To(overlay, OpacityProperty, on ? 1 : 0, 180);
            Anim.To(glow, OpacityProperty, on ? 0.9 : 0, 180);
        }
        MouseEnter += (_, _) => Hover(true);
        MouseLeave += (_, _) => Hover(false);
        GotKeyboardFocus += (_, _) => Hover(true);
        LostKeyboardFocus += (_, _) => Hover(false);
        MouseLeftButtonUp += (_, e) => { e.Handled = true; app.Steam.Launch(game); };
        KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; app.Steam.Launch(game); } };
        MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.OpenMenu(app.Steam.GameMenu(game), this); };
        Load();

        async void Load()
        {
            var image = await app.Steam.ArtAsync(game.AppId, art, decode) ?? (art == SteamArt.Cover ? await app.Steam.ArtAsync(game.AppId, SteamArt.Header, decode) : null);
            if (image is null) return;
            picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            name.Visibility = Visibility.Collapsed;
        }
    }
}

/// <summary>Zeigt Kacheln im Coverformat 2:3 und passt ihre Zahl der Breite an.</summary>
public sealed class CoverGrid : Panel
{
    public double MinWidthPerTile { get; set; } = 96;
    public double Ratio { get; set; } = 1.5;
    public double Gap { get; set; } = 9;
    /// <summary>Alle Kacheln in einer Zeile, Höhe gibt das Widget vor.</summary>
    public bool SingleRow { get; set; }

    private (int Columns, double Width, double Height) Layout(Size size)
    {
        if (SingleRow && !double.IsInfinity(size.Height)) { var h = size.Height; return (Math.Max(1, (int)((size.Width + Gap) / (h / Ratio + Gap))), h / Ratio, h); }
        var columns = Math.Max(1, (int)((size.Width + Gap) / (MinWidthPerTile + Gap)));
        var width = Math.Max(1, (size.Width - Gap * (columns - 1)) / columns);
        return (columns, width, width * Ratio);
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 400 : available.Width;
        var (columns, w, h) = Layout(new Size(width, available.Height));
        foreach (UIElement child in InternalChildren) child.Measure(new Size(w, h));
        var rows = SingleRow ? 1 : (InternalChildren.Count + columns - 1) / columns;
        return new Size(width, Math.Max(0, rows * h + (rows - 1) * Gap));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (columns, w, h) = Layout(size);
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var hidden = SingleRow && i >= columns;
            InternalChildren[i].Arrange(hidden ? new Rect(0, 0, 0, 0) : new Rect(i % columns * (w + Gap), i / columns * (h + Gap), w, h));
            InternalChildren[i].Visibility = hidden ? Visibility.Hidden : Visibility.Visible;
        }
        return size;
    }
}

public abstract class SteamWidgetBase : Widget
{
    private static readonly GlassSettings Night = CreateNight();
    private static GlassSettings CreateNight() { var g = GlassMaterials.Create(GlassMaterial.Dark); (g.Color, g.Tint, g.Reflection, g.Edge) = ("#0B0716", 0.66, 0.4, 0.6); return g; }
    public override GlassSettings? PreferredGlass => Night;

    protected SteamSnapshot? Data => App.Steam.Data;
    private readonly ContentControl _root = new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private bool _running;

    protected override void Build() => Children.Add(_root);

    public override void Start()
    {
        _running = true;
        App.Steam.Acquire();
        App.Steam.Changed += Refresh;
        Refresh();
    }

    public override void Stop()
    {
        _running = false;
        App.Steam.Changed -= Refresh;
        App.Steam.Release();
    }

    protected void Refresh()
    {
        if (!_running) return;
        if (Data is { } data) { _root.Content = Render(data); return; }
        _root.Content = App.Steam.Installed
            ? Message("\uE895", "Steam-Daten werden gelesen …", null, null)
            : Message("\uE7FC", "Steam ist nicht installiert", "Steam herunterladen", () => WebService.OpenInBrowser("https://store.steampowered.com/about/"));
    }

    protected abstract UIElement Render(SteamSnapshot data);

    protected static UIElement Message(string glyph, string text, string? action, Action? click)
    {
        var line = Ui.Text(text, 13, "TextDimBrush");
        (line.TextWrapping, line.TextAlignment, line.Margin) = (TextWrapping.Wrap, TextAlignment.Center, new Thickness(12, 8, 12, 8));
        var panel = Ui.Column(0, Ui.Glyph(glyph, 26, "TextFaintBrush"), line);
        if (action is not null) { var b = Ui.Button(action, click!); b.HorizontalAlignment = HorizontalAlignment.Center; panel.Children.Add(b); }
        panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }

    protected static Grid Framed(UIElement header, UIElement body, double padding = 16)
    {
        var grid = new Grid { Margin = new Thickness(padding) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        if (body is FrameworkElement f) f.Margin = new Thickness(0, 10, 0, 0);
        grid.Children.Add(header);
        grid.Children.Add(body.At(1));
        return grid;
    }

    /// <summary>Hintergrundbild eines Spiels mit Abdunkelung, abgerundet wie das Widget.</summary>
    protected Border HeroBackground(uint id, double shade = 0.55)
    {
        var border = new Border { IsHitTestVisible = false, Margin = new Thickness(1.5), CornerRadius = new CornerRadius(Math.Max(0, App.Settings.Current.Theme.CornerRadius - 1.5)) };
        async void Load()
        {
            if ((await App.Steam.ArtAsync(id, SteamArt.Hero, 1100) ?? await App.Steam.ArtAsync(id, SteamArt.Header, 900)) is not { } image) return;
            border.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            Anim.To(border, OpacityProperty, 1, 400, from: 0);
        }
        Load();
        border.Child = new Border { CornerRadius = border.CornerRadius, Background = new LinearGradientBrush(Color.FromArgb((byte)(shade * 90), 6, 3, 14), Color.FromArgb(0xEC, 6, 3, 14), 90) };
        return border;
    }

    protected static List<SteamGame> Recent(SteamSnapshot data) => [.. data.Games.Where(g => g.LastPlayed is not null)];

    protected Button PlayButton(SteamGame game, double size = 14)
    {
        var button = Ui.Button(Ui.Row(8, Ui.Glyph(game.Installed ? "\uE768" : "\uE896", size - 1), Ui.Text(game.Installed ? "Spielen" : "Installieren", size, weight: FontWeights.SemiBold)), () => App.Steam.Launch(game), "AccentButton");
        System.Windows.Automation.AutomationProperties.SetName(button, $"{game.Name} {(game.Installed ? "spielen" : "installieren")}");
        return button;
    }

    public override void BuildConfig(Form form)
    {
        if (Data?.Accounts is not { Count: > 1 } accounts) return;
        form.Group("Steam-Konto");
        form.Choice("Konto", "Gilt für alle Steam-Widgets", [("", "Zuletzt angemeldetes"), .. accounts.Select(a => (a.SteamId, a.PersonaName))], () => App.Settings.Current.Steam.Account, App.Steam.SelectAccount);
    }
}

public sealed class SteamProfileWidget : SteamWidgetBase
{
    protected override UIElement Render(SteamSnapshot data)
    {
        if (data.Account is not { } account) return Message("\uE77B", "In Steam ist noch niemand angemeldet", "Steam öffnen", () => Launcher.Open("steam://open/main", "Steam"));
        var avatar = new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1.5) }.Res(Border.BorderBrushProperty, "AccentBrightBrush").Res(Border.BackgroundProperty, "AccentGradient");
        if (data.Avatar is not null && IconService.LoadFile(data.Avatar, 128) is { } image) avatar.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        else avatar.Child = Ui.Glyph("\uE77B", 26);
        var running = data.Find(App.Steam.RunningId);
        var names = Ui.Column(1, Ui.Text(account.PersonaName, 18, weight: FontWeights.SemiBold), Ui.Text(running is not null ? $"Spielt {running.Name}" : "Steam", 12.5, running is not null ? "AccentBrightBrush" : "TextDimBrush"));
        (names.VerticalAlignment, names.Margin) = (VerticalAlignment.Center, new Thickness(14, 0, 8, 0));
        var links = Ui.Row(2, Ui.Icon("\uE716", () => Launcher.Open("steam://open/friends", "Steam"), "Freunde", 15, 34), Ui.Icon("\uE8A7", () => Launcher.Open("steam://url/SteamIDMyProfile", "Steam"), "Profil in Steam öffnen", 14, 34));

        UIElement Stat(string value, string label) { var c = Ui.Column(0, Ui.Text(value, 19, weight: FontWeights.SemiBold, display: true), Ui.Text(label, 11.5, "TextFaintBrush")); return c; }
        var stats = Ui.Columns((Ui.Star, Stat(data.Games.Count.ToString(), "Spiele")), (Ui.Star, Stat(SteamService.Hours(data.TotalPlaytime), "Gesamt")), (Ui.Star, Stat(SteamService.Hours(data.RecentPlaytime), "Letzte 2 Wochen")));
        stats.VerticalAlignment = VerticalAlignment.Bottom;
        stats.ToolTip = "Gezählt werden Spiele, die Steam auf diesem PC kennt";
        var grid = Framed(Ui.Columns((Ui.Auto, avatar), (Ui.Star, names), (Ui.Auto, links)), stats, 18);
        return grid;
    }
}

public sealed class SteamLibraryWidget : SteamWidgetBase
{
    private readonly TextBox _search = new() { Width = 130, Height = 30, MinHeight = 0, FontSize = 12.5, Padding = new Thickness(10, 2, 10, 2), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Spiele durchsuchen" };
    private readonly CoverGrid _grid = new();
    private string _shape = "";

    protected override void Build()
    {
        base.Build();
        System.Windows.Automation.AutomationProperties.SetName(_search, "Spiele durchsuchen");
        _search.TextChanged += (_, _) => { if (Data is { } data) Fill(data); };
    }

    protected override UIElement Render(SteamSnapshot data)
    {
        if (_search.Parent is Panel old) old.Children.Clear();
        if (_grid.Parent is ScrollViewer viewer) viewer.Content = null;
        _grid.MinWidthPerTile = Option("tile", "m") switch { "s" => 74, "l" => 138, _ => 100 };
        _shape = "";
        Fill(data);
        var header = Header("\uE7FC", "Spielebibliothek");
        header.Children.RemoveAt(0);
        header.Children.Insert(0, Ui.Row(4, Ui.WithHint(_search, "Suchen"), Ui.Icon("\uE71C", OpenFilter, "Filtern und sortieren", 14, 30)).Dock(Dock.Right));
        // In schmalen Widgets bliebe vom Titel nur ein Buchstabe. Dann gehört der Platz der Suche.
        var title = header.Children.OfType<TextBlock>().Last();
        header.SizeChanged += (_, _) =>
        {
            var narrow = header.ActualWidth < 320;
            title.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            _search.Width = narrow ? Math.Max(60, header.ActualWidth - 84) : 130;
        };
        return Framed(header, Ui.Scroll(_grid));
    }

    private void Fill(SteamSnapshot data)
    {
        IEnumerable<SteamGame> games = Option("filter", "all") switch { "installed" => data.Games.Where(g => g.Installed), "favorites" => data.Games.Where(g => App.Steam.IsFavorite(g.AppId)), _ => data.Games };
        games = Option("sort", "recent") switch { "name" => games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase), "time" => games.OrderByDescending(g => g.Playtime), _ => games };
        var text = _search.Text.Trim();
        if (text.Length > 0) games = games.Where(g => g.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase));
        var list = games.Take(200).ToList();
        var shape = string.Join(',', list.Select(g => $"{g.AppId}{g.Installed}{g.Playtime.TotalMinutes:0}{App.Steam.IsFavorite(g.AppId)}"));
        if (shape == _shape && _grid.Children.Count > 0) return;
        _shape = shape;
        _grid.Children.Clear();
        foreach (var game in list) _grid.Children.Add(new GameTile(App, game, SteamArt.Cover, 300));
    }

    private void OpenFilter()
    {
        var menu = new ContextMenu();
        void Add(string key, string value, string fallback, string text) { var item = Ui.MenuItem(text, null, () => { SetOption(key, value); Refresh(); }); item.IsChecked = Option(key, fallback) == value; menu.Items.Add(item); }
        Add("filter", "all", "all", "Alle bekannten Spiele"); Add("filter", "installed", "all", "Nur installierte"); Add("filter", "favorites", "all", "Nur Favoriten");
        menu.Items.Add(new Separator());
        Add("sort", "recent", "recent", "Zuletzt gespielt zuerst"); Add("sort", "time", "recent", "Meiste Spielzeit zuerst"); Add("sort", "name", "recent", "Nach Name");
        menu.Items.Add(new Separator());
        Add("tile", "s", "m", "Kleine Cover"); Add("tile", "m", "m", "Mittlere Cover"); Add("tile", "l", "m", "Große Cover");
        Ui.OpenMenu(menu, this);
    }
}

public sealed class SteamRecentWidget : SteamWidgetBase
{
    protected override UIElement Render(SteamSnapshot data)
    {
        var games = Recent(data);
        if (games.Count == 0) return Message("\uE7FC", "Noch nichts gespielt", null, null);
        var first = games[0];
        var title = Ui.Text(first.Name, 20, weight: FontWeights.SemiBold);
        title.Foreground = Brushes.White;
        var info = Ui.Column(2, Ui.Text("ZULETZT GESPIELT", 10.5, "AccentBrightBrush", FontWeights.SemiBold), title, Ui.Text($"{SteamService.Ago(first.LastPlayed)}  ·  {SteamService.Hours(first.Playtime)}", 12.5, "TextDimBrush"));
        info.VerticalAlignment = VerticalAlignment.Bottom;
        var play = PlayButton(first);
        play.VerticalAlignment = VerticalAlignment.Bottom;
        var top = Ui.Columns((Ui.Star, info), (Ui.Auto, play));
        var row = new CoverGrid { SingleRow = true };
        foreach (var game in games.Skip(1).Take(12)) row.Children.Add(new GameTile(App, game, SteamArt.Cover, 200, SteamService.Ago(game.LastPlayed)));
        var grid = new Grid { Margin = new Thickness(18) };
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.Margin = new Thickness(0, 14, 0, 0);
        grid.Children.Add(top);
        grid.Children.Add(row.At(1));
        void Fit() { row.Height = Math.Clamp(ActualHeight * 0.36, 60, 180); row.Visibility = ActualHeight > 210 && games.Count > 1 ? Visibility.Visible : Visibility.Collapsed; }
        SizeChanged += (_, _) => Fit();
        Fit();
        return new Grid { Children = { HeroBackground(first.AppId, 0.4), grid } };
    }

}

public sealed class SteamPlaytimeWidget : SteamWidgetBase
{
    protected override UIElement Render(SteamSnapshot data)
    {
        var recent = Option("span", "all") == "recent";
        var games = data.Games.Select(g => (Game: g, Time: recent ? g.Playtime2Weeks : g.Playtime)).Where(g => g.Time.TotalMinutes >= 1).OrderByDescending(g => g.Time).ToList();
        var toggle = Ui.Button(recent ? "2 Wochen" : "Gesamt", () => { SetOption("span", recent ? "all" : "recent"); Refresh(); }, "GhostButton", "Zeitraum wechseln");
        toggle.FontSize = 12;
        var header = Header("\uE823", $"Spielzeit  {SteamService.Hours(recent ? data.RecentPlaytime : data.TotalPlaytime)}", toggle);
        if (games.Count == 0) return Framed(header, Message("\uE823", recent ? "In den letzten zwei Wochen nichts gespielt" : "Noch keine Spielzeit", null, null));
        var list = new StackPanel();
        foreach (var (game, time) in games.Take(30))
        {
            var icon = new Border { Width = 58, Height = 27, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 12, 0) }.Res(Border.BackgroundProperty, "CardBrush");
            async void Load() { if (await App.Steam.ArtAsync(game.AppId, SteamArt.Header, 120) is { } image) icon.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill }; }
            Load();
            var bar = new ProgressLine { Height = 9, Value = time / games[0].Time };
            var row = Ui.Columns((Ui.Auto, icon), (Ui.Star, Ui.Column(2, Ui.Columns((Ui.Star, Ui.Text(game.Name, 13)), (Ui.Auto, Ui.Text(SteamService.Hours(time), 12.5, "TextDimBrush", FontWeights.SemiBold))), bar)));
            row.Background = Brushes.Transparent;
            row.Margin = new Thickness(0, 0, 8, 9);
            row.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.OpenMenu(App.Steam.GameMenu(game), row); };
            list.Children.Add(row);
        }
        return Framed(header, Ui.Scroll(list));
    }
}

public sealed class SteamFavoritesWidget : SteamWidgetBase
{
    protected override UIElement Render(SteamSnapshot data)
    {
        var games = App.Settings.Current.Steam.Favorites.Select(data.Find).OfType<SteamGame>().ToList();
        var header = Header("\uE735", "Lieblingsspiele", Ui.Icon("\uE710", Pick, "Spiele auswählen", 13, 30));
        if (games.Count == 0) return Framed(header, Message("\uE734", "Noch keine Favoriten", "Spiele auswählen", Pick));
        var grid = new CoverGrid { MinWidthPerTile = 104 };
        foreach (var game in games) grid.Children.Add(new GameTile(App, game, SteamArt.Cover, 320));
        return Framed(header, Ui.Scroll(grid));
    }

    private void Pick()
    {
        if (Data is not { } data) return;
        var form = new Form();
        foreach (var game in data.Games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
            form.Toggle(game.Name, null, () => App.Steam.IsFavorite(game.AppId), _ => App.Steam.ToggleFavorite(game.AppId));
        VxDialog.ShowForm("Lieblingsspiele", form.Root);
    }
}

/// <summary>Ein Spiel als große Startkachel. Klein genügt der Startknopf mit Cover, groß trägt es Hintergrundbild und Schriftzug.</summary>
public sealed class SteamLaunchWidget : SteamWidgetBase
{
    protected override UIElement Render(SteamSnapshot data)
    {
        var game = uint.TryParse(Option("app"), out var id) ? data.Find(id) : null;
        game ??= Recent(data).FirstOrDefault(g => g.Installed) ?? data.Games.FirstOrDefault(g => g.Installed) ?? data.Games.FirstOrDefault();
        if (game is null) return Message("\uE7FC", "Keine Spiele gefunden", "Steam öffnen", () => Launcher.Open("steam://open/games", "Steam"));
        var small = ActualHeight is > 0 and < 150;
        var play = PlayButton(game, small ? 13 : 15);
        play.VerticalAlignment = small ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        var name = Ui.Text(game.Name, small ? 15 : 22, weight: FontWeights.SemiBold, display: true);
        name.Foreground = Brushes.White;
        var detail = Ui.Text(App.Steam.RunningId == game.AppId ? "Läuft gerade" : $"{SteamService.Hours(game.Playtime)}  ·  {SteamService.Ago(game.LastPlayed)}", 12, "TextDimBrush");
        var info = Ui.Column(2, name, detail);
        info.VerticalAlignment = small ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        var content = Ui.Columns((Ui.Star, info), (Ui.Auto, play));
        content.Margin = new Thickness(small ? 16 : 22);
        var logo = new Image { MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 22, 24, 90), Visibility = Visibility.Collapsed, Stretch = Stretch.Uniform };
        async void Load()
        {
            if (small || await App.Steam.ArtAsync(game!.AppId, SteamArt.Logo, 420) is not { } image) return;
            logo.Source = image;
            logo.Visibility = Visibility.Visible;
            name.Visibility = Visibility.Collapsed; // Der Schriftzug ersetzt den Namen.
        }
        Load();
        return new Grid { Children = { HeroBackground(game.AppId, 0.25), logo, content }, Background = Brushes.Transparent };
    }

    private bool _small;
    protected override void Build()
    {
        base.Build();
        SizeChanged += (_, e) => { var small = e.NewSize.Height < 150; if (small != _small) { _small = small; Refresh(); } };
    }

    public override IEnumerable<MenuItem> MenuItems() => [Ui.MenuItem("Spiel wählen …", "\uE7FC", () => Host.Configure())];

    public override void BuildConfig(Form form)
    {
        if (Data is { } data)
            form.Group("Spiel").Choice("Spiel", null, [("", "Zuletzt gespieltes"), .. data.Games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).Select(g => (g.AppId.ToString(), g.Name))], () => Option("app"), v => { SetOption("app", v); Refresh(); });
        base.BuildConfig(form);
    }
}

public sealed class SteamRunningWidget : SteamWidgetBase
{
    private TextBlock? _time;

    public override void Start() { base.Start(); App.Ticker.Tick += UpdateTime; }
    public override void Stop() { App.Ticker.Tick -= UpdateTime; base.Stop(); }

    private void UpdateTime()
    {
        if (_time is null || Covered) return;
        _time.Text = App.Steam.RunningSince is { } since ? $"Seit {TimerItem.Format(Math.Max(0, Math.Floor((DateTime.Now - since).TotalSeconds)))}" : "Läuft gerade";
    }

    protected override UIElement Render(SteamSnapshot data)
    {
        _time = null;
        if (App.Steam.RunningId == 0)
        {
            var last = Recent(data).FirstOrDefault(g => g.Installed);
            var text = Ui.Column(2, Ui.Text("Kein Spiel läuft", 16, weight: FontWeights.SemiBold, display: true), Ui.Text(last is null ? "Starte ein Spiel über Steam" : $"Weiter mit {last.Name}?", 12.5, "TextDimBrush"));
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(14, 0, 10, 0);
            var idle = Ui.Columns((Ui.Auto, Ui.Glyph("\uE7FC", 28, "TextFaintBrush")), (Ui.Star, text), (Ui.Auto, last is null ? null : PlayButton(last, 13)));
            idle.Margin = new Thickness(20, 12, 20, 12);
            foreach (FrameworkElement child in idle.Children) child.VerticalAlignment = VerticalAlignment.Center;
            return idle;
        }
        // Auch Spiele ohne Eintrag in der Bibliothek anzeigen, zum Beispiel aus der Familienfreigabe.
        var game = data.Find(App.Steam.RunningId) ?? new SteamGame(App.Steam.RunningId, $"Steam-App {App.Steam.RunningId}") { Installed = true };
        _time = Ui.Text("", 13, "AccentBrightBrush", FontWeights.SemiBold);
        UpdateTime();
        var name = Ui.Text(game.Name, 20, weight: FontWeights.SemiBold);
        name.Foreground = Brushes.White;
        var info = Ui.Column(2, _time, name, Ui.Text($"Insgesamt {SteamService.Hours(game.Playtime)}" + (game.Achievements is { } a ? $"  ·  {a.Unlocked} von {a.Total} Erfolgen" : ""), 12.5, "TextDimBrush"));
        info.VerticalAlignment = VerticalAlignment.Bottom;
        info.Margin = new Thickness(20, 16, 20, 16);
        return new Grid { Children = { HeroBackground(game.AppId, 0.3), info } };
    }
}

public sealed class SteamAchievementsWidget : SteamWidgetBase
{
    protected override UIElement Render(SteamSnapshot data)
    {
        var games = data.Games.Where(g => g.Achievements is not null).ToList();
        var header = Header("\uE734", "Erfolge");
        if (games.Count == 0) return Framed(header, Message("\uE734", "Steam hat auf diesem PC noch keine Erfolge gespeichert. Sie erscheinen, sobald du ein Spiel mit Erfolgen in der Steam-Bibliothek öffnest.", null, null));
        var total = new SteamAchievements(games.Sum(g => g.Achievements!.Unlocked), games.Sum(g => g.Achievements!.Total));
        header = Header("\uE734", $"Erfolge  {total.Unlocked} von {total.Total}");
        header.ToolTip = "Stand der Daten, die Steam auf diesem PC gespeichert hat";
        var list = new StackPanel();
        foreach (var game in games.OrderByDescending(g => g.Achievements!.Share).ThenBy(g => g.Name))
        {
            var a = game.Achievements!;
            var ring = new ProgressRing { Width = 42, Height = 42, Thickness = 4, Value = a.Share, Color = a.Unlocked == a.Total ? Color.FromRgb(0xFF, 0xC5, 0x3D) : App.Theme.Accent };
            var share = Ui.Text($"{Math.Floor(a.Share * 100):0} %", 10, weight: FontWeights.SemiBold);
            share.HorizontalAlignment = HorizontalAlignment.Center;
            var names = Ui.Column(1, Ui.Text(game.Name, 13.5), Ui.Text(a.Unlocked == a.Total ? "Alle Erfolge freigeschaltet" : $"{a.Unlocked} von {a.Total}", 12, "TextFaintBrush"));
            (names.VerticalAlignment, names.Margin) = (VerticalAlignment.Center, new Thickness(12, 0, 0, 0));
            var row = Ui.Columns((Ui.Auto, new Grid { Children = { ring, share } }), (Ui.Star, names));
            (row.Background, row.Margin) = (Brushes.Transparent, new Thickness(0, 0, 8, 8));
            row.MouseRightButtonUp += (_, e) => { e.Handled = true; Ui.OpenMenu(App.Steam.GameMenu(game), row); };
            list.Children.Add(row);
        }
        return Framed(header, Ui.Scroll(list));
    }
}
