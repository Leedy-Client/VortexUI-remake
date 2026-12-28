using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;

namespace VortexUI.App;

/// <summary>Kontrollzentrum: Startseite plus alle Einstellungsbereiche. Änderungen wirken sofort.</summary>
public sealed class SettingsWindow : Window
{
    /// <summary>Seiten der Navigation. Ohne Id ist es eine Zwischenüberschrift.</summary>
    private static readonly (string Id, string Glyph, string Name)[] Entries =
    [
        ("home", "\uE80F", "Start"), ("general", "\uE713", "Allgemein"),
        ("", "", "Desktop"), ("desktop", "\uE8A9", "Desktop"), ("background", "\uE91B", "Hintergrund"), ("widgets", "\uECA5", "Widgets"), ("builder", "\uE70F", "Eigene Widgets"),
        ("", "", "Leiste und Menü"), ("taskbar", "\uE90E", "Taskleiste"), ("branding", "\uE771", "Startsymbol"), ("taskmotion", "\uE7C9", "Hover-Animationen"), ("startmenu", "\uE71D", "Startmenü"),
        ("", "", "Aussehen"), ("theme", "\uE790", "Design"), ("glass", "\uEB42", "Glas"), ("animations", "\uE945", "Animationen"), ("windowmotion", "\uE8A7", "Fensteranimationen"), ("apps", "\uECAA", "App-Designs"),
        ("", "", "System"), ("services", "\uE774", "Dienste"), ("hotkeys", "\uE765", "Tastenkombinationen"), ("monitors", "\uE7F4", "Monitore"), ("integration", "\uE770", "Systemintegration"), ("recovery", "\uEA18", "Wiederherstellung"), ("updates", "\uE895", "Updates"),
    ];

    private readonly VortexHost _host;
    private readonly GlassPanel _glass = new() { Radius = 0, ShowBorder = false, Tint = 0.84 };
    private readonly ContentControl _content = new() { Focusable = false };
    private readonly Dictionary<string, RadioButton> _nav = [];
    private readonly SettingsPages _pages;
    private string _page = "home";
    private string? _notice;
    private WallpaperFrame? _frame;
    private bool _closing;

    public SettingsWindow(VortexHost host)
    {
        _host = host;
        _pages = new SettingsPages(host, this);
        Title = "VortexUI";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/vortex.ico"));
        Width = 1080; Height = 760; MinWidth = 860; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        Background = ThemeService.Solid(host.Theme.Panel);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 44, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
        Content = _glass;
        Build();
        LocationChanged += (_, _) => UpdateBackdrop();
        SizeChanged += (_, _) => UpdateBackdrop();
        StateChanged += (_, _) => { _glass.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            int round = 2, dark = 1;
            Native.DwmSetWindowAttribute(handle, 33, ref round, 4);
            Native.DwmSetWindowAttribute(handle, 20 /* IMMERSIVE_DARK_MODE */, ref dark, 4);
        };
        _host.Settings.Changed += OnSettings;
        _host.ActiveChanged += Reload;
        _host.Wallpaper.Changed += LoadBackdrop;
        _host.CustomWidgets.Changed += OnCustomWidgets;
        _host.Appearance.Changed += OnAppearance;
        Closed += (_, _) =>
        {
            _host.Settings.Changed -= OnSettings;
            _host.ActiveChanged -= Reload;
            _host.Wallpaper.Changed -= LoadBackdrop;
            _host.CustomWidgets.Changed -= OnCustomWidgets;
            _host.Appearance.Changed -= OnAppearance;
        };
        LoadBackdrop();
    }

    private void Build()
    {
        var brand = Ui.Row(10, Ui.Logo(26), Ui.Text("VortexUI", 16, weight: FontWeights.SemiBold));
        brand.Margin = new Thickness(12, 14, 0, 14);
        var rail = new StackPanel { Width = 208, Margin = new Thickness(14, 0, 0, 14) };
        rail.Children.Add(brand);
        foreach (var (id, glyph, name) in Entries)
        {
            if (id.Length == 0) { rail.Children.Add(Ui.Text(name, 12, "TextFaintBrush").With(t => t.Margin = new Thickness(14, 14, 0, 4))); continue; }
            var item = new RadioButton { GroupName = "settingsnav", Height = 34, Content = Ui.Row(14, Ui.Glyph(glyph, 15, "TextBrush"), new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }) }.Res(StyleProperty, "NavItem");
            System.Windows.Automation.AutomationProperties.SetName(item, name);
            item.Checked += (_, _) => { if (_page != id) { _pages.LeaveApp(); Navigate(id); } };
            item.Click += (_, _) => { if (_page == "apps" && id == "apps" && !_pages.ShowsAppList) { _pages.LeaveApp(); Navigate(id); } };
            _nav[id] = item;
            rail.Children.Add(item);
        }

