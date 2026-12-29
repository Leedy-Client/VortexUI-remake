using System.Globalization;
using System.Net.Http;
using System.Windows.Input;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Wetter von open-meteo.com. Ohne gewählten Ort wird nichts abgefragt und auch kein Beispielwert gezeigt.</summary>
public sealed class WeatherWidget : Widget
{
    private readonly Grid _content = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private WeatherReport? _report;
    private DateTime _loaded;

    protected override void Build()
    {
        Margin = new Thickness(18, 12, 18, 12);
        Children.Add(_content);
        _timer.Tick += (_, _) => _ = LoadAsync();
        SizeChanged += (_, _) => { if (_report is not null) Show(); };
    }

    public override void Start() => _ = LoadAsync();
    public override void Stop() => _timer.Stop();

    private async Task LoadAsync()
    {
        _timer.Stop();
        if (!double.TryParse(Option("lat"), CultureInfo.InvariantCulture, out var lat) || !double.TryParse(Option("lon"), CultureInfo.InvariantCulture, out var lon))
        {
            ShowMessage("Noch kein Ort gewählt", "Ort festlegen", Host.Configure);
            return;
        }
        try
        {
            _report = await WeatherClient.GetAsync(lat, lon);
            _loaded = DateTime.Now;
            _timer.Interval = TimeSpan.FromMinutes(20);
            Show();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            Log.Warn("Wetter: " + ex.Message);
            _timer.Interval = TimeSpan.FromMinutes(2);
            // Ältere Werte bleiben mit Zeitangabe stehen, statt als aktuell zu gelten.
            if (_report is not null && DateTime.Now - _loaded < TimeSpan.FromHours(3)) Show();
            else ShowMessage("Wetterdienst nicht erreichbar", "Erneut versuchen", () => _ = LoadAsync());
        }
        _timer.Start();
    }

    private void ShowMessage(string text, string action, Action click)
    {
        _report = null;
        var button = Ui.Button(action, click, "CardButton");
        button.HorizontalAlignment = HorizontalAlignment.Center;
        var label = Ui.Text(text, 13, "TextDimBrush");
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var column = Ui.Column(10, Ui.Glyph("\uE753", 26, "TextFaintBrush"), label, button);
        column.VerticalAlignment = VerticalAlignment.Center;
        _content.Children.Clear();
        _content.Children.Add(column);
    }

    private void Show()
    {
        var r = _report!;
        _content.Children.Clear();
        var temperature = Ui.Text($"{Math.Round(r.Temperature)} °C", 34, weight: FontWeights.SemiBold);
        var place = Ui.Row(5, Ui.Glyph("\uE707", 12, "TextFaintBrush"), Ui.Text(Option("place"), 12.5, "TextFaintBrush"));
        var stale = DateTime.Now - _loaded > TimeSpan.FromMinutes(45) ? $" · Stand {_loaded:HH:mm}" : "";
        var detail = Ui.Text($"Gefühlt {Math.Round(r.FeelsLike)}° · Wind {Math.Round(r.Wind)} km/h · {r.Humidity} %{stale}", 11.5, "TextFaintBrush");
        var text = Ui.Column(1, temperature, Ui.Text(WeatherClient.Describe(r.Code), 14), place, detail);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(20, 0, 0, 0);
        // Open-Meteo verlangt den Link direkt neben den Daten.
        var source = Ui.Button(Ui.Text("Open-Meteo.com", 10, "TextFaintBrush"), () => Launcher.Open("https://open-meteo.com/", "Open-Meteo.com"), "GhostButton", "Wetterdaten: Open-Meteo.com, Lizenz CC BY 4.0");
        source.Padding = new Thickness(2, 0, 2, 0);
        var symbol = Ui.Column(0, WeatherArt.Create(r.Code, r.IsDay, 74), source);
        symbol.VerticalAlignment = VerticalAlignment.Center;
        var now = Ui.Columns((Ui.Auto, symbol), (Ui.Star, text));

        var showForecast = ActualHeight >= 172 && Flag("forecast", true);
        if (!showForecast) { _content.Children.Add(now); return; }
        var days = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var day in r.Days.Skip(1).Take(4))
        {
            var label = Ui.Text(day.Date.ToString("ddd", German), 11, "TextFaintBrush");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var icon = WeatherArt.Create(day.Code, true, 24);
            var range = Ui.Text($"{Math.Round(day.Max)}° / {Math.Round(day.Min)}°", 11);
            range.HorizontalAlignment = HorizontalAlignment.Center;
            days.Children.Add(Ui.Column(1, label, icon, range));
        }
        var grid = new Grid { RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
        grid.Children.Add(now);
        grid.Children.Add(days.At(1));
        _content.Children.Add(grid);
    }

