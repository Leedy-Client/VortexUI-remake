namespace VortexUI.App;

/// <summary>Großes Albumcover. Bedienung und Titel erscheinen beim Überfahren.</summary>
public sealed class CoverWidget : Widget
{
    private readonly Border _cover = new() { ClipToBounds = true };
    private readonly TextBlock _placeholder = Ui.Glyph("\uE8D6", 54, "TextFaintBrush");
    private readonly TextBlock _title = Ui.Text("", 16, weight: FontWeights.SemiBold, display: true);
    private readonly TextBlock _artist = Ui.Text("", 12.5, "TextDimBrush");
    private readonly Border _panel = new() { VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(16, 26, 16, 12) };
    private Button _play = null!, _previous = null!, _next = null!;
    private byte[]? _shown;

    protected override void Build()
    {
        _play = Ui.Icon("\uE768", () => _ = App.Media.PlayPauseAsync(), "Wiedergabe/Pause", 18, 40);
        _previous = Ui.Icon("\uE892", () => _ = App.Media.PreviousAsync(), "Vorheriger Titel", 14, 34);
        _next = Ui.Icon("\uE893", () => _ = App.Media.NextAsync(), "Nächster Titel", 14, 34);
        var names = Ui.Column(0, _title, _artist);
        names.VerticalAlignment = VerticalAlignment.Center;
        _panel.Child = Ui.Columns((Ui.Star, names), (Ui.Auto, Ui.Row(2, _previous, _play, _next)));
        var shade = Paint.Linear(Color.FromArgb(0, 6, 3, 14), Color.FromArgb(0xE0, 6, 3, 14), 90);
        shade.Freeze();
        _panel.Background = shade;
        // Auf dem Cover ist der Untergrund immer dunkel, egal wie hell das Widget sonst eingefärbt wäre.
        foreach (var key in new[] { "TextBrush", "TextDimBrush" }) _panel.Resources[key] = Brushes.White;
        _cover.Child = new Grid { Children = { _placeholder, _panel } };
        Margin = new Thickness(1.5);
        Children.Add(_cover);
        this.MouseEnter += (_, _) => ShowPanel(true);
        this.MouseLeave += (_, _) => ShowPanel(false);
        SizeChanged += (_, _) => Round();
    }

    private void Round()
    {
        var radius = Math.Max(0, App.Settings.Current.Theme.CornerRadius - 1.5);
        _cover.CornerRadius = new CornerRadius(radius);
        _cover.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)), radius, radius);
    }

    public override void Start() { App.Media.Changed += OnMedia; Update(); }
    public override void Stop() => App.Media.Changed -= OnMedia;
    public override void OnThemeChanged() { if (IsLoaded) Round(); }
    private void OnMedia() => App.Ui(Update);

    private void ShowPanel(bool hover) => Anim.To(_panel, OpacityProperty, App.Media.State is not null && (hover || Flag("title", false)) ? 1 : 0, 220);

    private void Update()
    {
        var state = App.Media.State;
        _title.Text = state?.Title ?? "";
        _artist.Text = state?.Artist ?? "";
        _play.Content = state?.IsPlaying == true ? "\uE769" : "\uE768";
        (_play.IsEnabled, _previous.IsEnabled, _next.IsEnabled) = (state?.CanPlayPause == true, state?.CanPrevious == true, state?.CanNext == true);
        ShowPanel(IsMouseOver);
        if (ReferenceEquals(state?.Cover, _shown) && _shown is not null) return;
        _shown = state?.Cover;
        if (IconService.FromBytes(_shown, 900) is { } image)
        {
            _cover.Background = Paint.Picture(image);
            _placeholder.Visibility = Visibility.Collapsed;
            Anim.To(_cover, OpacityProperty, 1, 420, from: 0.2);
        }
        else { _cover.Background = null; _placeholder.Visibility = Visibility.Visible; }
    }

    public override void BuildConfig(Form form) => FlagRow(form.Group("Albumcover"), "Titel und Bedienung immer zeigen", "Aus: nur beim Überfahren mit der Maus", "title", false, Update);
}