        Button Caption(string glyph, string tip, Action click)
        {
            var b = Ui.Icon(glyph, click, tip, 10, 38);
            b.Focusable = false;
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }
        var caption = Ui.Row(2,
            Caption("\uE921", "Minimieren", () => WindowState = WindowState.Minimized),
            Caption("\uE922", "Maximieren", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized),
            Caption("\uE8BB", "Schließen", Close));
        caption.HorizontalAlignment = HorizontalAlignment.Right;
        caption.VerticalAlignment = VerticalAlignment.Top;
        caption.Margin = new Thickness(0, 6, 8, 0);

        _content.Margin = new Thickness(26, 48, 14, 12);
        _glass.Child = new Grid { Children = { Ui.Columns((Ui.Auto, new ScrollViewer { Content = rail, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }), (Ui.Star, _content)), caption } };
    }

    public void Navigate(string? page, string? notice = null)
    {
        _page = page ?? (IsVisible ? _page : "home");
        _notice = notice;
        if (_nav.TryGetValue(_page, out var item)) item.IsChecked = true;
        ShowPage();
        Anim.FadeIn(_content, 180, 10);
    }

    private void ShowPage()
    {
        var root = new DockPanel();
        if (_notice is not null)
        {
            var text = Ui.Text(_notice, 13);
            text.TextWrapping = TextWrapping.Wrap;
            var banner = Ui.Card(Ui.Columns((Ui.Auto, Ui.Glyph("\uE946", 16, "AccentBrightBrush")), (Ui.Star, new Border { Child = text, Margin = new Thickness(12, 0, 0, 0) })));
            banner.Margin = new Thickness(0, 0, 10, 14);
            root.Children.Add(banner.Dock(Dock.Top));
        }
        root.Children.Add(Ui.Scroll(_pages.Create(_page)));
        _content.Content = root;
    }

    /// <summary>Baut die Seite neu auf und behält dabei die Leseposition.</summary>
    public void Reload()
    {
        var old = Scroller();
        var offset = old?.VerticalOffset ?? 0;
        ShowPage();
        Scroller()?.ScrollToVerticalOffset(offset);
    }

    private ScrollViewer? Scroller() => (_content.Content as DockPanel)?.Children.OfType<ScrollViewer>().FirstOrDefault();

    private void OnCustomWidgets(string id) { if (_page is "builder" or "widgets") Reload(); }

    /// <summary>Ein gestaltetes Fenster ist auf- oder zugegangen. Während jemand einen Regler zieht, bleibt die Seite stehen.</summary>
    private void OnAppearance() { if (_page == "apps" && Mouse.Captured is null) Reload(); }

    private void OnSettings(SettingsSection section)
    {
        if ((section & SettingsSection.Theme) != 0) { Background = ThemeService.Solid(_host.Theme.Panel); _glass.InvalidateVisual(); }
        if (_page == "widgets" && (section & SettingsSection.Layouts) != 0 || _page == "desktop" && (section & SettingsSection.Layouts) != 0) Reload();
    }

    public void RefreshColors() { Background = ThemeService.Solid(_host.Theme.Panel); _glass.InvalidateVisual(); }

    private async void LoadBackdrop()
    {
        var screen = _host.Desktop.Windows.FirstOrDefault()?.Monitor ?? Monitors.GetAll().First();
        _frame = await _host.Wallpaper.GetAsync(screen);
        UpdateBackdrop();
    }

    private void UpdateBackdrop() =>
        _glass.SetBackdrop(_frame, new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight), WindowState == WindowState.Maximized ? new Point() : new Point(Left, Top));

    public void Present()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        WindowActions.ForceForeground(new WindowInteropHelper(this).Handle);
        Activate();
    }

    public void CloseForGood() { if (!_closing) Close(); }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; base.OnClosing(e); }
}