    public override void BuildConfig(Form form)
    {
        FlagRow(form, "Vorhersage anzeigen", "Benötigt etwas mehr Höhe", "forecast", true, () => { if (_report is not null) Show(); });
        var results = new StackPanel();
        var box = new TextBox { MinWidth = 260 };
        var current = Ui.Text(Option("place") is { Length: > 0 } p ? $"Aktueller Ort: {p}" : "Noch kein Ort gewählt", 13, "TextDimBrush");
        async void Search()
        {
            if (box.Text.Trim().Length < 2) return;
            results.Children.Clear();
            results.Children.Add(Ui.Text("Suche …", 12.5, "TextFaintBrush"));
            try
            {
                var places = await WeatherClient.FindPlacesAsync(box.Text.Trim());
                results.Children.Clear();
                if (places.Count == 0) results.Children.Add(Ui.Text("Kein Ort gefunden.", 12.5, "TextFaintBrush"));
                foreach (var place in places)
                {
                    var button = Ui.Button(Ui.Column(0, Ui.Text(place.Name, 13), Ui.Text(place.Region, 11.5, "TextFaintBrush")), () =>
                    {
                        SetOption("place", place.Name);
                        SetOption("lat", place.Latitude.ToString("F3", CultureInfo.InvariantCulture));
                        SetOption("lon", place.Longitude.ToString("F3", CultureInfo.InvariantCulture));
                        current.Text = $"Aktueller Ort: {place.Name}";
                        results.Children.Clear();
                        _ = LoadAsync();
                    }, "GhostButton");
                    button.HorizontalContentAlignment = HorizontalAlignment.Left;
                    results.Children.Add(button);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                results.Children.Clear();
                results.Children.Add(Ui.Text("Die Ortssuche ist gerade nicht erreichbar.", 12.5, "DangerBrush"));
            }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Search(); } };
        form.Group("Ort");
        form.Custom(Ui.Column(8, current, Ui.Row(8, box, Ui.Button("Suchen", Search, "CardButton")), results));
        form.Info("Die Wetterdaten kommen von open-meteo.com. Übertragen werden nur dein Suchbegriff und die Koordinaten des gewählten Ortes. Der Standort des PCs wird nicht ermittelt.");
    }
}

/// <summary>Gezeichnete Wettersymbole statt einer einfarbigen Symbolschrift.</summary>
public static class WeatherArt
{
    private static readonly Geometry Cloud = Frozen("M22,70 A17,17 0 0 1 22,36 A24,24 0 0 1 66,27 A20,20 0 0 1 80,66 A6,6 0 0 1 76,70 Z");
    private static readonly Geometry Moon = Frozen("M60,14 A34,34 0 1 0 88,62 A28,28 0 0 1 60,14 Z");
    private static readonly Geometry Bolt = Frozen("M52,62 L38,82 L49,82 L43,99 L64,76 L52,76 L58,62 Z");

    private static Geometry Frozen(string data) { var g = Geometry.Parse(data); g.Freeze(); return g; }

    public static FrameworkElement Create(int code, bool day, double size)
    {
        var group = new DrawingGroup();
        using (var dc = Paint.On(group))
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 100, 104));
            var sun = Paint.Radial(Color.FromRgb(0xFF, 0xE9, 0xA8), Color.FromRgb(0xFF, 0xB0, 0x3A));
            var moon = Paint.Linear(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xB9, 0xA8, 0xFF), 70);
            var cloud = Paint.Linear(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xB4, 0xAA, 0xD8), 90);
            var dark = Paint.Linear(Color.FromRgb(0xA9, 0xA2, 0xC8), Color.FromRgb(0x6E, 0x67, 0x92), 90);

            void Star(double cx, double cy, double r)
            {
                if (!day) { dc.PushTransform(Paint.Matrix(r / 30, 0, 0, r / 30, cx - 60 * r / 30, cy - 46 * r / 30)); dc.DrawGeometry(moon, null, Moon); dc.Pop(); return; }
                var ray = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x5C)), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                for (var i = 0; i < 8; i++)
                {
                    var a = i * Math.PI / 4;
                    dc.DrawLine(ray, new Point(cx + Math.Cos(a) * r * 1.35, cy + Math.Sin(a) * r * 1.35), new Point(cx + Math.Cos(a) * r * 1.7, cy + Math.Sin(a) * r * 1.7));
                }
                dc.DrawEllipse(sun, null, new Point(cx, cy), r, r);
            }
            void Drops(Color color, bool snow, int count)
            {
                var brush = new SolidColorBrush(color);
                for (var i = 0; i < count; i++)
                {
                    double x = 50 + (i - (count - 1) / 2.0) * 15, y = 80 + i % 2 * 8;
                    if (snow) dc.DrawEllipse(brush, null, new Point(x, y + 4), 3.4, 3.4);
                    else dc.DrawLine(new Pen(brush, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(x + 2, y - 2), new Point(x - 2, y + 9));
                }
            }

            switch (code)
            {
                case 0: Star(50, 50, 24); break;
                case 1 or 2: Star(66, 32, 17); dc.PushTransform(new TranslateTransform(-4, 10)); dc.DrawGeometry(cloud, null, Cloud); dc.Pop(); break;
                case 45 or 48:
                    dc.DrawGeometry(dark, null, Cloud);
                    for (var i = 0; i < 3; i++) dc.DrawLine(new Pen(cloud, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(18 + i * 6, 78 + i * 9), new Point(80 - i * 4, 78 + i * 9));
                    break;
                case >= 71 and <= 77 or 85 or 86: dc.DrawGeometry(cloud, null, Cloud); Drops(Colors.White, true, code is 71 or 85 or 77 ? 3 : 5); break;
                case >= 95: dc.DrawGeometry(dark, null, Cloud); dc.DrawGeometry(sun, null, Bolt); break;
                case >= 51 and <= 67 or >= 80 and <= 82: dc.DrawGeometry(code is 65 or 82 ? dark : cloud, null, Cloud); Drops(Color.FromRgb(0x7F, 0xB4, 0xFF), false, code is 51 or 61 or 80 ? 3 : 5); break;
                default: dc.DrawGeometry(cloud, null, Cloud); break;
            }
        }
        group.Freeze();
        return new Image { Source = new DrawingImage(group), Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
}
