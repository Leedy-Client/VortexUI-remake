// Startet die Mac-Oberfläche ohne sichtbare Fenster, bedient sie und meldet jeden Fehler aus dem Protokoll. Rückgabewert 0 = alles in Ordnung.
// Läuft auf jedem System, unter Windows und Linux ohne alles, was VortexUI von macOS abfragt.
// Aufruf: dotnet run --project tests/VortexUI.Mac.Tests -- [Ordner für Bilder] [nur=Teil des Namens] [teil=1/3] [daten=Ordner] [vorschau]
// Mit „teil“ laufen mehrere Prozesse nebeneinander, jeder mit eigenem Datenordner. „daten“ gibt Einstellungen und Layouts vor,
// „vorschau“ startet den Desktop in einem normalen Fenster statt über den ganzen Bildschirm.
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VortexUI.App;
using VortexUI.Core;
using VortexUI.Platform;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using MenuItem = System.Windows.Controls.MenuItem;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;
using Window = System.Windows.Window;

string? Argument(string name) => args.FirstOrDefault(a => a.StartsWith(name + "="))?[(name.Length + 1)..];
var pictures = args.FirstOrDefault(a => !a.Contains('=') && a != "vorschau");
var only = Argument("nur");
var part = (Argument("teil") ?? "1/1").Split('/').Select(int.Parse).ToArray();
var preview = args.Contains("vorschau");
Console.OutputEncoding = System.Text.Encoding.UTF8;
var data = Path.Combine(Path.GetTempPath(), "VortexUI.Mac.Tests." + Environment.ProcessId);
Environment.SetEnvironmentVariable("VORTEXUI_DATA", data);
Environment.SetEnvironmentVariable("VORTEXUI_STEAMKEY", Path.Combine(data, "Steam"));
if (pictures is not null) Directory.CreateDirectory(pictures);
if (Argument("daten") is { } given)
{
    Directory.CreateDirectory(data);
    foreach (var file in Directory.GetFiles(given)) File.Copy(file, Path.Combine(data, Path.GetFileName(file)));
}

// Statt vortextools.de nimmt diese Prüfung die Meldungen für die Nutzerzahlen an. Die Zustimmung liegt schon vor, damit keine Frage dazwischenkommt.
var reports = new ConcurrentQueue<string>();
var answers = new ConcurrentQueue<int>();
var inbox = new TcpListener(IPAddress.Loopback, 0);
inbox.Start();
Environment.SetEnvironmentVariable("VORTEXUI_TEST_USAGE", $"http://127.0.0.1:{((IPEndPoint)inbox.LocalEndpoint).Port}/api/ping");
_ = Task.Run(async () => { while (true) using (var client = await inbox.AcceptTcpClientAsync()) await Receive(client.GetStream()); });
new UsageState { Allowed = true }.Save();

int passed = 0, failed = 0, number = 0;
Exception? problem = null;
TaskbarSettings.DockOnly = FilePanel.Unattended = true;
Log.Init("pruefung");
AppBuilder.Configure<VortexApp>().UseSkia().With(VortexApp.Fonts).UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
var host = ((VortexApp)Application.Current!).Host;

// ---------------------------------------------------------------- Werkzeug

void Test(string name, Action body)
{
    // Der Start gehört zu jedem Teil, alles andere verteilt sich reihum.
    if (number++ > 0 && (only is not null && !name.Contains(only, StringComparison.OrdinalIgnoreCase) || number % part[1] != part[0] % part[1])) return;
    var known = Errors().Count;
    problem = null;
    try
    {
        body();
        Wait(60);
        if (problem is not null) throw problem;
        if (Errors().Skip(known).ToList() is { Count: > 0 } errors) throw new Exception(string.Join("\n          ", errors));
        passed++;
        Console.WriteLine($"  ok      {name}");
    }
    catch (Exception ex) { failed++; Console.WriteLine($"  FEHLER  {name}: {ex.Message}\n{ex.StackTrace?.Split('\n').FirstOrDefault(z => z.Contains("VortexUI"))}"); }
}

/// Liest eine Meldung und antwortet mit der nächsten Zahl aus „answers“, sonst mit 204. Bei 0 bricht die Verbindung ohne Antwort ab.
async Task Receive(NetworkStream stream)
{
    var (text, buffer) = ("", new byte[4096]);
    for (int read; !text.EndsWith('}') && (read = await stream.ReadAsync(buffer)) > 0;) text += Encoding.UTF8.GetString(buffer, 0, read);
    var status = answers.TryDequeue(out var given) ? given : 204;
    if (status > 0) await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Probe\r\nConnection: close\r\n\r\n"));
    reports.Enqueue(text);
}

static string Body(string request) => request[(request.IndexOf("\r\n\r\n") + 4)..];

static void True(bool condition, string what) { if (!condition) throw new Exception(what); }
static void Equal<T>(T expected, T actual, string what) => True(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: erwartet „{expected}“, ist „{actual}“");

/// Fehler im Protokoll, jeder mit den ersten Zeilen seiner Aufrufkette.
static List<string> Errors()
{
    if (!File.Exists(Log.CurrentFile)) return [];
    var lines = File.ReadAllLines(Log.CurrentFile);
    return [.. Enumerable.Range(0, lines.Length).Where(i => lines[i].Contains("[FEHLER]")).Select(i => string.Join("\n          ", lines.Skip(i).Take(9)))];
}

/// Lässt die Oberfläche so lange laufen und zeichnet dabei etwa 60 Bilder je Sekunde.
static void Wait(int milliseconds)
{
    var frame = new DispatcherFrame();
    var draw = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Background, (_, _) => AvaloniaHeadlessPlatform.ForceRenderTimerTick());
    DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(milliseconds));
    Dispatcher.UIThread.PushFrame(frame);
    draw.Stop();
}

/// Wartet, bis etwas eingetreten ist, auf einem ausgelasteten Rechner auch länger.
static void Until(Func<bool> done, string what, int seconds = 5) { for (var i = 0; !done(); i++) { if (i == seconds * 20) throw new Exception(what); Wait(50); } }

void Picture(string name, TopLevel window)
{
    var image = window.CaptureRenderedFrame() ?? throw new Exception("kein Bild");
    if (pictures is not null) image.Save(Path.Combine(pictures, name + ".png"));
    // Aufschriften ohne Umbruch müssen ganz in ihre Schaltfläche passen.
    var cut = All<Button>(window).SelectMany(All<TextBlock>).Distinct().Where(t => t.TextWrapping == TextWrapping.NoWrap && Natural(t) > t.Bounds.Width + 1).Select(t => t.Text).ToList();
    if (cut.Count > 0) throw new Exception("Abgeschnitten: " + string.Join(" / ", cut));
}

