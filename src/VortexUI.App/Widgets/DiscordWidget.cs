using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Der laufende Discord-Anruf: Teilnehmer, Mikrofon, Ton, Lautstärke und Auflegen.</summary>
public sealed class DiscordWidget : Widget
{
    private const double ListFrom = 160, MessageFrom = 126; // Innenhöhe, darunter bleibt nur Platz für Kopf und Bedienung.

    private readonly TextBlock _title = Ui.Text("", 15.5, weight: FontWeights.SemiBold, display: true);
    private readonly TextBlock _detail = Ui.Text("", 12.5, "TextDimBrush");
    private readonly StackPanel _list = new();
    private readonly StackPanel _message = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly Dictionary<string, PersonRow> _rows = [];
    private readonly Slider _volume = new() { Maximum = 100, SmallChange = 2, LargeChange = 10, Margin = new Thickness(6, 0, 10, 0) };
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private ScrollViewer _scroll = null!;
    private Grid _middle = null!;
    private Button _mic = null!, _deaf = null!, _sound = null!, _hangUp = null!;
    private Grid _controls = null!;
    private bool _loading, _running;
    private long _touched;

    private DiscordService Discord => App.Discord;

    protected override void Build()
    {
        var badge = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(11), Child = Ui.Glyph("\uE717", 16), Margin = new Thickness(0, 0, 12, 0) }.Res(Border.BackgroundProperty, "AccentGradient");
        var text = Ui.Column(1, _title, _detail);
        text.VerticalAlignment = VerticalAlignment.Center;
        _scroll = Ui.Scroll(_list);
        _scroll.Margin = new Thickness(0, 10, -6, 0);

        _mic = Ui.Icon("\uE720", () => _ = Discord.ToggleMuteAsync(), "Mikrofon", 16, 38);
        _deaf = Ui.Icon("\uE7F6", () => _ = Discord.ToggleDeafAsync(), "Ton", 16, 38);
        _sound = Ui.Icon("\uE767", () => { if (Discord.Volume is { } v) Discord.SetVolumeMuted(!v.Muted); }, "Discord in Windows stummschalten", 15, 34);
        _hangUp = Ui.Icon("\uE778", () => _ = Discord.HangUpAsync(), "Auflegen", 17, 40);
        _hangUp.Res(Control.BackgroundProperty, "DangerBrush").Foreground = Brushes.White;
        AutomationProperties.SetName(_volume, "Lautstärke von Discord");
        _volume.ValueChanged += (_, _) => { if (_loading) return; _touched = Environment.TickCount64; Discord.SetVolume(_volume.Value / 100); };
        _volume.MouseWheel += (_, e) => { _volume.Value += Math.Sign(e.Delta) * 2; e.Handled = true; };
        _controls = Ui.Columns((Ui.Auto, _mic), (Ui.Auto, _deaf), (Ui.Auto, _sound), (Ui.Star, _volume), (Ui.Auto, _hangUp));
        _controls.Margin = new Thickness(-4, 10, 0, 0);

