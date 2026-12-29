using System.Windows.Input;

namespace VortexUI.App;

/// <summary>Steuert den aktiven Player über GSMTC. Knöpfe, die der Player nicht unterstützt, sind deaktiviert.</summary>
public sealed class MusicWidget : Widget
{
    private readonly Border _cover = new() { CornerRadius = new CornerRadius(12) };
    private readonly TextBlock _coverGlyph = Ui.Glyph("\uE8D6", 30, "TextFaintBrush");
    private readonly TextBlock _title = Ui.Text("", 16, weight: FontWeights.SemiBold, display: true);
    private readonly TextBlock _artist = Ui.Text("", 13, "TextDimBrush");
    private readonly TextBlock _source = Ui.Text("", 11, "TextFaintBrush");
    private readonly TextBlock _times = Ui.Text("", 11, "TextFaintBrush");
    private readonly ProgressLine _progress = new() { Interactive = true };
    private Button _shuffle = null!, _previous = null!, _play = null!, _next = null!, _repeat = null!;
    private Grid _bottom = null!;
    private StackPanel _controls = null!;
    private byte[]? _shownCover;
    private bool _ticking;

    protected override void Build()
    {
        Margin = new Thickness(14);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        _cover.Res(Border.BackgroundProperty, "CardBrush");
        _cover.Child = _coverGlyph;
        _cover.VerticalAlignment = VerticalAlignment.Center;
        // Quadratisches Cover, das mit der Widget-Höhe mitwächst.
        SizeChanged += (_, e) => _cover.Width = _cover.Height = Math.Min(e.NewSize.Height, e.NewSize.Width * 0.36);
        Children.Add(_cover);

        _shuffle = Ui.Icon("\uE8B1", () => _ = App.Media.ToggleShuffleAsync(), "Zufallswiedergabe", 13, 30);
        _previous = Ui.Icon("\uE892", () => _ = App.Media.PreviousAsync(), "Vorheriger Titel", 15, 34);
        _play = Ui.Icon("\uE768", () => _ = App.Media.PlayPauseAsync(), "Wiedergabe/Pause", 18, 40);
        _next = Ui.Icon("\uE893", () => _ = App.Media.NextAsync(), "Nächster Titel", 15, 34);
        _repeat = Ui.Icon("\uE8EE", () => _ = App.Media.ToggleRepeatAsync(), "Wiederholen", 13, 30);
        _controls = Ui.Row(3, _shuffle, _previous, _play, _next, _repeat);
        _controls.HorizontalAlignment = HorizontalAlignment.Left;
        _controls.Margin = new Thickness(-8, 2, 0, 0);

        _times.HorizontalAlignment = HorizontalAlignment.Right;
        _bottom = Ui.Columns((Ui.Star, _progress), (Ui.Auto, _times));
        _times.Margin = new Thickness(10, 0, 0, 0);
        _source.Cursor = Cursors.Hand;
        _source.MouseLeftButtonUp += (_, e) => { App.Media.NextSource(); e.Handled = true; };
        _progress.Seek += share => { if (App.Media.State is { CanSeek: true } s) _ = App.Media.SeekAsync(s.Duration * share); };

        var info = Ui.Column(1, _title, _artist, _source, _bottom, _controls);
        info.VerticalAlignment = VerticalAlignment.Center;
        info.Margin = new Thickness(16, 0, 2, 0);
        Children.Add(info.At(0, 1));
    }

    public override void Start() { App.Media.Changed += OnChanged; Update(); }

    public override void Stop()
    {
        App.Media.Changed -= OnChanged;
        SetTicking(false);
    }

    private void OnChanged() => App.Ui(Update);

    private void SetTicking(bool on)
    {
        if (_ticking == on) return;
        _ticking = on;
        if (on) App.Ticker.Tick += UpdateProgress; else App.Ticker.Tick -= UpdateProgress;
    }

    private void Update()
    {
        var state = App.Media.State;
        if (state is null)
        {
            SetTicking(false);
            _title.Text = "Keine Wiedergabe";
            _artist.Text = App.Media.Available ? Os.Pick("Starte Musik in Spotify, im Browser oder einem anderen Player", "Starte Musik in Spotify oder Apple Music") : Os.Pick("Die Windows-Mediensteuerung ist nicht verfügbar", "Erlaube VortexUI unter Datenschutz > Automation, Spotify und Musik zu steuern");
            _artist.TextWrapping = TextWrapping.Wrap;
            _source.Text = "";
            _bottom.Visibility = _controls.Visibility = _source.Visibility = Visibility.Collapsed;
            SetCover(null);
            return;
        }
        _artist.TextWrapping = TextWrapping.NoWrap;
        _controls.Visibility = _source.Visibility = Visibility.Visible;
        _title.Text = state.Title.Length > 0 ? state.Title : "Unbekannter Titel";
        _title.ToolTip = _title.Text;
        _artist.Text = state.Artist.Length > 0 ? state.Artist : "Unbekannter Interpret";
        _source.Text = state.SourceCount > 1 ? $"{state.SourceName}  ·  {state.SourceCount} Quellen, klicken zum Wechseln" : state.SourceName;
        _play.Content = state.IsPlaying ? "\uE769" : "\uE768";
        _play.IsEnabled = state.CanPlayPause;
        _next.IsEnabled = state.CanNext;
        _previous.IsEnabled = state.CanPrevious;
        Toggle(_shuffle, state.Shuffle);
        Toggle(_repeat, state.Repeat);
        _bottom.Visibility = state.Duration > TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
        _progress.Interactive = state.CanSeek;
        SetCover(state.Cover);
        SetTicking(state.IsPlaying && state.Duration > TimeSpan.Zero);
        UpdateProgress();
    }

    private static void Toggle(Button button, bool? state)
    {
        button.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        button.SetResourceReference(Control.ForegroundProperty, state == true ? "AccentBrightBrush" : "TextFaintBrush");
    }

    private void UpdateProgress()
    {
        if (App.Media.State is not { } s || s.Duration <= TimeSpan.Zero) return;
        _progress.Value = s.CurrentPosition / s.Duration;
        _times.Text = $"{Format(s.CurrentPosition)} / {Format(s.Duration)}";
    }

    private static string Format(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    private void SetCover(byte[]? data)
    {
        if (ReferenceEquals(data, _shownCover) && data is not null) return;
        _shownCover = data;
        if (IconService.FromBytes(data, 260) is { } image)
        {
            _cover.Background = Paint.Picture(image);
            _cover.Child = null;
            Anim.FadeIn(_cover, 300, 0);
        }
        else
        {
            _cover.Res(Border.BackgroundProperty, "CardBrush");
            _cover.Child = _coverGlyph;
        }
    }
}
