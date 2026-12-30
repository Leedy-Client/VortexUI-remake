// Tests der Kernlogik. Rückgabewert 0 = alles in Ordnung.
var folder = Path.Combine(Path.GetTempPath(), "VortexUI.Tests." + Environment.ProcessId);
Environment.SetEnvironmentVariable("VORTEXUI_DATA", folder);
int passed = 0, failed = 0;

void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine($"  ok      {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"  FEHLER  {name}: {ex.Message}"); }
}

static void Is<T>(T expected, T actual, string what = "Wert")
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: erwartet {expected}, war {actual}");
}

static void True(bool condition, string what) { if (!condition) throw new Exception(what); }

try
{
    Console.WriteLine("Layout");
    static WidgetInstance W(double x, double y, double w, double h) => new() { X = x, Y = y, Width = w, Height = h, RefWidth = 2560, RefHeight = 1440 };
    Test("gleiche Auflösung lässt Widgets stehen", () => Is(new Box(100, 80, 300, 200), LayoutMath.Resolve(W(100, 80, 300, 200), 2560, 1440)));
    Test("rechtes Widget bleibt am rechten Rand", () => Is(1920 - 40.0, LayoutMath.Resolve(W(2560 - 340, 80, 300, 200), 1920, 1080).Right));
    Test("mittiges Widget bleibt mittig", () => Is(960.0, LayoutMath.Resolve(W(1130, 620, 300, 200), 1920, 1080).CenterX));
    Test("Widget bleibt auch auf kleinem Schirm sichtbar", () =>
    {
        foreach (var layout in DefaultLayouts.Create())
            foreach (var w in layout.Widgets)
            {
                var b = LayoutMath.Resolve(w, 1024, 600);
                True(b.X >= 0 && b.Y >= 0 && b.Right <= 1024.001 && b.Bottom <= 600.001, $"{layout.Name}/{w.Type} liegt bei {b}");
            }
    });
    Test("Standardlayouts überlappen sich auf 2560×1440 nicht", () =>
    {
        foreach (var layout in DefaultLayouts.Create())
            for (var i = 0; i < layout.Widgets.Count; i++)
                for (var k = i + 1; k < layout.Widgets.Count; k++)
                    True(!LayoutMath.Resolve(layout.Widgets[i], 2560, 1440).Intersects(LayoutMath.Resolve(layout.Widgets[k], 2560, 1440)), $"{layout.Name}: {layout.Widgets[i].Type} und {layout.Widgets[k].Type}");
    });
    Test("Standardlayouts überlappen sich auf 1920×1080 nicht", () =>
    {
        foreach (var layout in DefaultLayouts.Create())
        {
            var boxes = LayoutMath.Arrange(layout.Widgets, 1920, 1080, new Box(0, 0, 1920, 1004));
            for (var i = 0; i < boxes.Count; i++)
                for (var k = i + 1; k < boxes.Count; k++)
                    True(!boxes[i].Intersects(boxes[k]), $"{layout.Name}: {layout.Widgets[i].Type} und {layout.Widgets[k].Type}");
        }
    });
    Test("Einrasten an Kante und Nachbar", () =>
    {
        var area = new Box(0, 0, 1000, 800);
        Is(20.0, LayoutMath.Snap(new Box(25, 300, 100, 100), [], area).X);
        Is(200.0, LayoutMath.Snap(new Box(206, 333, 100, 100), [new Box(200, 500, 150, 80)], area).X);
        Is(60.0, LayoutMath.Snap(new Box(60, 333, 100, 100), [], area).X, "weit weg");
    });
    Test("freier Platz überschneidet nichts", () =>
    {
        Box[] used = [new(0, 0, 500, 400), new(520, 0, 400, 300)];
        var spot = LayoutMath.FindFreeSpot(200, 150, used, new Box(0, 0, 1000, 800));
        True(!used.Any(u => u.Intersects(spot)), spot.ToString());
    });

    Test("Mitgelieferte Layouts passen auch auf kleine Laptops", () =>
    {
        foreach (var (w, h) in new[] { (1280, 800), (1366, 768), (1440, 900) })
            foreach (var layout in DefaultLayouts.Create())
            {
                var free = Placement.FreeArea(new TaskbarSettings(), new Box(0, 0, w, h).Below(25));
                var boxes = LayoutMath.Arrange(layout.Widgets, w, h, free, _ => (240, 170));
                foreach (var (box, i) in boxes.Select((b, i) => (b, i)))
                    True(box.ClampInto(free) == box && !boxes.Skip(i + 1).Any(box.Intersects), $"{w}x{h}, {layout.Name}, {layout.Widgets[i].Type}: {box}");
            }
    });

    Console.WriteLine("Leiste und Menü");
    var screen = new Box(0, 0, 2560, 1440);
    Test("Leiste liegt an jeder Kante im Bild", () =>
    {
        foreach (var edge in Enum.GetValues<DockEdge>())
            foreach (var fit in new[] { true, false })
            {
                var b = Placement.Taskbar(new TaskbarSettings { Edge = edge, FitToContent = fit, FreeX = 9999, FreeY = 9999 }, screen, 700);
                True(b.X >= 0 && b.Y >= 0 && b.Right <= 2560 && b.Bottom <= 1440, $"{edge}: {b}");
            }
    });
    Test("Leiste und freie Fläche überschneiden sich nicht", () =>
    {
        foreach (var edge in new[] { DockEdge.Bottom, DockEdge.Top, DockEdge.Left, DockEdge.Right })
        {
            var bar = new TaskbarSettings { Edge = edge };
            True(!Placement.Taskbar(bar, screen, 700).Intersects(Placement.FreeArea(bar, screen)), edge.ToString());
        }
    });
    Test("Unter der oberen Leiste bleibt für jede Kante Platz", () =>
    {
        var top = Placement.TopBar(new TaskbarSettings { Size = 80, Margin = 20, AutoHide = true });
        var head = Placement.Taskbar(top, screen, 0);
        Is(new Box(0, 0, screen.Width, Placement.TopBarHeight), head);
        Is(0.0, Placement.ReservedThickness(top), "Die obere Leiste weicht Fenstern aus und hält nichts frei");
        foreach (var edge in Enum.GetValues<DockEdge>())
            True(!Placement.Taskbar(new TaskbarSettings { Edge = edge, FreeY = 0 }, screen.Below(head.Height), 700).Intersects(head), edge.ToString());
    });
    Test("Automatisch ausgeblendete Leiste reserviert nichts", () => Is(0.0, Placement.ReservedThickness(new TaskbarSettings { AutoHide = true })));
    Test("Leiste macht Platz und kommt am Bildschirmrand zurück", () =>
    {
        var hide = new EdgeHide();
        hide.Show(1000);
        True(!hide.Look(5000, inUse: false, inTheWay: false, atEdge: false), "Auf dem freien Desktop bleibt sie stehen");
        True(hide.Look(5120, false, true, false) && hide.Hidden, "Einem neuen Fenster weicht sie sofort");
        True(!hide.Look(5240, false, true, true, 300), "Kurzes Anstoßen holt sie nicht zurück");
        True(!hide.Look(5360, false, true, false, 300) && !hide.Look(5600, false, true, true, 300), "Die Wartezeit beginnt bei jedem Anstoßen neu");
        True(hide.Look(5900, false, true, true, 300) && !hide.Hidden, "Steht die Maus am Rand, kommt sie");
        True(!hide.Look(6500, true, true, false) && !hide.Look(7100, false, true, false), "Nach dem Benutzen bleibt sie noch kurz");
        True(hide.Look(7200, false, true, false) && hide.Hidden, "Danach macht sie wieder Platz");
        True(hide.Look(7300, false, false, false) && !hide.Hidden, "Ist das Fenster weg, kommt sie von selbst");
    });
    Test("Dock ist so lang wie sein Inhalt und steht in der Mitte", () =>
    {
        var b = Placement.Taskbar(new TaskbarSettings { Kind = BarKind.Dock }, screen, 640);
        Is(640.0, b.Width); Is(960.0, b.X);
        Is(screen.Width - 20, Placement.Taskbar(new TaskbarSettings { Kind = BarKind.Dock }, screen, 9999).Width, "zu viele Symbole");
    });
    Test("Dock steht nie frei im Raum", () =>
    {
        var s = new VortexSettings { Taskbar = { Kind = BarKind.Dock, Edge = DockEdge.Free, Dock = { Magnify = 99 } } };
        s.Normalize();
        Is(DockEdge.Bottom, s.Taskbar.Edge); Is(2.4, s.Taskbar.Dock.Magnify);
    });

    Console.WriteLine("Welle des Docks");
    Test("Unter dem Zeiger bleibt die Leiste stehen", () =>
    {
        foreach (var p in new[] { -20.0, 0, 133, 400 }) Is(p, new DockWave(p, 42, 1.7, 1).At(p));
    });
    Test("Symbole behalten Reihenfolge und Zusammenhang", () =>
    {
        for (var p = -50.0; p < 700; p += 7)
        {
            var wave = new DockWave(p, 42, 2.4, 1);
            for (var u = 0.0; u < 640; u += 4) True(wave.At(u + 4) - wave.At(u) >= 4 - 1e-9, $"Zeiger {p}, Stelle {u}");
        }
    });
    Test("Größte Stelle liegt unter dem Zeiger, weit weg bleibt alles gleich groß", () =>
    {
        var wave = new DockWave(300, 42, 1.7, 1);
        double Scale(double u) => (wave.At(u + 0.5) - wave.At(u - 0.5));
        True(Math.Abs(Scale(300) - 1.7) < 0.001, $"{Scale(300)}");
        True(Scale(300) > Scale(340) && Scale(340) > Scale(380), "fällt nicht ab");
        Is(1.0, Math.Round(Scale(300 + 42 * DockWave.Reach + 5), 6));
    });
    Test("Ohne Welle ändert sich nichts", () => { Is(123.0, new DockWave(50, 42, 1.7, 0).At(123)); Is(123.0, new DockWave(50, 42, 1, 1).At(123)); });
    Test("Hüpfer beginnt und endet am Boden", () =>
    {
        Is(0.0, DockWave.Hop(0)); True(DockWave.Hop(DockWave.HopTime) < 1e-9, "Ende"); Is(1.0, DockWave.Hop(DockWave.HopTime / 2));
    });

    Console.WriteLine("Startmenü");
    Test("Menü öffnet sich an der Leiste, ohne sie zu verdecken", () =>
    {
        foreach (var kind in Enum.GetValues<BarKind>())
            foreach (var edge in Enum.GetValues<DockEdge>())
                foreach (var alignment in Enum.GetValues<BarAlignment>())
                {
                    if (kind == BarKind.Dock && edge == DockEdge.Free) continue;
                    var bar = new TaskbarSettings { Kind = kind, Edge = edge, Alignment = alignment, AutoHide = true, FreeX = 1800, FreeY = 1100 };
                    var menu = Placement.MenuAtSymbol(new StartMenuSettings(), bar, screen);
                    var what = $"{kind}, {edge}, {alignment}: {menu}";
                    True(menu.X >= 0 && menu.Y >= 0 && menu.Right <= screen.Right && menu.Bottom <= screen.Bottom, what);
                    True(!menu.Intersects(Placement.Taskbar(bar, screen, 700)), what);
                    if (edge is not DockEdge.Free && (kind == BarKind.Dock || alignment == BarAlignment.Center))
                        Is(0.0, Placement.IsVertical(bar) ? menu.CenterY - screen.CenterY : menu.CenterX - screen.CenterX, what);
                }
        Is(10.0, Placement.MenuAtSymbol(new StartMenuSettings(), new TaskbarSettings(), screen).X, "Symbol ganz links, Menü auch");
    });
    Test("Frühere Vorgabe „Links“ wird zu „Am Startsymbol“, eine eigene Wahl bleibt", () =>
    {
        MenuPosition After(int schema, MenuPosition position) { var s = new VortexSettings { SchemaVersion = schema, StartMenu = { Position = position } }; s.Normalize(); return s.StartMenu.Position; }
        Is(MenuPosition.Symbol, After(4, MenuPosition.Left));
        Is(MenuPosition.Right, After(4, MenuPosition.Right));
        Is(MenuPosition.Left, After(5, MenuPosition.Left));
    });
    Test("Menü passt auch auf kleine Schirme", () =>
    {
        foreach (var position in Enum.GetValues<MenuPosition>())
        {
            var b = Placement.StartMenu(new StartMenuSettings { Position = position, FreeX = -500, FreeY = 5000 }, DockEdge.Bottom, new Box(0, 0, 800, 560));
            True(b.X >= 0 && b.Y >= 0 && b.Right <= 800 && b.Bottom <= 560, $"{position}: {b}");
            var at = Placement.MenuAtSymbol(new StartMenuSettings(), new TaskbarSettings(), new Box(0, 0, 800, 560));
            True(at.X >= 0 && at.Y >= 0 && at.Right <= 800 && at.Bottom <= 560 - 56, $"Am Startsymbol: {at}");
        }
    });

    Console.WriteLine("Tastenkombinationen");
    Test("Lesen, Schreiben, Anzeigen", () =>
    {
        True(Hotkey.TryParse("Ctrl+Alt+Shift+F12", out var h), "nicht gelesen");
        Is("Ctrl+Alt+Shift+F12", h.ToString());
        Is("Strg+Alt+Umschalt+F12", h.ToDisplayString());
    });
    Test("Unsinn wird abgelehnt", () => { foreach (var t in new[] { "", "Ctrl", "Ctrl+", "A+B", "F99", "Ctrl+Quark" }) True(!Hotkey.TryParse(t, out _), t); });
    Test("Wichtige Tasten bleiben frei", () =>
    {
        foreach (var t in new[] { "A", "Shift+A", "Ctrl+C", "Alt+F4", "Ctrl+Alt+Q", "Ctrl+Alt+Delete", "Ctrl+Shift+Escape" }) { Hotkey.TryParse(t, out var h); True(!h.IsSafeGlobal, t + " wäre erlaubt"); }
        foreach (var t in new[] { "Ctrl+Alt+Shift+F12", "Ctrl+Shift+Space", "Win+Shift+K" }) { Hotkey.TryParse(t, out var h); True(h.IsSafeGlobal, t + " wäre verboten"); }
    });
    Test("Kaputte Notfalltaste fällt auf Standard zurück", () =>
    {
        var s = new VortexSettings { Hotkeys = { Emergency = "Ctrl+C" } };
        s.Normalize();
        Is(HotkeySettings.DefaultEmergency, s.Hotkeys.Emergency);
    });

    Console.WriteLine("Suche");
    Test("Umlaute und Groß/Klein egal", () => True(SearchRanker.Score("geraete", "Geräte-Manager") > 0 || SearchRanker.Score("gerate", "Geräte-Manager") > 0, "nicht gefunden"));
    Test("Wortanfang schlägt Wortmitte", () => True(SearchRanker.Score("code", "Code Editor") > SearchRanker.Score("code", "Barcode Scanner"), "falsche Reihenfolge"));
    Test("Anfangsbuchstaben", () => True(SearchRanker.Score("vsc", "Visual Studio Code") > 0, "vsc findet nichts"));
    Test("Unpassendes fällt raus", () => Is(0, SearchRanker.Score("xyz", "Rechner")));

    Test("Dateisuche bevorzugt echte Dateien", () =>
    {
        var letter = SearchRanker.ScoreFile("rech", "Rechnung Mai.pdf", @"C:\Users\x\Documents\Rechnung Mai.pdf", false);
        var junk = SearchRanker.ScoreFile("rech", "ansage_rechts.wav-c32.md5", @"C:\Users\x\Documents\Spiel\.godot\imported\ansage_rechts.wav-c32.md5", false);
        True(letter > junk + 200, $"{letter} gegen {junk}");
    });

    Console.WriteLine("Fenster zuordnen");
    Test("Starter und Hilfsprozesse", () =>
    {
        True(AppFamily.Belongs(@"C:\Users\x\AppData\Local\Discord\Update.exe", "Discord", @"C:\Users\x\AppData\Local\Discord\app-1.0.9\Discord.exe"), "Discord");
        True(AppFamily.Belongs(@"C:\Program Files (x86)\Steam\Steam.exe", "Steam", @"C:\Program Files (x86)\Steam\bin\cef\cef.win64\steamwebhelper.exe"), "Steam");
    });
    Test("Fremde Programme werden nicht vermischt", () =>
    {
        True(!AppFamily.Belongs(@"C:\Program Files (x86)\Steam\Steam.exe", "Steam", @"C:\Program Files (x86)\Steam\steamapps\common\SteamWorld Dig\SteamWorldDig.exe"), "Spiel");
        True(!AppFamily.Belongs(@"C:\Windows\System32\cmd.exe", "Eingabeaufforderung", @"C:\Windows\System32\cmdkey.exe"), "System32");
        True(!AppFamily.Belongs(@"C:\Program Files\A\app.exe", "A", @"C:\Program Files\B\app.exe"), "anderer Ordner");
    });

    Console.WriteLine("Speichern");
    Test("Einstellungen überstehen Speichern und Laden", () =>
    {
        using (var service = new SettingsService()) service.Update(SettingsSection.Taskbar, s => { s.Taskbar.Edge = DockEdge.Left; s.Taskbar.Size = 72; s.Theme.Accent = "#112233"; });
        using var again = new SettingsService();
        Is(DockEdge.Left, again.Current.Taskbar.Edge); Is(72.0, again.Current.Taskbar.Size); Is("#112233", again.Current.Theme.Accent);
    });
    Test("Defekte Datei: Sicherung greift, Original bleibt erhalten", () =>
    {
        var path = Path.Combine(folder, "probe.json");
        JsonStore.Save(path, new CrashHistory { CrashesUtc = [new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)] });
        JsonStore.Save(path, new CrashHistory { CrashesUtc = [new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)] });
        File.WriteAllText(path, "{ kaputt");
        Is(1, JsonStore.Load<CrashHistory>(path).CrashesUtc[0].Day);
        True(File.Exists(path + ".defekt"), "defekte Datei nicht aufgehoben");
    });
    Test("Leere oder null-Werte führen nicht zum Absturz", () =>
    {
        File.WriteAllText(VortexPaths.Settings, """{ "Taskbar": null, "Theme": { "Accent": null }, "Hotkeys": { "Emergency": null }, "Monitors": { "Disabled": null } }""");
        File.WriteAllText(VortexPaths.Layouts, """{ "Layouts": null, "ActiveId": null }""");
        using var service = new SettingsService();
        True(service.Current.Taskbar is not null && service.Current.Theme.Accent is not null && service.Current.Monitors.Disabled is not null, "null übernommen");
        True(service.Layouts.Layouts.Count > 0 && service.Layouts.Active is not null, "kein Layout");
    });
    Test("Unsinnige Zahlen werden begrenzt", () =>
    {
        var s = new VortexSettings { Taskbar = { Size = 99999, Opacity = -4 }, StartMenu = { Width = double.NaN } };
        s.Normalize();
        True(s.Taskbar.Size <= 200 && s.Taskbar.Opacity >= 0 && double.IsFinite(s.StartMenu.Width), $"{s.Taskbar.Size}/{s.Taskbar.Opacity}/{s.StartMenu.Width}");
    });

    Console.WriteLine("Wiederherstellung");
    Test("Originalzustand überlebt einen Absturz", () =>
    {
        SessionState.Begin(1, 1);
        SessionState.Begin(2, 3); // zweiter Start ohne Aufräumen: Zustand 3 stammt schon von VortexUI
        Is(1u, SessionState.Load().OriginalTaskbarState);
        SessionState.End();
        SessionState.Begin(3, 0);
        Is(0u, SessionState.Load().OriginalTaskbarState, "nach sauberem Ende");
        SessionState.End();
    });
    Test("Zwei Abstürze in zehn Minuten erzwingen den sicheren Modus", () =>
    {
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        True(!CrashHistory.ShouldForceSafeMode([now.AddMinutes(-1)], now), "schon nach einem");
        True(CrashHistory.ShouldForceSafeMode([now.AddMinutes(-8), now.AddMinutes(-1)], now), "nicht nach zweien");
        True(!CrashHistory.ShouldForceSafeMode([now.AddMinutes(-30), now.AddMinutes(-1)], now), "alte Abstürze zählen mit");
    });

    Console.WriteLine("Wetter");
    Test("Antwort wird gelesen, Lücken stören nicht", () =>
    {
        var r = WeatherClient.Parse("""
        { "current": { "temperature_2m": 3.4, "apparent_temperature": -0.2, "relative_humidity_2m": 81, "wind_speed_10m": 14.4, "weather_code": 71, "is_day": 0 },
          "daily": { "time": ["2026-12-26","2026-12-27"], "weather_code": [71,null], "temperature_2m_max": [4.1,null], "temperature_2m_min": [-1.5,null] } }
        """);
        Is(3.4, r.Temperature); Is(false, r.IsDay); Is(2, r.Days.Count); Is(-1.5, r.Days[0].Min);
        Is("Leichter Schneefall", WeatherClient.Describe(r.Code));
    });

    Console.WriteLine("Timer");
    var t0 = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
    Test("Countdown läuft, pausiert und endet zum richtigen Zeitpunkt", () =>
    {
        var t = new TimerItem { Seconds = 60 };
        t.Start(t0);
        Is(40.0, t.Remaining(t0.AddSeconds(20)));
        t.Pause(t0.AddSeconds(20));
        Is(40.0, t.Remaining(t0.AddSeconds(500)), "in der Pause");
        t.Start(t0.AddSeconds(500));
        True(t.Advance(t0.AddSeconds(539)) is null, "zu früh");
        Is(t0.AddSeconds(540), t.Advance(t0.AddSeconds(541))!.DueUtc);
        True(t.IsFinished && !t.IsRunning, "nicht beendet");
        t.Start(t0.AddSeconds(600));
        Is(60.0, t.Remaining(t0.AddSeconds(600)), "Neustart nach Ablauf");
    });
    Test("Wiederholungen holen verpasste Runden nach, ohne zu viele zu zählen", () =>
    {
        var t = new TimerItem { Seconds = 10, Repeat = 2 };
        t.Start(t0);
        t.Advance(t0.AddSeconds(10));
        Is(2, t.Round); Is(10.0, t.Remaining(t0.AddSeconds(10)));
        t.Advance(t0.AddSeconds(500));
        Is(3, t.Round, "letzte Runde");
        t.Advance(t0.AddSeconds(500));
        True(t.IsFinished, "nach drei Runden nicht fertig");
        var endless = new TimerItem { Seconds = 10, Repeat = -1 };
        endless.Start(t0);
        endless.Advance(t0.AddSeconds(35));
        Is(4, endless.Round); Is(5.0, endless.Remaining(t0.AddSeconds(35)));
    });
    Test("Pomodoro wechselt Fokus, Pause und lange Pause", () =>
    {
        var t = new TimerItem { Kind = TimerKind.Pomodoro, FocusMinutes = 25, BreakMinutes = 5, LongBreakMinutes = 15, LongBreakEvery = 2 };
        t.Start(t0);
        var now = t0.AddMinutes(25); t.Advance(now); Is(PomodoroPhase.Break, t.Phase);
        now = now.AddMinutes(5); t.Advance(now); Is(PomodoroPhase.Focus, t.Phase);
        now = now.AddMinutes(25); t.Advance(now); Is(PomodoroPhase.LongBreak, t.Phase); Is(900.0, t.Remaining(now));
    });
    Test("Timer überstehen Speichern und Neustart", () =>
    {
        var set = new TimerCollection { Items = [new() { Name = "Tee", Seconds = 180 }, new() { Kind = TimerKind.Stopwatch }] };
        set.Items[0].Start(t0); set.Items[1].Start(t0); set.Items[1].AddLap(t0.AddSeconds(5));
        JsonStore.Save(VortexPaths.Timers, set);
        var again = JsonStore.Load<TimerCollection>(VortexPaths.Timers);
        again.Normalize();
        Is(80.0, again.Items[0].Remaining(t0.AddSeconds(100))); Is(100.0, again.Items[1].Elapsed(t0.AddSeconds(100))); Is(1, again.Items[1].Laps.Count);
        Is(t0.AddSeconds(180), again.NextDue);
        Is(1, again.Advance(t0.AddSeconds(9999)).Count);
    });
    Test("Zeit verlängern", () => { var t = new TimerItem { Seconds = 60 }; t.Start(t0); t.AddTime(60, t0.AddSeconds(30)); Is(90.0, t.Remaining(t0.AddSeconds(30))); });