static double Natural(TextBlock t) => new Avalonia.Media.TextFormatting.TextLayout(t.Text, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight), t.FontSize, null, letterSpacing: t.LetterSpacing).WidthIncludingTrailingWhitespace;

static T Find<T>() where T : Window => Window.All.OfType<T>().LastOrDefault() ?? throw new Exception($"kein Fenster {typeof(T).Name}");
static List<T> All<T>(Visual root) where T : Control => [.. root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible)];
static List<string> Texts(Visual root) => [.. All<TextBlock>(root).Select(t => t.Text ?? "")];
/// Sucht nach dem Namen für die Bedienungshilfen oder nach der Aufschrift.
static T Named<T>(Visual root, string name) where T : Control =>
    All<T>(root).Find(c => AutomationProperties.GetName(c) == name || c is ContentControl { Content: string text } && text == name || c is MenuItem { Header: string header } && header == name)
    ?? All<T>(root).Find(c => Texts(c).Contains(name)) ?? throw new Exception($"kein {typeof(T).Name} „{name}“");

static Point Middle(Control c, Window w) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), w) ?? throw new Exception($"{c.GetType().Name} liegt nicht im Fenster");
static void Press(Window w, Point p, MouseButton button = MouseButton.Left, RawInputModifiers keys = 0) { w.MouseMove(p, keys); w.MouseDown(p, button, keys); if (w.IsVisible) w.MouseUp(p, button, keys); }
static void Click(Window w, Control c, MouseButton button = MouseButton.Left) { if (c.FindAncestorOfType<ScrollViewer>() is not null) { c.BringIntoView(); Wait(30); } Press(w, Middle(c, w), button); }
static void Drag(Window w, Point from, Point to, RawInputModifiers keys = 0)
{
    w.MouseMove(from, keys);
    w.MouseDown(from, MouseButton.Left, keys);
    for (var i = 1; i <= 6; i++) { w.MouseMove(from + (to - from) * (i / 6.0), keys | RawInputModifiers.LeftMouseButton); Wait(16); }
    w.MouseUp(to, MouseButton.Left, keys);
}
static void Key(Window w, PhysicalKey key, RawInputModifiers keys = 0) { w.KeyPressQwerty(key, keys); if (w.IsVisible) w.KeyReleaseQwerty(key, keys); }
/// Bedient ein Fenster, das den Aufrufer warten lässt, sobald es offen ist. Geht das schief, schließt es sich, sonst stünde die Prüfung.
void Later(Action action) => DispatcherTimer.RunOnce(() =>
{
    try { action(); }
    catch (Exception ex) { problem = ex; foreach (var dialog in Window.All.OfType<VxDialog>().ToList()) dialog.Close(); }
}, TimeSpan.FromMilliseconds(250));

/// Dreht jeden Schalter und Regler einmal durch alle Stellungen und zurück.
static void Flip(Window window)
{
    foreach (var box in All<CheckBox>(window)) for (var i = 0; i < 2; i++) { box.IsChecked = !box.IsChecked; Wait(20); }
    foreach (var slider in All<Slider>(window)) { var old = slider.Value; foreach (var value in new[] { slider.Minimum, slider.Maximum, old }) { slider.Value = value; Wait(50); } }
    foreach (var box in All<ComboBox>(window)) { var old = box.SelectedIndex; foreach (var i in Enumerable.Range(0, box.ItemCount).Take(8)) { box.SelectedIndex = i; Wait(20); } box.SelectedIndex = old; }
    foreach (var group in All<RadioButton>(window).Where(b => b.GroupName != "settingsnav").GroupBy(b => b.GetVisualParent()))
    {
        var old = group.FirstOrDefault(b => b.IsChecked == true);
        foreach (var b in group) { b.IsChecked = true; Wait(20); }
        if (old is not null) old.IsChecked = true;
    }
}

/// Legt ein Widget allein auf den Desktop.
WidgetHost Only(string type)
{
    host.Settings.UpdateLayouts(l => l.Active.Widgets.Clear());
    host.Desktop.AddWidget(WidgetRegistry.All.First(w => w.Type == type));
    Wait(200);
    return All<WidgetHost>(Find<DesktopWindow>()).Single();
}