        Rows(16, (Ui.Auto, Ui.Columns((Ui.Auto, badge), (Ui.Star, text))), (Ui.Star, _middle = new Grid { Children = { _scroll, _message } }), (Ui.Auto, _controls));
        SizeChanged += (_, _) => Fold();
        _middle.SizeChanged += (_, _) => FitMessage();
        _clock.Tick += (_, _) => ShowDetail();
    }

    public override void Start()
    {
        _running = true;
        Discord.Changed += Update;
        Discord.SpeakingChanged += UpdateSpeaking;
        Discord.VolumeChanged += UpdateVolume;
        Discord.Acquire();
        if (!Covered) Discord.Watch();
        Update();
    }

    public override void Stop()
    {
        _running = false;
        _clock.Stop();
        Discord.Changed -= Update;
        Discord.SpeakingChanged -= UpdateSpeaking;
        Discord.VolumeChanged -= UpdateVolume;
        if (!Covered) Discord.Unwatch();
        Discord.Release();
    }

    protected override void OnCovered(bool covered)
    {
        if (!_running) return;
        // Die Verbindung bleibt, nur das Nachsehen bei Windows ruht.
        if (covered) { Discord.Unwatch(); _clock.Stop(); } else { Discord.Watch(); Update(); }
    }

    public override IEnumerable<MenuItem> MenuItems()
    {
        yield return Ui.MenuItem("Discord öffnen", "\uE8A7", DiscordService.OpenDiscord);
        if (Discord.IsLinked) yield return Ui.MenuItem("Verbindung zu Discord trennen", "\uE8BB", () => _ = Discord.UnlinkAsync());
        else if (Discord.CanLink) yield return Ui.MenuItem("Mit Discord verbinden", "\uE71B", () => _ = Discord.LinkAsync());
        else yield return Ui.MenuItem("Discord einrichten", "\uE713", () => App.ShowSettings("services"));
    }

    private void Update()
    {
        if (!_running) return;
        var connected = Discord.State == DiscordState.Connected;
        var call = Discord.Call;
        _title.Text = call is not null ? call.Title(Discord.Me) : Discord.State == DiscordState.NotRunning ? "Discord" : !connected && Discord.MicrophoneBusy ? "Gespräch läuft" : "Kein Anruf";
        _title.ToolTip = call is null ? null : _title.Text;
        ShowDetail();
        if (Discord.Since is not null && !Covered) _clock.Start(); else _clock.Stop();

        _mic.Visibility = _deaf.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        _hangUp.Visibility = call is null ? Visibility.Collapsed : Visibility.Visible;
        var voice = Discord.Voice;
        var silent = voice.Mute || voice.Deaf; // Ohne Ton ist in Discord auch das Mikrofon aus.
        Show(_mic, silent ? "\uEC54" : "\uE720", silent, voice.Mute ? "Mikrofon wieder einschalten" : "Mikrofon stummschalten");
        Show(_deaf, voice.Deaf ? "\uE74F" : "\uE7F6", voice.Deaf, voice.Deaf ? "Ton wieder einschalten" : "Ton aus, du hörst niemanden mehr");

        ShowPeople(call);
        ShowMessage(connected, call);
        UpdateVolume();
        Fold();
    }

    private static void Show(Button button, string glyph, bool off, string tip)
    {
        button.Content = glyph;
        button.ToolTip = tip;
        AutomationProperties.SetName(button, tip);
        button.SetResourceReference(Control.ForegroundProperty, off ? "DangerBrush" : "TextBrush");
    }

    private void ShowDetail()
    {
        var parts = new List<string>();
        if (Discord.Call is { } call)
        {
            // Ohne Liste ist die Personenzahl wichtiger als der Server, für beides reicht die Breite selten.
            if (ActualHeight < ListFrom) parts.Add(call.People.Count == 1 ? "Nur du" : $"{call.People.Count} Personen");
            else if (Discord.Server.Length > 0) parts.Add(Discord.Server);
            else if (call.Type is DiscordCall.Direct or DiscordCall.Group) parts.Add("Privater Anruf");
        }
        if (Discord.Since is { } since) { var t = DateTime.Now - since; parts.Add(t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss")); }
        if (Discord.Ping > 0) parts.Add($"{Discord.Ping} ms");
        if (parts.Count == 0) parts.Add(Discord.State switch
        {
            DiscordState.NotRunning => "Nicht geöffnet",
            DiscordState.Connected => Discord.MyName.Length > 0 ? "Angemeldet als " + Discord.MyName : "Verbunden",
            DiscordState.Connecting => "Verbindung wird aufgebaut …",
            DiscordState.Waiting => "Wartet auf deine Zustimmung",
            _ when ActualHeight < MessageFrom => "Zum Verbinden rechtsklicken",
            _ => Discord.MicrophoneBusy ? "Discord benutzt dein Mikrofon" : "Bereit",
        });
        _detail.Text = string.Join("  ·  ", parts);
    }

    private void ShowPeople(DiscordCall? call)
    {
        var people = call?.People ?? [];
        // Du selbst stehst oben, alle anderen in der Reihenfolge ihres Beitritts.
        var order = people.OrderByDescending(p => p.Id == Discord.Me).ToList();
        foreach (var gone in _rows.Keys.Except(order.Select(p => p.Id)).ToList()) { _list.Children.Remove(_rows[gone]); _rows.Remove(gone); }
        for (var i = 0; i < order.Count; i++)
        {
            if (!_rows.TryGetValue(order[i].Id, out var row)) _rows[order[i].Id] = row = new PersonRow(Discord, order[i].Id == Discord.Me);
            if (_list.Children.IndexOf(row) != i) { _list.Children.Remove(row); _list.Children.Insert(i, row); }
            row.Show(order[i]);
        }
        UpdateSpeaking();
    }

    private void ShowMessage(bool connected, DiscordCall? call)
    {
        _message.Children.Clear();
        _message.Visibility = call is null ? Visibility.Visible : Visibility.Collapsed;
        if (call is not null) return;
        void Say(string text, string brush = "TextDimBrush")
        {
            var block = Ui.Text(text, 12.5, brush);
            (block.TextWrapping, block.TextTrimming, block.LineHeight, block.Margin) = (TextWrapping.Wrap, TextTrimming.None, 18, new Thickness(0, 6, 0, 0));
            _message.Children.Add(block);
        }
        void Offer(string text, Action action, string style = "AccentButton")
        {
            var button = Ui.Button(text, action, style);
            (button.HorizontalAlignment, button.Margin) = (HorizontalAlignment.Left, new Thickness(0, 12, 0, 0));
            _message.Children.Add(button);
        }
        switch (Discord.State)
        {
            case DiscordState.NotRunning:
                Say("Sobald Discord läuft, siehst du hier deinen Anruf.");
                Offer("Discord öffnen", DiscordService.OpenDiscord, "CardButton");
                break;
            case DiscordState.NotLinked when Discord.CanLink:
                Say(Discord.Error.Length > 0 ? Discord.Error : "Verbinde das Widget einmal mit Discord. Dann siehst du die Teilnehmer und kannst dich stummschalten und auflegen.");
                Offer("Mit Discord verbinden", () => _ = Discord.LinkAsync());
                break;
            case DiscordState.NotLinked:
                Say("Lautstärke geht schon. Für Teilnehmer, Stummschalten und Auflegen fehlt noch die Anwendungs-ID von Discord.");
                Offer("Einrichten", () => App.ShowSettings("services"));
                break;
            case DiscordState.Waiting:
                Say("Discord fragt dich in seinem Fenster, ob VortexUI deinen Anruf steuern darf. Bestätige das dort.");
                Offer("Discord öffnen", DiscordService.OpenDiscord, "CardButton");
                break;
            case DiscordState.Connecting:
                if (Discord.Error.Length > 0) Say(Discord.Error + " Der nächste Versuch läuft von selbst.");
                break;
            default:
                Say(connected && Discord.Error.Length > 0 ? Discord.Error : "Tritt in Discord einem Sprachkanal bei oder nimm einen Anruf an, dann erscheint er hier.", Discord.Error.Length > 0 ? "TextBrush" : "TextFaintBrush");
                break;
        }
    }

    private void UpdateSpeaking() { foreach (var (id, row) in _rows) row.ShowSpeaking(Discord.Speaking.Contains(id)); }

    private void UpdateVolume()
    {
        var volume = Discord.State == DiscordState.NotRunning ? null : Discord.Volume;
        _controls.Visibility = volume is null && Discord.State != DiscordState.Connected ? Visibility.Collapsed : Visibility.Visible;
        _sound.IsEnabled = _volume.IsEnabled = volume is not null;
        _volume.ToolTip = volume is null ? "Geht, sobald Discord zum ersten Mal Ton ausgibt" : $"Lautstärke von Discord: {volume.Value.Level * 100:0} %{(volume.Value.Muted ? ", stumm" : "")}";
        if (volume is not { } v) { _volume.Opacity = 0.35; return; }
        _loading = true;
        if (!_volume.IsMouseCaptureWithin && Environment.TickCount64 - _touched > 1200) _volume.Value = Math.Round(v.Level * 100);
        _loading = false;
        _volume.Opacity = v.Muted ? 0.45 : 1;
        Show(_sound, VolumeControl.Glyph(new VolumeState(true, v.Level, v.Muted, "")), v.Muted, v.Muted ? "Discord in Windows wieder laut" : "Discord in Windows stummschalten");
    }

    /// <summary>In einem flachen Widget bleiben nur Kopf und Bedienung.</summary>
    private void Fold()
    {
        var tall = ActualHeight >= ListFrom;
        _scroll.Visibility = tall && Discord.Call is not null ? Visibility.Visible : Visibility.Collapsed;
        // Ohne Anruf trägt die Nachricht den Knopf zum Verbinden und bleibt deshalb, solange sie passt.
        _message.Visibility = Discord.Call is null && ActualHeight >= MessageFrom ? Visibility.Visible : Visibility.Collapsed;
        FitMessage();
        ShowDetail();
    }

    /// <summary>Reicht der Platz nicht für Text und Knopf, bleibt der Knopf. Den Text zeigt er dann als Hinweis.</summary>
    private void FitMessage()
    {
        if (_message.Visibility != Visibility.Visible || _middle.ActualWidth <= 0 || _message.Children is not [TextBlock text, Button button]) return;
        text.Visibility = Visibility.Visible;
        _message.Measure(new Size(_middle.ActualWidth, double.PositiveInfinity));
        var fits = _message.DesiredSize.Height <= _middle.ActualHeight + 1;
        text.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
        button.ToolTip = fits ? null : text.Text;
    }

    private sealed class PersonRow : StackPanel
    {
        private static readonly Brush Talking = ThemeService.Solid(Color.FromRgb(0x3B, 0xD6, 0x71));

        private readonly DiscordService _discord;
        private readonly bool _me;
        private readonly Ellipse _face = new() { Width = 28, Height = 28 };
        private readonly TextBlock _initial = Ui.Text("", 13, weight: FontWeights.SemiBold);
        private readonly Border _ring = new() { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 10, 0) };
        private readonly TextBlock _name = Ui.Text("", 13.5);
        private readonly TextBlock _state = Ui.Glyph("", 13, "DangerBrush");
        private readonly TextBlock _percent = Ui.Text("", 11.5, "TextFaintBrush");
        private readonly DispatcherTimer _apply = new() { Interval = TimeSpan.FromMilliseconds(120) };
        private readonly Button? _open;
        private Slider? _slider;
        private Button? _mute;
        private Grid? _more;
        private DiscordPerson? _person;
        private string? _shown;
        private bool _loading;

        public PersonRow(DiscordService discord, bool me)
        {
            (_discord, _me) = (discord, me);
            _initial.HorizontalAlignment = HorizontalAlignment.Center;
            _face.SetResourceReference(Shape.FillProperty, "AccentSoftBrush");
            _ring.Child = new Grid { Children = { _face, _initial } };
            (_state.Margin, _percent.Margin) = (new Thickness(8, 0, 6, 0), new Thickness(8, 0, 0, 0));
            var line = Ui.Columns((Ui.Auto, _ring), (Ui.Star, _name), (Ui.Auto, _percent), (Ui.Auto, _state));
            _apply.Tick += (_, _) => { _apply.Stop(); if (_person is not null) _ = _discord.SetPersonVolumeAsync(_person.Id, _slider!.Value); };
            if (me) { line.Margin = new Thickness(4, 3, 4, 3); Children.Add(line); return; }
            _open = Ui.Button(line, Expand, "GhostButton", "Nur für dich lauter oder leiser stellen");
            (_open.Padding, _open.HorizontalContentAlignment) = (new Thickness(4, 3, 4, 3), HorizontalAlignment.Stretch);
            Children.Add(_open);
        }

        private void Expand()
        {
            if (_more is not null) { Children.Remove(_more); _more = null; return; }
            _slider = new Slider { Maximum = 200, SmallChange = 5, LargeChange = 20, Margin = new Thickness(4, 0, 8, 0) };
            _slider.ValueChanged += (_, _) => { if (_loading) return; _percent.Text = $"{_slider.Value:0} %"; if (!_apply.IsEnabled) _apply.Start(); };
            _mute = Ui.Icon("\uE767", () => { if (_person is not null) _ = _discord.SetPersonMutedAsync(_person.Id, !_person.MutedByMe); }, "Nur für mich stummschalten", 13, 30);
            _more = Ui.Columns((Ui.Auto, _mute), (Ui.Star, _slider));
            _more.Margin = new Thickness(44, 0, 0, 4);
            Children.Add(_more);
            if (_person is not null) Show(_person);
        }

        public void Show(DiscordPerson person)
        {
            _person = person;
            if (_open is not null) AutomationProperties.SetName(_open, "Lautstärke für " + person.Name);
            _name.Text = _me ? person.Name + " (du)" : person.Name;
            _name.SetResourceReference(TextBlock.ForegroundProperty, person.Muted || person.MutedByMe ? "TextDimBrush" : "TextBrush");
            _state.Text = person.Deafened ? "\uE74F" : person.Muted ? "\uEC54" : "";
            _state.ToolTip = person.Deafened ? "Hat den Ton aus" : person.Muted ? "Mikrofon ist aus" : null;
            _percent.Text = _me ? "" : person.MutedByMe ? "für dich stumm" : Math.Abs(person.Volume - 100) >= 1 || _more is not null ? $"{person.Volume:0} %" : "";
            if (_more is not null)
            {
                _loading = true;
                AutomationProperties.SetName(_slider!, "Lautstärke von " + person.Name);
                if (!_slider!.IsMouseCaptureWithin && !_apply.IsEnabled) _slider.Value = person.Volume;
                _loading = false;
                _slider.Opacity = person.MutedByMe ? 0.45 : 1;
                _mute!.Content = person.MutedByMe ? "\uE74F" : "\uE767";
                _mute.SetResourceReference(Control.ForegroundProperty, person.MutedByMe ? "DangerBrush" : "TextBrush");
            }
            if (_shown == person.Id + person.Avatar) return;
            _shown = person.Id + person.Avatar;
            _initial.Text = person.Name.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(person.Name).ToUpperInvariant() : "?";
            _initial.Visibility = Visibility.Visible;
            _face.SetResourceReference(Shape.FillProperty, "AccentSoftBrush");
            LoadFace(person, _shown);
        }

        private async void LoadFace(DiscordPerson person, string wanted)
        {
            try
            {
                if (await _discord.AvatarAsync(person) is not { } image || _shown != wanted) return;
                _face.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                _initial.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) { Log.Warn("Profilbild: " + ex.Message); }
        }

        public void ShowSpeaking(bool speaking) => _ring.BorderBrush = speaking ? Talking : Brushes.Transparent;
    }
}