Test("Abgelaufenen Timer verlängern", () => { foreach (var length in new[] { 24.0, 900.0 }) { var t = new TimerItem { Seconds = length }; t.Start(t0); t.Advance(t0.AddSeconds(length)); t.AddTime(300, t0.AddSeconds(1000)); Is(300.0, t.Remaining(t0.AddSeconds(1000))); } });
    Test("Dauer lesen und anzeigen", () =>
    {
        foreach (var (text, want) in new[] { ("5", 300.0), ("5:30", 330), ("1:20:00", 4800), ("90s", 90), ("1h 30m", 5400), ("25 min", 1500), ("1,5h", 5400) }) { True(TimerItem.TryParseDuration(text, out var s), text); Is(want, s, text); }
        foreach (var bad in new[] { "", "abc", "5x", "0", "1:2:3:4", "-5" }) True(!TimerItem.TryParseDuration(bad, out _), $"'{bad}' angenommen");
        Is("5:00", TimerItem.Format(300)); Is("0:01", TimerItem.Format(0.2)); Is("1:01:05", TimerItem.Format(3665)); Is("0:03,4", TimerItem.Format(3.49, true));
    });

    Console.WriteLine("Lyrics");
    const string lrc = "[ti:Probe]\n[00:05.00]Erste Testzeile\n[00:10.50][00:20.50]Wiederholte Testzeile\n[00:15]Zeile ohne Hundertstel\n[00:25.250]<00:25.30>Wort <00:25.80>Stempel";
    Test("LRC wird zeitlich sortiert gelesen", () =>
    {
        var l = SyncedLyrics.Parse(lrc)!;
        Is(5, l.Lines.Count); Is("Zeile ohne Hundertstel", l.Lines[2].Text); Is(TimeSpan.FromSeconds(20.5), l.Lines[3].Time); Is("Wort Stempel", l.Lines[4].Text); Is(25250.0, l.Lines[4].Time.TotalMilliseconds);
    });
    Test("Aktuelle Zeile und Wartezeit", () =>
    {
        var l = SyncedLyrics.Parse(lrc)!;
        Is(-1, l.IndexAt(TimeSpan.FromSeconds(4.99))); Is(0, l.IndexAt(TimeSpan.FromSeconds(5))); Is(1, l.IndexAt(TimeSpan.FromSeconds(14.9))); Is(4, l.IndexAt(TimeSpan.FromMinutes(5)));
        Is(TimeSpan.FromSeconds(2.5), l.UntilNext(TimeSpan.FromSeconds(8))!.Value); True(l.UntilNext(TimeSpan.FromMinutes(1)) is null, "nach der letzten Zeile");
    });
    Test("Versatz verschiebt nach vorn", () => Is(TimeSpan.FromSeconds(4.5), SyncedLyrics.Parse("[offset:500]\n[00:05.00]a\n[00:09.00]b")!.Lines[0].Time));
    Test("Unsinniger Versatz wird übergangen", () => Is(TimeSpan.FromSeconds(5), SyncedLyrics.Parse("[offset:99999999999]\n[00:05.00]a\n[00:09.00]b")!.Lines[0].Time));
    Test("Text ohne echte Zeitstempel gilt nie als synchronisiert", () =>
    {
        foreach (var t in new[] { "", "Nur Text\nohne Zeiten", "[00:00.00]a\n[00:00.00]b\n[00:00.00]c", "[ar:Wer]\n[ti:Was]", "[00:01.00]eine Zeile" }) True(SyncedLyrics.Parse(t) is null, $"'{t}' angenommen");
    });
    Test("Suchtreffer mit abweichender Länge wird verworfen", () =>
    {
        var track = new TrackKey("Probe (Official Video)", "Wer", "", TimeSpan.FromSeconds(200));
        const string hits = """[{"trackName":"Probe","duration":260,"syncedLyrics":"[00:01.00]x\n[00:02.00]y"},{"trackName":"Probe","duration":201,"syncedLyrics":"[00:03.00]x\n[00:04.00]y"},{"trackName":"Anderes","duration":200,"syncedLyrics":"[00:09.00]x\n[00:10.00]y"}]""";
        True(LrcLib.ParseSearch(hits, track)!.Synced!.StartsWith("[00:03"), "falscher Treffer");
        True(LrcLib.ParseSearch(hits, track with { Duration = TimeSpan.FromSeconds(100) }) is null, "Länge ignoriert");
        True(LrcLib.ParseOne("""{"syncedLyrics":null,"plainLyrics":"x"}""") is { Synced: null, HasPlain: true }, "reiner Text");
        True(LrcLib.GetUri(track).Query.Contains("track_name=Probe&"), LrcLib.GetUri(track).Query);
    });

    Console.WriteLine("Steam");
    Test("Konten ohne Anmeldedaten lesen", () =>
    {
        var a = SteamFiles.Accounts("\"users\"\n{\n\t\"76561197960265729\"\n\t{\n\t\t\"AccountName\"\t\t\"geheim\"\n\t\t\"PersonaName\"\t\t\"Tester \\\"X\\\"\"\n\t\t\"MostRecent\"\t\t\"1\"\n\t\t\"Timestamp\"\t\t\"1700000000\"\n\t}\n}");
        Is("Tester \"X\"", a[0].PersonaName); Is("1", a[0].AccountId); True(!a[0].ToString().Contains("geheim"), "Kontoname übernommen");
    });
    Test("Bibliothek, Manifest und Spielzeit", () =>
    {
        Is(@"D:\Spiele", SteamFiles.LibraryFolders("\"libraryfolders\"{\"0\"{\"path\" \"C:\\\\Steam\"}\"1\"{\"path\" \"D:\\\\Spiele\"}}")[1]);
        var g = SteamFiles.Manifest("\"AppState\"{\"appid\" \"42\" \"name\" \"Probe\" \"StateFlags\" \"4\" \"SizeOnDisk\" \"1000\" \"LastPlayed\" \"0\"}")!;
        True(g is { AppId: 42, Name: "Probe", Installed: true, LastPlayed: null }, g.ToString());
        var p = SteamFiles.Playtimes("\"UserLocalConfigStore\"{\"Software\"{\"Valve\"{\"Steam\"{\"Apps\"{\"42\"{\"Playtime\" \"90\" \"LastPlayed\" \"1700000000\"}\"43\"{\"cloud\"{\"x\" \"1\"}}}}}}}");
        Is(1, p.Count); Is(1.5, p[42].Playtime.TotalHours);
    });
    Test("Erfolge aus Bitlisten zählen", () =>
    {
        static byte[] Node(string name, params byte[][] children) => [0, .. System.Text.Encoding.UTF8.GetBytes(name), 0, .. children.SelectMany(c => c), 8];
        static byte[] Int(string name, int value) => [2, .. System.Text.Encoding.UTF8.GetBytes(name), 0, .. BitConverter.GetBytes(value)];
        var schema = Node("42", Node("stats", Node("1", Node("bits", Node("0"), Node("1"), Node("31"))), Node("2", Int("min", 0))));
        var user = Node("cache", Node("1", Int("data", unchecked((int)0x80000001) | 4)), Node("2", Int("data", 77)));
        Is(new SteamAchievements(2, 3), SteamFiles.Achievements(schema, user)!);
    });
    Test("Beschädigte Dateien werfen nur erwartete Fehler", () =>
    {
        Is(0, SteamFiles.AppNames([1, 2, 3]).Count); Is(0, SteamFiles.AppNames(new byte[100]).Count); Is(0, SteamFiles.Accounts("\"users\"{{{").Count);
        try { Vdf.ParseBinary([1, 65, 66]); throw new Exception("kein Fehler"); } catch (FormatException) { }
    });

    Console.WriteLine("Adressen");
    Test("Webadressen prüfen", () =>
    {
        foreach (var ok in new[] { "https://www.twitch.tv", "discord.com/app", "http://localhost:8080/x", "192.168.0.1", "example.org:8443/a?b=c" }) True(WebAddress.Parse(ok, out var why) is not null, $"{ok}: {why}");
        foreach (var bad in new[] { "", "javascript:alert(1)", "file:///C:/x.html", "ms-settings:", "hallo welt", "abc", "https://user:pass@example.org", "data:text/html,x" }) True(WebAddress.Parse(bad, out var why) is null && why.Length > 0, bad + " angenommen");
    });
    Test("YouTube-Links erkennen", () =>
    {
        foreach (var u in new[] { "https://www.youtube.com/watch?v=abcdefghijk&t=5", "https://youtu.be/abcdefghijk?si=x", "youtube.com/shorts/abcdefghijk", "https://m.youtube.com/watch?list=1&v=abcdefghijk" }) Is("abcdefghijk", WebAddress.Parse(u, out _)?.VideoId, u);
        True(WebAddress.ForWallpaper("https://www.youtube.com/@kanal", out var p1) is null && p1.Contains("YouTube"), p1);
        True(WebAddress.ForWallpaper("https://example.org/seite", out var p2) is null && p2.Contains(".mp4"), p2);
        True(WebAddress.ForWallpaper("https://notyoutube.com/watch?v=abcdefghijk", out _) is null, "fremde Seite");
        Is(WebKind.VideoFile, WebAddress.ForWallpaper("https://example.org/a.MP4?x=1", out _)!.Kind);
    });

    Console.WriteLine("Flächen");
    Test("Bildausschnitt füllt, passt ein und folgt dem Bildmittelpunkt", () =>
    {
        void Near(double want, double got, string what) => True(Math.Abs(want - got) < 0.01, $"{what}: {got} statt {want}");
        var fill = WallpaperMath.Place(1000, 1000, 1600, 900, WallpaperFit.Fill, 1, 0.5, 0);
        Near(1600, fill.Width, "Füllen breit"); Near(1600, fill.Height, "Füllen hoch"); Near(0, fill.Y, "Fokus oben");
        Near(-700, WallpaperMath.Place(1000, 1000, 1600, 900, WallpaperFit.Fill, 1, 0.5, 1).Y, "Fokus unten");
        var fit = WallpaperMath.Place(1000, 1000, 1600, 900, WallpaperFit.Fit, 1, 0, 0);
        Near(900, fit.Width, "Einpassen"); Near(350, fit.X, "Rand gleich verteilt");
        var stretch = WallpaperMath.Place(1000, 500, 1600, 900, WallpaperFit.Stretch, 1, 0.5, 0.5);
        Near(1600, stretch.Width, "Strecken"); Near(900, stretch.Height, "Strecken");
        Near(1100, WallpaperMath.Place(1000, 500, 800, 600, WallpaperFit.Center, 1.1, 0.5, 0.5).Width, "Zentriert mit Zoom");
        Near(1600, WallpaperMath.Place(0, 0, 1600, 900, WallpaperFit.Fill, 1, 0.5, 0.5).Width, "Leeres Bild");
    });
    Test("Freie Fläche für den Player berührt kein Widget", () =>
    {
        var area = new Box(0, 0, 1600, 900);
        Box[] widgets = [new(20, 20, 400, 300), new(1200, 20, 380, 860), new(20, 600, 500, 280)];
        var found = LayoutMath.LargestFree(widgets, area, 16.0 / 9, 20, 356);
        True(found is not null, "Platz vorhanden");
        var b = found!.Value;
        True(Math.Abs(b.Width / b.Height - 16.0 / 9) < 0.001 && b.Width >= 356, "Verhältnis und Mindestbreite");
        True(b.X >= 0 && b.Y >= 0 && b.Right <= 1600 && b.Bottom <= 900, "im Bereich");
        foreach (var w in widgets) True(b.Right <= w.X || b.X >= w.Right || b.Bottom <= w.Y || b.Y >= w.Bottom, "überdeckt ein Widget");
        True(LayoutMath.LargestFree([new(0, 0, 1600, 900)], area, 16.0 / 9, 20, 356) is null, "kein Platz");
        True(LayoutMath.LargestFree([], area, 16.0 / 9, 20, 356)!.Value.Width > 1500, "leerer Desktop");
    });
    Console.WriteLine("Mond");
    Test("Finsternisse liegen auf Neu- und Vollmond", () =>
    {
        // Sonnenfinsternisse nur bei Neumond, Mondfinsternisse nur bei Vollmond.
        foreach (var sun in new[] { new DateTime(2024, 4, 8, 18, 0, 0, DateTimeKind.Utc), new DateTime(2026, 8, 12, 18, 0, 0, DateTimeKind.Utc) })
        { var p = Moon.Phase(sun); True(Math.Min(p, 1 - p) < 0.03, $"{sun:d}: {p:0.000}"); Is("Neumond", Moon.Name(p)); True(Moon.Illumination(p) < 0.02, "dunkel"); }
        foreach (var moon in new[] { new DateTime(2025, 3, 14, 7, 0, 0, DateTimeKind.Utc), new DateTime(2025, 9, 7, 18, 0, 0, DateTimeKind.Utc) })
        { var p = Moon.Phase(moon); True(Math.Abs(p - 0.5) < 0.03, $"{moon:d}: {p:0.000}"); Is("Vollmond", Moon.Name(p)); True(Moon.Illumination(p) > 0.98, "hell"); }
    });
    Console.WriteLine("Rechner");
    Test("Rechenregeln", () =>
    {
        foreach (var (text, want) in new[] { ("2+3*4", "14"), ("(2+3)×4", "20"), ("0,1+0,2", "0,3"), ("2^3^2", "512"), ("-2²", "-4"), ("200+10%", "220"), ("50%", "0,5"), ("√16+1", "5"), ("1234567*2", "2.469.134"), ("2(3+4)", "14") })
        { True(Calculator.TryEvaluate(text, out var v, out var p), $"{text}: {p}"); Is(want, Calculator.Format(v), text); }
        foreach (var bad in new[] { "1/0", "2+", "abc", "√-1", ")" }) True(!Calculator.TryEvaluate(bad, out _, out var p) && p.Length > 0, bad);
    });

    Test("Ergebnis lässt sich weiterverwenden", () =>
    {
        foreach (var (text, want) in new[] { ("1E+15*2", "2E+15"), ("9,999999E+16/1E+16", "9,999999"), ("1E-10*1E+10", "1"), ("2π-π-π", "0"), ("1.234,56+1", "1.235,56"), ("1,234.5*2", "2.469") })
        { True(Calculator.TryEvaluate(text, out var v, out var p), $"{text}: {p}"); Is(want, Calculator.Format(v), text); }
        True(!Calculator.TryEvaluate("2E", out _, out _), "2E");
    });

    Console.WriteLine("Klang");
    Test("Ton landet im richtigen Frequenzband", () =>
    {
        var samples = Enumerable.Range(0, 2048).Select(i => 0.5f * MathF.Sin(2 * MathF.PI * 1000 * i / 48000f)).ToArray();
        var bands = Spectrum.Bands(samples, 48000, 24);
        var peak = Array.IndexOf(bands, bands.Max());
        True(Math.Abs(24 * Math.Log(1000 / 40.0) / Math.Log(16000 / 40.0) - 0.5 - peak) <= 1, $"Band {peak}"); True(bands[peak] > 0.7 && bands[2] < 0.4, $"{bands[peak]} / {bands[2]}");
        True(Spectrum.Bands(new float[2048], 48000, 24).All(b => b == 0), "Stille");
    });

    Console.WriteLine("Anpassung an den Hintergrund");
    static PixelMap Flat(byte r, byte g, byte b) => new(40, 40, [.. Enumerable.Range(0, 1600).SelectMany(_ => new[] { b, g, r, (byte)255 })]);
    var everything = new AdaptiveSettings { Material = false };
    Test("Text bleibt auf jedem einfarbigen Grund und Material lesbar", () =>
    {
        foreach (var (r, g, b) in new (byte, byte, byte)[] { (0, 0, 0), (255, 255, 255), (128, 128, 128), (255, 220, 40), (30, 60, 200), (200, 40, 40), (120, 200, 120) })
            foreach (var (id, name, _) in GlassMaterials.All)
            {
                var stats = Flat(r, g, b).Analyze(new Box(0, 0, 1, 1));
                var glass = GlassMaterials.Create(id);
                var look = AdaptiveEngine.Decide(stats, glass, Rgb.Parse("#0D0820", Rgb.Black), glass.Tint, everything);
                var contrast = AdaptiveEngine.WorstContrast(stats, look.Tint, look.Alpha, look.DarkText);
                True(contrast >= AdaptiveEngine.Readable, $"{name} auf {r},{g},{b}: {contrast:0.0}");
            }
    });
    Test("Heller Grund ergibt dunklen Text, dunkler hellen", () =>
    {
        var clear = GlassMaterials.Create(GlassMaterial.Clear);
        True(AdaptiveEngine.Decide(Flat(250, 250, 250).Analyze(new Box(0, 0, 1, 1)), clear, Rgb.Black, clear.Tint, everything).DarkText, "hell");
        True(!AdaptiveEngine.Decide(Flat(10, 10, 20).Analyze(new Box(0, 0, 1, 1)), clear, Rgb.Black, clear.Tint, everything).DarkText, "dunkel");
    });
    Test("Akzentfarbe folgt dem Bild, graue Bilder bleiben violett", () =>
    {
        var (h, _, _) = Rgb.Parse(Flat(20, 120, 60).ExtractPalette().Accent, Rgb.Black).ToHsl();
        True(h is > 120 and < 170, $"Farbton {h}");
        Is("#A63BFF", Flat(90, 90, 90).ExtractPalette().Accent);
    });

    Console.WriteLine("Widget-Baukasten");
    Test("Ziehen, Skalieren und Einrasten", () =>
    {
        Is(new Box(10, 10, 140, 60), CanvasMath.Drag(new Box(10, 10, 100, 40), "SE", 40, 20, false));
        Is(8.0, CanvasMath.Drag(new Box(10, 10, 100, 40), "W", 500, 0, false).Width, "Mindestgröße");
        var ratio = CanvasMath.Drag(new Box(0, 0, 100, 50), "SE", 100, 0, true); Is(2.0, ratio.Width / ratio.Height, "Seitenverhältnis");
        var snapped = CanvasMath.Snap(new Box(97, 40, 100, 20), "", [], 300, 200, 6, out var gx, out _);
        Is(100.0, snapped.X); Is(150.0, gx);
        Is(300.0, CanvasMath.Snap(new Box(100, 40, 196, 20), "E", [], 300, 200, 6, out _, out _).Right, "rechter Rand");
    });
    Test("Export und Import erhalten Inhalt und Bilder", () =>
    {
        var w = new CustomWidget { Name = "Probe", Elements = [new() { Kind = ElementKind.Image, Image = "a.png" }, new() { Kind = ElementKind.Button, Action = ElementAction.OpenUrl, Target = "https://example.org" }] };
        var back = WidgetPackage.Import(WidgetPackage.Export(w, name => name == "a.png" ? [1, 2, 3] : null));
        Is("Probe", back.Widget!.Name); Is(3, back.Images["a.png"].Length); Is("https://example.org", back.Widget.ExternalTargets.Single()); True(back.Widget.Id != w.Id, "gleiche Kennung");
    });
    Test("Fremde oder manipulierte Dateien werden abgewiesen", () =>
    {
        foreach (var bad in new[] { "", "{}", "[1]", "kein json", """{"Format":"anderes","Widget":{}}""", """{"Format":"vortexui-widget","Version":9,"Widget":{}}""" })
            try { WidgetPackage.Import(System.Text.Encoding.UTF8.GetBytes(bad)); throw new Exception($"'{bad}' angenommen"); } catch (InvalidDataException) { }
        var evil = WidgetPackage.Import(System.Text.Encoding.UTF8.GetBytes("""{"Format":"vortexui-widget","Version":1,"Widget":{"Id":"..\\..\\x","Name":null,"Width":1e99,"Elements":[{"Image":"..\\..\\geheim.png"},null]},"Images":{"..\\..\\x.png":"AAAA"}}"""));
        True(evil.Images.Count == 0 && evil.Widget!.Elements.Count == 1 && evil.Widget.Elements[0].Image == "" && evil.Widget.Width <= CustomWidget.MaxSize && evil.Widget.Id.All(char.IsLetterOrDigit), "nicht bereinigt");
    });

    Console.WriteLine("Datum, Ecken und Zwischenablage");
    Test("Weltuhr kennt alle angebotenen Orte und nennt den Abstand", () =>
    {
        var utc = new DateTime(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);
        foreach (var (id, name) in WorldClock.Places) True(WorldClock.At(id, utc) is not null, name);
        var berlin = WorldClock.At("Europe/Berlin", utc)!.Value;
        Is(new DateTime(2026, 12, 29, 21, 0, 0), berlin);
        Is("Morgen, +8 Std", WorldClock.Difference(WorldClock.At("Asia/Tokyo", utc)!.Value, berlin)); Is("Heute, \u22126 Std", WorldClock.Difference(WorldClock.At("America/New_York", utc)!.Value, berlin));
        Is("Morgen, +4,5 Std", WorldClock.Difference(WorldClock.At("Asia/Kolkata", utc)!.Value, berlin)); Is("Heute, gleiche Zeit", WorldClock.Difference(WorldClock.At("Europe/Paris", utc)!.Value, berlin));
        True(WorldClock.At("Mars/Olympus", utc) is null, "unbekannte Zone");
    });
    Test("Tage bis zum Anlass: jährlich, einmalig, Schalttag", () =>
    {
        var today = new DateOnly(2026, 12, 29);
        Is(new DateOnly(2027, 1, 1), DayCount.Next(new(2000, 1, 1), true, today)); Is(new DateOnly(2000, 1, 1), DayCount.Next(new(2000, 1, 1), false, today)); Is(today, DayCount.Next(new(1990, 12, 29), true, today));
        Is(new DateOnly(2027, 2, 28), DayCount.Next(new(2024, 2, 29), true, today)); Is(new DateOnly(2028, 2, 29), DayCount.Next(new(2024, 2, 29), true, new(2027, 3, 1)));
        Is(("3", "Tage"), DayCount.Text(3)); Is(("Heute", ""), DayCount.Text(0)); Is(("1.200", "Tage her"), DayCount.Text(-1200));
    });
    Test("Themes nach Tageszeit: einmal je Abschnitt, auch über Mitternacht", () =>
    {
        var t = new ThemeSchedule { Day = "hell", Night = "dunkel", DayFrom = 7, NightFrom = 19.5 };
        True(t.Due(new(2026, 12, 29, 12, 0, 0)) is null, "ausgeschaltet"); t.Enabled = true;
        Is(("2026-12-29 Tag", "hell"), t.Due(new(2026, 12, 29, 12, 0, 0))!.Value);
        t.Applied = "2026-12-29 Tag"; True(t.Due(new(2026, 12, 29, 19, 29, 0)) is null, "noch Tag");
        Is(("2026-12-29 Abend", "dunkel"), t.Due(new(2026, 12, 29, 19, 30, 0))!.Value);
        t.Applied = "2026-12-29 Abend"; True(t.Due(new(2026, 12, 30, 6, 59, 0)) is null, "dieselbe Nacht"); Is("hell", t.Due(new(2026, 12, 30, 7, 0, 0))!.Value.Preset);
        (t.DayFrom, t.NightFrom) = (22, 6); Is("hell", t.Due(new(2026, 12, 30, 2, 0, 0))!.Value.Preset); Is("dunkel", t.Due(new(2026, 12, 30, 12, 0, 0))!.Value.Preset);
    });
    Test("Aktive Ecken treffen nur die Ecke, auch auf einem Monitor links vom ersten", () =>
    {
        var c = new CornerSettings { TopLeft = CornerAction.StartMenu, BottomRight = CornerAction.Lock };
        True(c.Any && !new CornerSettings().Any, "belegt");
        Is(CornerAction.StartMenu, c.At(-1920, 0, -1920, 0, 0, 1080)); Is(CornerAction.Lock, c.At(-1, 1079, -1920, 0, 0, 1080));
        Is(CornerAction.None, c.At(-1900, 0, -1920, 0, 0, 1080)); Is(CornerAction.None, c.At(-1, 0, -1920, 0, 0, 1080), "Ecke ohne Belegung");
    });
    Test("Verlauf der Zwischenablage: neueste zuerst, ohne Doppelte, begrenzt", () =>
    {
        var h = new ClipHistory(3);
        foreach (var text in new[] { "a", "b", "a", "a", " ", "c", "d" }) h.Add(text);
        Is("d,c,a", string.Join(',', h.Items)); True(!h.Add("d") && !h.Add(null) && !h.Add(new string('x', 300_000)), "nichts Neues");
        Is("eins zwei drei", ClipHistory.Preview("  eins\r\n\tzwei   drei\n"));
    });

    UpdateTests.Run(Test, folder);
    UsageTests.Run(Test, folder);
    AppDesignTests.Run(Test, folder);
    MotionTests.Run(Test, folder);
    DiscordTests.Run(Test, folder);

    Console.WriteLine("Neue Einstellungen");
    Test("Alte Einstellungsdatei bekommt die neuen Vorgaben", () =>
    {
        File.WriteAllText(VortexPaths.Settings, """{ "SchemaVersion": 1, "Theme": { "GlassOpacity": 0.55 }, "Desktop": { "Dim": 0.1 } }""");
        using var service = new SettingsService();
        Is(GlassMaterial.Purple, service.Current.Theme.Glass.Material); Is(service.Current.Theme.Glass.Tint, service.Current.Theme.GlassOpacity); Is(0.1, service.Current.Desktop.Dim); True(service.Current.Timers.Presets.Count > 0, "keine Presets");
    });
    Test("Nach dem Zurücksetzen bleibt die nächste Änderung erhalten", () =>
    {
        using var service = new SettingsService();
        service.ResetSettings();
        var scale = service.Current.Taskbar.Motion.Scale;
        service.Update(SettingsSection.Animations, s => s.Animations.HoverEffects = false);
        Is(scale, service.Current.Taskbar.Motion.Scale);
    });
    Test("Aufgabe zum Anmelden: gültig, ohne Zeitlimit und mit Sonderzeichen im Pfad", () =>
    {
        const string exe = @"C:\Eigene & <neue> Dateien\Vortex ui\VortexUI.exe";
        var root = System.Xml.Linq.XElement.Parse(LogonTask.Xml(exe, "--autostart", "S-1-5-21-1", "Probe & Text"));
        string Value(string name) => root.Descendants().Single(e => e.Name.LocalName == name).Value;
        Is(exe, Value("Command")); Is("--autostart", Value("Arguments")); Is(@"C:\Eigene & <neue> Dateien\Vortex ui", Value("WorkingDirectory"));
        Is("PT0S", Value("ExecutionTimeLimit")); Is("false", Value("DisallowStartIfOnBatteries")); Is("false", Value("StopIfGoingOnBatteries")); Is("LeastPrivilege", Value("RunLevel")); Is("4", Value("Priority"));
        True(root.Descendants().Where(e => e.Name.LocalName == "UserId").Select(e => e.Value).SequenceEqual(["S-1-5-21-1", "S-1-5-21-1"]), "Benutzer");
    });
    Test("Heruntergeladene EXE mit Versionsnummer wird als VortexUI erkannt", () =>
    {
        foreach (var name in new[] { "VortexUI", "vortexui", "VortexUI-0.6.0", "VortexUI-0.7.0 (1)", "VortexUI (2)", "VortexUI-remake", "VortexUI-remake (1)", "VortexUI-remake-0.8.0" }) True(Ipc.IsApp(name), name);
        foreach (var name in new[] { "VortexGuard", "VortexUI.Tests", "VortexUI-Setup", "MeinVortexUI" }) True(!Ipc.IsApp(name), name);
    });
    Test("Testinstanz und normale Instanz benutzen getrennte Signale", () => True(Ipc.InstanceMutex != @"Local\VortexUI.Instance" && Ipc.InstanceMutex.StartsWith(@"Local\VortexUI.Instance."), Ipc.InstanceMutex));
}
finally { try { Directory.Delete(folder, true); } catch (IOException) { } }

Console.WriteLine($"\n{passed} bestanden, {failed} fehlgeschlagen");
return failed == 0 ? 0 : 1;