try
{
    Console.WriteLine("Start");
    Test(preview ? "Vorschau startet" : "Desktop startet", () =>
    {
        host.Start(new StartOptions(false, !preview, false, false, preview ? 1 : 0));
        Wait(1500);
        Equal(preview, !host.IsActive, "Vorschau");
        True(Find<DesktopWindow>().ClientSize.Width > 1000, $"Der Desktop ist nur {Find<DesktopWindow>().ClientSize} groß");
        if (part[0] > 1) return; // Den Start macht jeder Teil, die Bilder dazu nur der erste.
        Picture("desktop", Find<DesktopWindow>());
        Picture("dock", Find<DockWindow>());
    });

    Console.WriteLine("Einstellungen");
    foreach (var (id, _, title) in SettingsPages.Entries.Where(e => e.Id.Length > 0))
        Test("Seite " + title, () =>
        {
            host.ShowSettings(id);
            Wait(350);
            var window = Find<SettingsWindow>();
            Picture("seite-" + id, window);
            // Rückfragen, die dabei aufgehen, werden abgebrochen.
            using var cancel = DispatcherTimer.Run(() => { if (Window.All.OfType<VxDialog>().LastOrDefault() is { } dialog) Key(dialog, PhysicalKey.Escape); return true; }, TimeSpan.FromMilliseconds(80));
            Flip(window);
            Wait(150);
        });
    Test("Tastenkombination aufnehmen", () =>
    {
        host.ShowSettings("hotkeys");
        Wait(300);
        var window = Find<SettingsWindow>();
        Click(window, Named<Button>(window, "Nächstes Layout"));
        Key(window, PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
        Equal("Ctrl+Shift+K", host.Settings.Current.Hotkeys.NextLayout, "Neue Belegung");
        Click(window, Named<Button>(window, "Nächstes Layout"));
        Key(window, PhysicalKey.Backspace);
        Equal("", host.Settings.Current.Hotkeys.NextLayout, "Gelöschte Belegung");
    });
    Test("Farbe wählen", () =>
    {
        host.ShowSettings("branding");
        Wait(300);
        var window = Find<SettingsWindow>();
        Click(window, All<ColorField>(window)[0]);
        Wait(200);
        Picture("farbwahl", window);
        True(All<TextBox>(window).Exists(b => b.Text.StartsWith('#')), "Die Farbauswahl ist nicht offen");
        Key(window, PhysicalKey.Escape);
    });

    Console.WriteLine("Widgets");
    foreach (var info in WidgetRegistry.All)
        Test("Widget " + info.Name, () =>
        {
            host.Settings.UpdateLayouts(l => l.Active.Widgets.Clear());
            host.Desktop.AddWidget(info);
            Wait(400);
            Picture("widget-" + info.Type + (info.Preset is null ? "" : "-" + info.Name), Find<DesktopWindow>());
            Later(() => { var dialog = Find<VxDialog>(); Flip(dialog); Click(dialog, Named<Button>(dialog, "Fertig")); });
            All<WidgetHost>(Find<DesktopWindow>()).Single().Configure();
        });
    Test("Rechner", () =>
    {
        var widget = Only("tools.calculator");
        foreach (var key in new[] { "7", "×", "8", "=" }) Click(Find<DesktopWindow>(), Named<Button>(widget, key));
        Equal("56", All<TextBox>(widget)[0].Text, "7 × 8");
    });
    Test("Notiz schreiben", () =>
    {
        var widget = Only("notes");
        Click(Find<DesktopWindow>(), All<TextBox>(widget)[0]);
        Find<DesktopWindow>().KeyTextInput("Milch kaufen");
        Until(() => widget.Instance.Options.GetValueOrDefault("text") == "Milch kaufen", $"Gespeichert ist „{widget.Instance.Options.GetValueOrDefault("text")}“, im Feld steht „{All<TextBox>(widget)[0].Text}“");
    });
    Test("Aufgabe anlegen und abhaken", () =>
    {
        var (desktop, widget) = (Find<DesktopWindow>(), Only("todo"));
        Click(desktop, Named<Button>(widget, "Aufgabe hinzufügen"));
        desktop.KeyTextInput("Müll rausbringen");
        Key(desktop, PhysicalKey.Enter);
        Wait(100);
        Click(desktop, All<CheckBox>(widget)[0]);
        Wait(100);
        True(widget.Instance.Options["items"].Contains("rausbringen") && widget.Instance.Options["items"].Contains("true"), widget.Instance.Options["items"]);
        Picture("aufgabe", desktop);
    });
    Test("Weltuhr und Datum einstellen", () =>
    {
        var clock = Only("clock.world");
        Later(() => { var dialog = Find<VxDialog>(); All<ComboBox>(dialog)[0].SelectedIndex = 0; Wait(50); Click(dialog, Named<Button>(dialog, "Fertig")); });
        clock.Configure();
        Equal("Europe/London,Asia/Tokyo", clock.Instance.Options["places"], "Orte ohne den ersten");
        var days = Only("days");
        Later(() =>
        {
            var dialog = Find<VxDialog>();
            var date = All<TextBox>(dialog)[1];
            foreach (var text in new[] { "24.12.2030", "Unsinn" }) { date.Focus(); date.Text = text; All<TextBox>(dialog)[0].Focus(); Wait(30); }
            Equal("24.12.2030", date.Text, "Nach einer unlesbaren Eingabe");
            Picture("tage-konfigurieren", dialog);
            Click(dialog, Named<Button>(dialog, "Fertig"));
        });
        days.Configure();
        Equal("2030-12-24", days.Instance.Options["date"], "Gespeichertes Datum");
    });
    Test("Themes wechseln nach der Uhr", () =>
    {
        host.Theme.Select("torii");
        host.Settings.Update(SettingsSection.None, s => s.Theme.Schedule = new ThemeSchedule { Enabled = true, Day = "aurora", Night = "aurora" });
        Until(() => host.Settings.Current.Theme.Preset == "aurora", "Der Wechsel bleibt aus");
        host.Theme.Select("torii");
        Wait(1300);
        Equal("torii", host.Settings.Current.Theme.Preset, "Von Hand gewähltes Design");
        host.Settings.Update(SettingsSection.None, s => s.Theme.Schedule.Enabled = false);
    });
    Test("Widget verschieben und vergrößern", () =>
    {
        var (desktop, widget) = (Find<DesktopWindow>(), Only("clock.small"));
        host.Desktop.SetEditMode(true);
        Wait(200);
        var before = (widget.Instance.X, widget.Instance.Y, widget.Instance.Width);
        Drag(desktop, Middle(widget, desktop), Middle(widget, desktop) + new Point(260, 180), RawInputModifiers.Alt); // Mit Alt rastet nichts ein.
        True(Math.Abs(widget.Instance.X - before.X - 260) < 2 && Math.Abs(widget.Instance.Y - before.Y - 180) < 2, $"von {before} nach {widget.Instance.X}, {widget.Instance.Y}");
        var corner = widget.TranslatePoint(new Point(widget.Bounds.Width - 4, widget.Bounds.Height - 4), desktop)!.Value;
        Drag(desktop, corner, corner + new Point(120, 60), RawInputModifiers.Alt);
        True(Math.Abs(widget.Instance.Width - before.Width - 120) < 2, $"Breite {widget.Instance.Width} statt {before.Width + 120}");
        Picture("bearbeiten", desktop);
        host.Desktop.SetEditMode(false);
    });
    Test("Kontextmenü des Desktops", () =>
    {
        var desktop = Find<DesktopWindow>();
        host.Settings.UpdateLayouts(l => l.Active.Widgets.Clear());
        Press(desktop, new Point(500, 500), MouseButton.Right);
        Wait(200);
        var add = Named<MenuItem>(desktop, "Widget hinzufügen");
        desktop.MouseMove(Middle(add, desktop));
        Wait(600);
        Picture("kontextmenue", desktop);
        True(All<MenuItem>(desktop).Exists(i => i.Header as string == "Musik"), "Das Untermenü geht nicht auf");
        Key(desktop, PhysicalKey.Escape);
        Key(desktop, PhysicalKey.Escape);
        Wait(200);
        Equal(0, All<MenuItem>(desktop).Count, "Offene Menüpunkte nach Esc");
    });
    Test("Layouts wechseln", () =>
    {
        for (var i = 0; i < 3; i++) { host.NextLayout(); Wait(300); }
        Picture("layout", Find<DesktopWindow>());
    });
    foreach (var preset in ThemeService.Presets)
        Test("Design " + preset.Name, () =>
        {
            host.Theme.Select(preset.Id);
            Wait(1300);
            Equal(preset.Id, host.Settings.Current.Theme.Preset, "Gewähltes Design");
            Picture("design-" + preset.Id, Find<DesktopWindow>());
        });
    Test("Eigenes Bild als Hintergrund", () =>
    {
        var file = Path.Combine(data, "bild.png");
        using (var bitmap = new SkiaSharp.SKBitmap(1200, 800))
        {
            bitmap.Erase(SkiaSharp.SKColors.OrangeRed);
            using var stream = File.Create(file);
            bitmap.Encode(stream, SkiaSharp.SKEncodedImageFormat.Png, 90);
        }
        host.Settings.Update(SettingsSection.Desktop, s => (s.Desktop.Mode, s.Desktop.WallpaperPath) = (WallpaperMode.Single, file));
        Wait(1300);
        Picture("eigenes-bild", Find<DesktopWindow>());
        host.Settings.Update(SettingsSection.Desktop, s => s.Desktop.Mode = WallpaperMode.Theme);
    });

    Console.WriteLine("Dock und Startmenü");
    Test("Welle im Dock", () =>
    {
        var dock = Find<DockWindow>();
        double Largest() => All<Button>(dock).Max(b => b.RenderTransform?.Value.M11 ?? 1);
        dock.MouseMove(Middle(All<Button>(dock)[2], dock));
        Until(() => Largest() > 1.6, "Das Symbol unter dem Zeiger wächst nicht");
        Picture("dock-welle", dock);
        dock.MouseMove(new Point(4, 4));
        Until(() => Largest() < 1.01, "Nach dem Verlassen bleibt die Welle stehen");
    });
    Test("Kontextmenü im Dock", () =>
    {
        var dock = Find<DockWindow>();
        Press(dock, Middle(Named<Button>(dock, "Papierkorb"), dock), MouseButton.Right);
        Wait(200);
        True(All<MenuItem>(dock).Exists(i => i.Header as string == "Papierkorb leeren …"), "Das Menü fehlt");
        Key(dock, PhysicalKey.Escape);
    });
    if (!preview) Test("Startsymbol öffnet das Menü", () =>
    {
        var dock = Find<DockWindow>();
        Click(dock, Named<Button>(dock, "Startmenü"));
        Wait(400);
        True(host.Menu!.IsOpen, "Das Menü ist zu");
        // Das Dock steht unten in der Mitte, das Menü also mittig darüber.
        var (menu, screen) = (host.Menu, Find<DesktopWindow>());
        double middle = menu.Position.X + menu.ClientSize.Width / 2, bottom = menu.Position.Y + menu.ClientSize.Height, edge = screen.Position.Y + screen.ClientSize.Height - host.Settings.Current.Taskbar.Size;
        True(Math.Abs(middle - screen.Position.X - screen.ClientSize.Width / 2) < 2, $"Mitte des Menüs bei {middle}");
        True(bottom < edge && bottom > edge - 60, $"Das Menü endet bei {bottom}, das Dock beginnt darunter bei {edge}");
        Click(dock, Named<Button>(dock, "Startmenü"));
        Wait(400);
        True(!host.Menu.IsOpen, "Das Menü ist noch offen");
    });
    Test("Startmenü öffnen und suchen", () =>
    {
        var menu = new StartMenuWindow(host);
        menu.Prepare();
        menu.Open();
        Wait(600);
        Picture("startmenue", menu);
        menu.KeyTextInput("rech");
        Wait(600);
        Picture("startmenue-suche", menu);
        True(Texts(menu).Contains("Weitersuchen"), "Die Suche zeigt keine Treffer");
        Key(menu, PhysicalKey.Escape);
        Wait(300);
        True(Texts(menu).Contains("Angeheftet"), "Esc führt nicht zurück zur Startseite");
        foreach (var page in new[] { "Alle Apps", "System" }) { Click(menu, Named<RadioButton>(menu, page)); Wait(300); Picture("startmenue-" + page, menu); }
        menu.CloseForGood();
    });

    Console.WriteLine("Dialoge und Bewegung");
    Test("Rückfragen warten auf eine Antwort", () =>
    {
        bool Ask(string button) { Later(() => { var dialog = Find<VxDialog>(); Picture("dialog", dialog); Click(dialog, Named<Button>(dialog, button)); }); return VxDialog.Confirm("Papierkorb leeren?", "Alles darin wird endgültig gelöscht.", "Leeren", danger: true); }
        True(Ask("Leeren"), "„Leeren“ gilt nicht als Ja");
        True(!Ask("Abbrechen"), "„Abbrechen“ gilt als Ja");
        Later(() => Key(Find<VxDialog>(), PhysicalKey.Escape));
        VxDialog.Info("Hinweis", "Schließt mit Esc.");
    });
    Test("Widget konfigurieren", () =>
    {
        var widget = Only("clock.large");
        Later(() => { var dialog = Find<VxDialog>(); Picture("konfigurieren", dialog); foreach (var box in All<CheckBox>(dialog)) { box.IsChecked = !box.IsChecked; Wait(20); } Click(dialog, Named<Button>(dialog, "Fertig")); });
        widget.Configure();
        Equal("1", widget.Instance.Options.GetValueOrDefault("seconds"), "Sekunden anzeigen");
    });
    Test("Bewegung läuft weiter, wenn ein Fenster schließt", () =>
    {
        var frames = 0;
        var window = new Window { Width = 100, Height = 100 };
        window.Show();
        EventHandler count = (_, _) => frames++;
        System.Windows.Media.CompositionTarget.Rendering += count;
        window.Close();
        Until(() => frames > 10, "Nach dem Schließen kommen keine Bilder mehr");
        System.Windows.Media.CompositionTarget.Rendering -= count;
    });
    Test("Interne Bereiche von macOS sind keine Laufwerke", () =>
    {
        foreach (var known in new[] { "/", "/Volumes/USB-Stick", @"C:\" }) True(Volumes.IsShown(known), known);
        foreach (var hidden in new[] { "/System/Volumes/VM", "/System/Volumes/Data", "/dev", "/Volumes/com.apple.TimeMachine.localsnapshots", "/private/var/vm" }) True(!Volumes.IsShown(hidden), hidden);
    });
    Test("Timer läuft ab und meldet sich", () =>
    {
        var timer = host.Timers.Add(new TimerItem { Name = "Prüfung", Seconds = 1, Tone = "aus" });
        host.Timers.Update(() => timer.Start(DateTime.UtcNow));
        Until(() => Window.All.OfType<TimerToast>().Any(), "Der Hinweis fehlt");
        Wait(400);
        var toast = Find<TimerToast>();
        Picture("timer", toast);
        Click(toast, Named<Button>(toast, "OK"));
    });

    Console.WriteLine("Widget-Builder");
    Test("Widget bauen", () =>
    {
        host.OpenBuilder(new CustomWidget { Name = "Prüfung" }, isNew: true);
        Wait(500);
        var window = Find<BuilderWindow>();
        foreach (var name in new[] { "Text", "Schaltfläche", "Link", "Symbol", "Live-Wert", "Fläche", "Kreis", "Linie" }) { Click(window, Named<Button>(window, name)); Wait(60); }
        Equal(8, window.Widget.Elements.Count, "Bausteine auf der Fläche");
        const RawInputModifiers cmd = RawInputModifiers.Meta;
        Key(window, PhysicalKey.Z, cmd);
        Equal(7, window.Widget.Elements.Count, "Nach dem Rückgängigmachen");
        Key(window, PhysicalKey.Z, cmd | RawInputModifiers.Shift);
        Equal(8, window.Widget.Elements.Count, "Nach dem Wiederholen");
        var canvas = All<BuilderCanvas>(window).Single();
        Key(window, PhysicalKey.Escape);
        // Auswahlrahmen von rechts unten nach links oben.
        Drag(window, canvas.TranslatePoint(new Point(canvas.Bounds.Width - 5, canvas.Bounds.Height - 5), window)!.Value, canvas.TranslatePoint(new Point(5, 5), window)!.Value);
        Equal(8, canvas.Selection.Count, "Mit dem Rahmen ausgewählt");
        Wait(100);
        Picture("builder", window);
        Key(window, PhysicalKey.Backspace);
        Equal(0, window.Widget.Elements.Count, "Nach dem Löschen");
        Key(window, PhysicalKey.Z, cmd);
        Key(window, PhysicalKey.S, cmd);
        Wait(100);
        Click(window, Named<Button>(window, "Auf den Desktop"));
        Wait(400);
        True(host.Settings.Layouts.Active.Widgets.Exists(w => w.Type == "custom"), "Das Widget liegt nicht auf dem Desktop");
        Picture("eigenes-widget", Find<DesktopWindow>());
        window.Close();
    });

    Console.WriteLine("Updates");
    foreach (var (name, works, stuck) in new[] { ("Austausch gelingt", true, "-"), ("Neue Fassung startet nicht, die alte kommt zurück", false, "-"),
        ("Die alte Fassung lässt sich nicht umbenennen und startet wieder", false, "VortexUI.app"), ("Die alte Fassung lässt sich nicht aufheben, die neue bleibt", true, "VortexUI.app.alt") })
        Test(name, () =>
        {
            // Unter Windows bringt Git eine passende Shell mit. Ohne sie bleibt nur der Lauf auf dem Mac.
            var shell = OperatingSystem.IsWindows() ? @"C:\Program Files\Git\bin\sh.exe" : "/bin/sh";
            if (!File.Exists(shell)) { Console.WriteLine("          übersprungen, keine Shell"); return; }
            var root = Path.Combine(data, $"tausch-{works}-{stuck}").Replace('\\', '/');
            void Bundle(string path, string text) { Directory.CreateDirectory(path); File.WriteAllText(path + "/inhalt", text); }
            Bundle(root + "/VortexUI.app", "alt");
            Bundle(root + "/neu/VortexUI.app", "neu");
            File.WriteAllText(root + "/fehlschlag.json", "{}");
            // Statt „open“ läuft ein Ersatz, der den Aufruf notiert und bei Erfolg das Lebenszeichen gibt.
            File.WriteAllText(root + "/open", $"#!/bin/sh\nprintf '%s\\n' \"$*\" >> '{root}/aufrufe'\n{(works ? $"touch '{root}/laeuft'" : "exit 1")}\n");
            True(!UpdateService.SwapScript.Contains('\r'), "Zeilenenden von Windows im Skript");
            var script = UpdateService.SwapScript.Replace("/usr/bin/open", $"sh '{root}/open'").Replace("sleep 1", "sleep 0.1");
            // Auf ein anderes Laufwerk kopiert „mv“. Bricht das ab, ist die Kopie unvollständig und das Original noch da.
            script = $$"""mv() { [ "$1" != "{{root}}/{{stuck}}" ] && { command mv "$@"; return; }; mkdir -p "$2"; return 1; }""" + "\n" + script;
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(shell, ["-c", script, "sh", "999999", root + "/VortexUI.app", root + "/neu/VortexUI.app", root + "/vorher/VortexUI.app", root + "/laeuft", root + "/fehlschlag.json", root + "/ergebnis.json", "--activate", "--updated=0.1.0"]))!;
            True(process.WaitForExit(20_000), "Das Skript wird nicht fertig");
            Equal(works ? "neu" : "alt", File.ReadAllText(root + "/VortexUI.app/inhalt"), "Fassung an ihrem Platz");
            Equal(works && stuck == "-", Directory.Exists(root + "/vorher/VortexUI.app"), "Alte Fassung aufgehoben");
            True(stuck == "VortexUI.app" || !Directory.Exists(root + "/VortexUI.app.alt"), "Reste neben der App");
            Equal(!works, File.Exists(root + "/ergebnis.json"), "Meldung über den Fehlschlag");
            string Starts() => File.Exists(root + "/aufrufe") ? string.Join(" / ", File.ReadAllLines(root + "/aufrufe").Select(a => a.Contains("--updated=") ? "neu" : "alt")) : "keine";
            Equal(works ? "neu" : stuck == "-" ? "neu / alt" : "alt", Starts(), "Starts");
        });

    Test("Hinweise nach einem Update", () =>
    {
        foreach (var (name, toast) in new[] { ("gelungen", UpdateToast.Updated(host, "0.1.0")), ("gescheitert", UpdateToast.Result(host, new UpdateOutcome { Kind = "app", From = "0.9.0", To = "9.9.9", Message = "Die neue Version ließ sich nicht starten. Die bisherige ist wieder da." })) })
        {
            toast.Present();
            Wait(600);
            Picture("update-" + name, toast);
            Click(toast, Named<Button>(toast, "Alles klar"));
            True(!toast.IsVisible, "Der Hinweis bleibt offen");
        }
    });

    Console.WriteLine("Update-Suche");
    // Eine Release-Quelle auf dem eigenen Rechner. Dateien aus „gates“ kommen nur zur Hälfte, bis die Prüfung den Rest freigibt.
    var updates = host.Updates;
    var (shelf, gates, requests) = (new ConcurrentDictionary<string, byte[]>(), new ConcurrentDictionary<string, TaskCompletionSource>(), new ConcurrentQueue<string>());
    using var ownKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var shop = new TcpListener(IPAddress.Loopback, 0);
    shop.Start();
    var address = $"http://127.0.0.1:{((IPEndPoint)shop.LocalEndpoint).Port}/";
    _ = Task.Run(async () => { while (true) _ = Serve(await shop.AcceptTcpClientAsync()); });
    async Task Serve(TcpClient client)
    {
        using (client)
            try
            {
                var (stream, text, buffer) = (client.GetStream(), "", new byte[4096]);
                for (int read; !text.EndsWith("\r\n\r\n") && (read = await stream.ReadAsync(buffer)) > 0;) text += Encoding.ASCII.GetString(buffer, 0, read);
                var file = text.Split(' ')[1].TrimStart('/');
                requests.Enqueue(file);
                var found = shelf.TryGetValue(file, out var body);
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Length: {body?.Length ?? 0}\r\nConnection: close\r\n\r\n"));
                if (!found) return;
                await stream.WriteAsync(body.AsMemory(0, body!.Length / 2));
                if (gates.TryGetValue(file, out var gate)) await gate.Task;
                await stream.WriteAsync(body.AsMemory(body.Length / 2));
            }
            catch (IOException) { } // VortexUI hat abgebrochen.
    }
    // Legt eine signierte Liste mit ihren Paketen aus und liefert ihre Adresse.
    string Publish(string place, int minute, params (string Version, string Content)[] releases)
    {
        var feed = new ReleaseFeed { Issued = new DateTime(2027, 1, 1, 0, minute, 0, DateTimeKind.Utc) };
        foreach (var (version, content) in releases)
        {
            var package = shelf[$"{place}/{version}.zip"] = Encoding.UTF8.GetBytes(content);
            feed.Releases.Add(new Release { Version = version, Files = [.. new[] { "mac-x64", "mac-arm64" }.Select(kind => new ReleaseFile { Kind = kind, Url = version + ".zip", Size = package.Length, Sha256 = UpdateFiles.Hash(package) })] });
        }
        var list = shelf[$"{place}/{ReleaseFeed.FileName}"] = ReleaseFeed.Serialize(feed);
        shelf[$"{place}/{ReleaseFeed.SignatureName}"] = Encoding.ASCII.GetBytes(ReleaseFeed.Sign(list, ownKey));
        return address + place + "/";
    }
    void Finish(Task task) => Until(() => task.IsCompleted, "Die Suche endet nicht", 10);
    string Package(string version) => Path.Combine(VortexPaths.Updates, version, "VortexUI-Mac.zip");
    void TestUpdate(string name, Action body) => Test(name, () =>
    {
        var (key, kind, config) = (UpdateService.PublicKey, updates.Kind, host.Settings.Current.Updates);
        (UpdateService.PublicKey, updates.Kind) = (ownKey.ExportSubjectPublicKeyInfoPem(), InstallKind.SingleFile);
        (config.AutoCheck, config.Notify, config.AutoDownload) = (false, false, true); // Die Suche beginnt nur, wenn die Prüfung es sagt.
        shelf.Clear(); gates.Clear(); requests.Clear();
        try { body(); }
        finally
        {
            foreach (var gate in gates.Values) gate.TrySetResult();
            Wait(300);
            updates.SetSource("");
            (UpdateService.PublicKey, updates.Kind) = (key, kind);
            (config.AutoCheck, config.Notify, config.AutoDownload) = (true, true, true);
            if (Directory.Exists(VortexPaths.Updates)) Directory.Delete(VortexPaths.Updates, true);
        }
    });

    TestUpdate("Eine neue Version wird gefunden, geladen und geprüft", () =>
    {
        updates.SetSource(Publish("eins", 1, ("9.9.9", "neu"), ("9.9.8", "davor")));
        Finish(updates.CheckAsync());
        Equal(("9.9.9", 2, UpdatePhase.Ready, ""), (updates.Available?.Version, updates.Newer.Count, updates.Phase, updates.Error), "Stand");
        Equal("neu", File.ReadAllText(Package("9.9.9")), "Geladen");
        Publish("eins", 0, ("9.9.9", "neu"));
        Finish(updates.CheckAsync());
        True(updates.Error.Contains("älter als eine schon gesehene"), $"Eine ältere Liste wird angenommen: „{updates.Error}“");
    });
    TestUpdate("Wechselt die Quelle während der Suche, zählt nur die neue", () =>
    {
        var gate = gates[$"eins/{ReleaseFeed.FileName}"] = new();
        updates.SetSource(Publish("eins", 1, ("9.9.9", "eins")));
        var old = updates.CheckAsync();
        Until(() => !requests.IsEmpty, "Die Suche beginnt nicht");
        updates.SetSource(Publish("zwei", 2, ("8.8.8", "zwei")));
        Finish(updates.CheckAsync());
        gate.SetResult();
        Finish(old);
        Equal(("8.8.8", UpdatePhase.Ready, ""), (updates.Available?.Version, updates.Phase, updates.Error), "Stand");
        Equal("zwei", File.ReadAllText(Package("8.8.8")), "Geladen");
        Equal(new DateTime(2027, 1, 1, 0, 2, 0, DateTimeKind.Utc), updates.State.LastIssuedUtc, "Gemerkte Liste");
    });
    TestUpdate("Wechselt die Quelle während des Downloads, bricht er ab", () =>
    {
        host.ShowSettings("updates");
        Wait(300);
        var gate = gates["eins/9.9.9.zip"] = new();
        updates.SetSource(Publish("eins", 1, ("9.9.9", new string('1', 600_000))));
        var old = updates.CheckAsync();
        Until(() => updates is { Phase: UpdatePhase.Downloading, Progress: > 0 }, "Der Download beginnt nicht");
        updates.SetSource(Publish("zwei", 2));
        Equal(UpdatePhase.Idle, updates.Phase, "Stand nach dem Wechsel");
        Finish(updates.CheckAsync());
        gate.SetResult();
        Finish(old);
        Equal((null, UpdatePhase.Idle, ""), (updates.Available?.Version, updates.Phase, updates.Error), "Stand");
        True(Texts(Find<SettingsWindow>()).Contains("VortexUI ist auf dem neuesten Stand."), "Die Seite zeigt etwas anderes");
        Equal("", string.Join(',', Directory.GetFiles(VortexPaths.Updates, "*", SearchOption.AllDirectories)), "Reste");
        Find<SettingsWindow>().Close();
    });
    TestUpdate("Dieselbe Versionsnummer mit anderem Inhalt wird neu geladen", () =>
    {
        updates.SetSource(Publish("eins", 1, ("9.9.9", "erste Fassung")));
        Finish(updates.CheckAsync());
        Publish("eins", 2, ("9.9.9", "zweite Fassung"));
        Finish(updates.CheckAsync());
        Equal((UpdatePhase.Ready, "zweite Fassung"), (updates.Phase, File.ReadAllText(Package("9.9.9"))), "Bereitliegendes Paket");
    });
    TestUpdate("Zurückgezogene und überholte Versionen bleiben nicht zum Installieren liegen", () =>
    {
        string Folders() => string.Join(',', Directory.GetDirectories(VortexPaths.Updates).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Directory.CreateDirectory(Path.Combine(VortexPaths.Updates, "vorher"));
        updates.SetSource(Publish("eins", 1, ("9.9.9", "fehlerhaft")));
        Finish(updates.CheckAsync());
        Equal("9.9.9,vorher", Folders(), "Nach dem Download");
        Publish("eins", 2);
        Finish(updates.CheckAsync());
        Equal((UpdatePhase.Idle, "vorher"), (updates.Phase, Folders()), "Nach dem Zurückziehen");
        Publish("eins", 3, ("9.9.9", "fehlerhaft"));
        Finish(updates.CheckAsync());
        host.Settings.Current.Updates.AutoDownload = false;
        Publish("eins", 4, ("9.9.10", "besser"), ("9.9.9", "fehlerhaft"));
        Finish(updates.CheckAsync());
        Equal((UpdatePhase.Idle, "vorher"), (updates.Phase, Folders()), "Nach der nächsten Version");
    });
    TestUpdate("Passen Liste und Signatur kurz nicht zusammen, zählt der zweite Versuch", () =>
    {
        // Während einer Veröffentlichung kann die Liste schon neu sein und die Signatur noch die alte.
        const string file = "eins/" + ReleaseFeed.SignatureName;
        updates.SetSource(Publish("eins", 1));
        var early = shelf[file];
        Publish("eins", 2, ("9.9.9", "neu"));
        var right = shelf[file];
        shelf[file] = early;
        var check = updates.CheckAsync();
        Until(() => requests.Count == 2, "Die Suche beginnt nicht");
        Wait(200);
        shelf[file] = right;
        Finish(check);
        Equal(("9.9.9", ""), (updates.Available?.Version, updates.Error), "Stand");
        // Bleibt es dabei, wird nichts angenommen.
        updates.SetSource(address + "eins/");
        shelf[file] = early;
        Finish(updates.CheckAsync());
        Equal(null, updates.Available?.Version, "Angeboten trotz falscher Signatur");
        True(updates.Error.Contains("nicht mit dem VortexUI-Schlüssel signiert"), $"Meldung: „{updates.Error}“");
    });
    TestUpdate("Fehlt das Paket, sagt die Meldung genau das", () =>
    {
        updates.SetSource(Publish("eins", 1, ("9.9.9", "neu")));
        shelf.Remove("eins/9.9.9.zip", out _);
        Finish(updates.CheckAsync());
        Equal((UpdatePhase.Idle, "Unter der Adresse gibt es die Datei nicht (404)."), (updates.Phase, updates.Error), "Stand");
    });
    TestUpdate("Ein Fehler steht nach einer gelungenen Suche wieder im Protokoll", () =>
    {
        int Warnings() => File.ReadAllLines(Log.CurrentFile).Count(l => l.Contains("Update-Prüfung: Unter der Adresse gibt es keine Release-Liste (404)."));
        var before = Warnings();
        updates.SetSource(address + "eins/");
        Finish(updates.CheckAsync());
        Finish(updates.CheckAsync());
        Equal(1, Warnings() - before, "Zweimal derselbe Fehler");
        Publish("eins", 1);
        Finish(updates.CheckAsync());
        shelf.Clear();
        Finish(updates.CheckAsync());
        Equal(2, Warnings() - before, "Nach einer gelungenen Suche");
    });
    TestUpdate("Die Quelle des Originals gilt nicht, die Seite eines GitHub-Projekts reicht", () =>
    {
        updates.State.Source = "https://github.com/nomsko111-crypto/VortexUI-Updates/releases/latest/download/";
        Equal("", updates.Source, "Quelle"); // Eingebaut ist in dieser Prüfung keine.
        True(updates.SetSource(" https://github.com/zqmv3/VortexUI-remake "), "Die Adresse wird abgelehnt");
        Equal("https://github.com/zqmv3/VortexUI-remake/releases/latest/download/", updates.Source, "Quelle nach der Eingabe");
    });
    TestUpdate("Der Hinweis auf eine neue Version wartet, solange eine Frage offen ist", () =>
    {
        host.Settings.Current.Updates.Notify = true;
        updates.SetSource(Publish("eins", 1, ("9.9.9", "neu")));
        var during = -1;
        Answer(dialog => { Finish(updates.CheckAsync()); updates.TryNotify(); during = Window.All.OfType<UpdateToast>().Count(); dialog.Close(); });
        VxDialog.Choose("Andere Frage", "Erst die eine, dann die andere.", ("Gut", "CardButton"));
        updates.TryNotify();
        Equal((0, 1), (during, Window.All.OfType<UpdateToast>().Count()), "Hinweise während und nach der Frage");
        foreach (var toast in Window.All.OfType<UpdateToast>().ToList()) toast.Close();
    });

    Console.WriteLine("Nutzerzahlen");
    const string mine = "Bei den Nutzerzahlen mitzählen";
    var today = DateOnly.FromDateTime(DateTime.Now);
    void Fresh(bool? allowed) { (host.Usage.State.Allowed, host.Usage.State.LastReport) = (allowed, null); host.Usage.State.Save(); reports.Clear(); answers.Clear(); }
    // Während der Frage wartet der Aufrufer. Beantwortet wird sie deshalb nebenbei, sobald sie erscheint.
    void Answer(Action<VxDialog> act) => DispatcherTimer.Run(() =>
    {
        if (Window.All.OfType<VxDialog>().LastOrDefault() is not { } dialog) return true;
        Later(() => act(dialog));
        return false;
    }, TimeSpan.FromMilliseconds(80));
    // Kurz nach dem Start meldet sich VortexUI von selbst. Das muss vorbei sein, sonst fällt es mitten in eine Prüfung. Am Ende bleibt keine Frage offen.
    void TestUsage(string name, Action body) => Test(name, () =>
    {
        Until(() => host.Usage.State.LastReport is not null, "VortexUI meldet sich nach dem Start nicht von selbst", 10);
        try { body(); }
        finally { Fresh(false); host.Usage.State.LastReport = today; }
    });
    TestUsage("Die Frage nach den Nutzerzahlen kommt nach dem Start von selbst, aber nur einmal", () =>
    {
        Fresh(null);
        var asked = "";
        Answer(dialog => { Picture("nutzerzahlen", dialog); asked = string.Join('\n', Texts(dialog)); Key(dialog, PhysicalKey.Escape); });
        host.Usage.Begin();
        Wait(5500);
        Until(() => host.Usage.State.Allowed is not null, "Die Frage kommt nicht");
        foreach (var part in new[] { "höchstens einmal am Tag", "IP-Adresse", "Ohne dein Ja wird nichts gesendet", "vortextools.de/datenschutz" }) True(asked.Contains(part), $"In der Frage fehlt „{part}“");
        Equal(false, UsageState.Load().Allowed, "Schließen ohne Antwort");
        Later(() => True(!Window.All.OfType<VxDialog>().Any(), "Die Frage kommt ein zweites Mal"));
        _ = host.Usage.CheckAsync();
        Wait(400);
        Equal(0, reports.Count, "Meldungen ohne Zustimmung");
    });
    TestUsage("Nach einem Nein wird nichts gesendet", () =>
    {
        // Die Leertaste darf beim Tippen nichts auslösen, danach schließt Esc die Frage.
        foreach (var act in new Action<VxDialog>[] { dialog => Click(dialog, Named<Button>(dialog, "Nein")), dialog => Key(dialog, PhysicalKey.Enter), dialog => { Key(dialog, PhysicalKey.Space); Key(dialog, PhysicalKey.Escape); } })
        {
            Fresh(null);
            Answer(act);
            _ = host.Usage.CheckAsync();
            Wait(300);
            Equal(false, host.Usage.State.Allowed, "Antwort");
            Equal(0, reports.Count, "Meldungen ohne Zustimmung");
        }
    });
    TestUsage("Die Frage drängt sich nicht neben einen offenen Dialog", () =>
    {
        Fresh(null);
        var open = 0;
        Answer(_ =>
        {
            Later(() =>
            {
                open = Window.All.OfType<VxDialog>().Count();
                foreach (var each in Window.All.OfType<VxDialog>().ToList()) each.Close();
            });
            host.Usage.CheckAsync();
        });
        VxDialog.Choose("Andere Frage", "Erst die eine, dann die andere.", ("Gut", "CardButton"));
        Equal(1, open, "Offene Dialoge");
        Equal(null, host.Usage.State.Allowed, "Antwort");
    });
    TestUsage("Nach einem Update kommt erst die Meldung, dann die Frage", () =>
    {
        // Auf kleinen Bildschirmen läge die Meldung sonst über der Frage und verdeckte „Nein“.
        Fresh(null);
        var order = new List<string>();
        Answer(dialog => { order.Add("Frage"); Key(dialog, PhysicalKey.Escape); });
        updates.WatchHealth("0.9.3", false);
        _ = host.Usage.CheckAsync();
        Until(() => Window.All.OfType<UpdateToast>().Any(), "Die Meldung nach dem Update fehlt", 10);
        order.Add("Meldung");
        _ = host.Usage.CheckAsync();
        Wait(400);
        order.Add("geschlossen");
        foreach (var toast in Window.All.OfType<UpdateToast>().ToList()) toast.Close();
        _ = host.Usage.CheckAsync();
        Wait(400);
        Equal("Meldung,geschlossen,Frage", string.Join(',', order), "Reihenfolge");
    });
    TestUsage("Wird VortexUI während der Frage beendet, gilt das nicht als Nein", () =>
    {
        Fresh(null);
        using var ending = new UsageService(host);
        Answer(dialog => { ending.Dispose(); dialog.Close(); });
        _ = ending.CheckAsync();
        Wait(300);
        Equal(null, ending.State.Allowed, "Antwort");
        Equal(null, UsageState.Load().Allowed, "Gespeichert");
        Equal(0, reports.Count, "Meldungen ohne Zustimmung");
    });
    TestUsage("Nach einem Ja geht genau eine Meldung am Tag hinaus", () =>
    {
        Fresh(null);
        host.ShowSettings("general");
        Wait(300);
        True(Named<CheckBox>(Find<SettingsWindow>(), mine).IsChecked == false, "Der Schalter ist schon vor der Antwort an");
        Answer(dialog => Click(dialog, Named<Button>(dialog, "Ja")));
        _ = host.Usage.CheckAsync();
        Until(() => host.Usage.State.LastReport is not null, "Die Meldung kommt nicht an");
        True(Named<CheckBox>(Find<SettingsWindow>(), mine).IsChecked == true, "Der Schalter folgt der Antwort nicht");
        _ = host.Usage.CheckAsync();
        Wait(300);
        Equal(1, reports.Count, "Zahl der Meldungen");
        var lines = reports.Single().Split("\r\n");
        Equal("POST /api/ping HTTP/1.1", lines[0], "Ziel");
        Equal("Content-Length Content-Type Host", string.Join(' ', lines.Skip(1).TakeWhile(l => l.Length > 0).Select(l => l.Split(':')[0]).Order()), "Kopfzeilen");
        Equal($$"""{"programm":"vortexui","version":"{{UpdateService.Current}}","system":"mac","neu":true,"monat":true}""", Body(reports.Single()), "Inhalt");
        Equal((true, today), (UsageState.Load().Allowed, UsageState.Load().LastReport), "Gespeichert");
    });
    TestUsage("Eine gescheiterte Meldung gilt nicht als gesendet", () =>
    {
        Fresh(true);
        answers.Enqueue(400);
        answers.Enqueue(0);
        for (var i = 1; i <= 2; i++)
        {
            _ = host.Usage.CheckAsync();
            Until(() => reports.Count == i, "Es kommt keine Meldung an");
            Wait(200);
            Equal(null, host.Usage.State.LastReport, "Gemerkter Tag");
        }
        _ = host.Usage.CheckAsync();
        Until(() => host.Usage.State.LastReport == today, "Der dritte Versuch gelingt nicht");
    });
    TestUsage("Der Schalter unter „Allgemein“ nimmt die Zustimmung zurück und gibt sie wieder", () =>
    {
        Fresh(true);
        host.ShowSettings("general");
        Wait(300);
        var box = Named<CheckBox>(Find<SettingsWindow>(), mine);
        box.IsChecked = false;
        Wait(200);
        Equal(false, UsageState.Load().Allowed, "Nach dem Ausschalten");
        _ = host.Usage.CheckAsync();
        Wait(200);
        Equal(0, reports.Count, "Meldungen nach dem Widerruf");
        for (var i = 0; i < 3; i++) box.IsChecked = !box.IsChecked;
        Until(() => host.Usage.State.LastReport == today, "Nach dem Einschalten kommt keine Meldung an");
        Wait(200);
        Equal(1, reports.Count, "Meldungen trotz schnellen Umschaltens");
        Equal(true, UsageState.Load().Allowed, "Nach dem Einschalten");
    });

    Console.WriteLine("Symbolschrift");
    Test("Alle Zeichen des Quelltexts sind da", () =>
    {
        var root = Directory.GetCurrentDirectory();
        while (root is not null && !Directory.Exists(Path.Combine(root, "src", "VortexUI.Mac"))) root = Path.GetDirectoryName(root);
        True(root is not null, "Bitte im Projektordner starten, der Quelltext wird gebraucht.");
        var face = new Typeface((FontFamily)Application.Current!.FindResource("IconFont")!).GlyphTypeface;
        Equal("VortexUI Symbole", face.FamilyName, "Schrift der Symbole");
        var missing = new[] { "VortexUI.App", "VortexUI.Mac", "VortexUI.Core" }.SelectMany(p => Directory.EnumerateFiles(Path.Combine(root!, "src", p), "*.*", SearchOption.AllDirectories))
            .Where(f => Path.GetExtension(f) is ".cs" or ".axaml").SelectMany(f => Regex.Matches(File.ReadAllText(f), @"(?:\\u|&#x)([EF][0-9A-F]{3})").Select(m => m.Groups[1].Value)).Distinct()
            .Where(c => c != "FEFF" && !face.TryGetGlyph(Convert.ToUInt32(c, 16), out _)).ToList();
        Equal("", string.Join(" ", missing), "Fehlende Zeichen");
    });
    Test("Beenden", () => { if (part[0] == 1) host.Exit(); });
}
finally
{
    try { Directory.Delete(data, true); } catch (IOException) { }
}

Console.WriteLine($"\n{passed} bestanden, {failed} fehlgeschlagen");
return failed == 0 ? 0 : 1;
