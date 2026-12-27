/// <summary>Prüfungen für die VortexUI App Appearance Engine, soweit sie ohne fremde Fenster auskommen.</summary>
internal static class AppDesignTests
{
    private static void Is<T>(T expected, T actual, string what = "Wert")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: erwartet {expected}, war {actual}");
    }

    private static void True(bool condition, string what) { if (!condition) throw new Exception(what); }

    private static SupportLevel Level(AppTraits traits, AppFeature feature) => AppSupport.Assess(traits).Single(f => f.Feature == feature).Level;

    public static void Run(Action<string, Action> test, string folder)
    {
        Console.WriteLine("App-Designs");
        test("Beschädigte Profile werden bereinigt", () =>
        {
            var settings = new VortexSettings { Appearance = new() { Profiles = [new() { Key = "" }, new() { Key = "a.exe", Design = new() { Opacity = 0.01, OutlineWidth = 99, Border = "rot", Outline = "", Accent = "#12", Radius = double.NaN } }, new() { Key = "A.EXE" }, null!] } };
            settings.Normalize();
            var profile = settings.Appearance.Profiles.Single();
            Is("a.exe", profile.Name);
            Is(AppDesign.MinOpacity, profile.Design.Opacity, "Ein Fenster darf nie unsichtbar werden");
            Is(12.0, profile.Design.OutlineWidth);
            Is("", profile.Design.Border);
            Is(AppDesign.AccentColor, profile.Design.Outline);
            Is("", profile.Design.Accent);
            Is(10.0, profile.Design.Radius);
        });
        test("Farben im Format von Windows", () =>
        {
            Is(0x0030A6FF, AppDesign.ColorRef("#FFA630"));
            var look = new AppDesign { Border = AppDesign.AccentColor, Caption = "#010203", Corners = AppCorners.Small, Material = AppMaterial.Acrylic, Shade = AppShade.Light, Opacity = 0.8 }.ToNative("#A63BFF");
            Is(0x00FF3BA6, look.Border!.Value);
            Is(0x00030201, look.Caption!.Value);
            Is<int?>(null, look.CaptionText);
            Is(3, look.Corners!.Value); Is(3, look.Material!.Value); Is(0, look.Dark!.Value); Is((byte)204, look.Alpha!.Value);
            Is(NativeLook.Unchanged, new AppDesign().ToNative("#A63BFF"), "Leeres Design");
        });
        test("Umrandung bleibt am Fenster", () =>
        {
            Is(8.0, AppDesign.MaxRadius(0, 8));
            // Auf der Diagonalen muss die Fensterecke innerhalb der Außenkante liegen.
            foreach (var width in new[] { 1.0, 4, 12 })
            {
                var r = AppDesign.MaxRadius(width, 8);
                double outer = r * (Math.Sqrt(2) - 1), inner = width * Math.Sqrt(2) + 8 * (Math.Sqrt(2) - 1);
                True(outer <= inner + 1e-9, $"Ecke schaut bei {width} px hervor");
            }
        });
        test("Gesperrte Programme", () =>
        {
            True(AppSupport.Blocked(@"C:\X\VortexUI.exe") is not null, "VortexUI selbst");
            True(AppSupport.Blocked(@"C:\X\VortexGuard.exe") is not null, "Wächter");
            True(AppSupport.Blocked(@"D:\SteamLibrary\steamapps\common\Spiel\spiel.exe") is not null, "Steam-Spiel");
            True(AppSupport.Blocked(@"C:\Users\x\AppData\Local\Roblox\Versions\version-1\RobloxPlayerBeta.exe") is not null, "Roblox");
            True(AppSupport.Blocked(@"C:\Windows\explorer.exe", "Shell_TrayWnd") is not null, "Taskleiste");
            True(AppSupport.Blocked(@"C:\Windows\explorer.exe", "Progman") is not null, "Desktop");
            Is(null, AppSupport.Blocked(@"C:\Windows\explorer.exe", "CabinetWClass"));
            Is(null, AppSupport.Blocked(@"C:\Program Files\Editor\editor.exe", "Chrome_WidgetWin_1"));
        });
        test("Anzeige sagt, was geht", () =>
        {
            var classic = new AppTraits("ClassicWindow", false, false, false);
            Is(SupportLevel.Yes, Level(classic, AppFeature.Caption));
            var store = new AppTraits("ApplicationFrameWindow", true, false, false);
            Is(SupportLevel.No, Level(store, AppFeature.Caption)); Is(SupportLevel.No, Level(store, AppFeature.Material)); Is(SupportLevel.Yes, Level(store, AppFeature.Border));
            Is(SupportLevel.No, Level(classic with { Layered = true }, AppFeature.Opacity));
            True(AppSupport.Assess(classic with { NoAccess = true }).All(f => f.Level == SupportLevel.No), "Mit Adminrechten geht nichts");
            Is(SupportLevel.No, Level(classic with { Rejected = [AppFeature.Border] }, AppFeature.Border));
            Is(Enum.GetValues<AppFeature>().Length, AppSupport.Assess(classic).Select(f => f.Feature).Distinct().Count(), "Jede Funktion hat eine Aussage");
            True(AppSupport.Assess(store).All(f => f.Note.Length > 0), "Jede Aussage ist begründet");
        });
        test("Profile überstehen Speichern und Laden", () =>
        {
            var file = Path.Combine(folder, "designs.json");
            var settings = new VortexSettings();
            settings.Appearance.Profiles.Add(new AppProfile { Key = "App!Id", Name = "Rechner", Design = AppDesignPresets.Create("sakura"), Seen = new AppTraits("Notepad", true, false, false, [AppFeature.Material]) });
            settings.Normalize();
            JsonStore.Save(file, settings);
            var loaded = JsonStore.Load<VortexSettings>(file);
            loaded.Normalize();
            var profile = loaded.Appearance.Find("app!id")!;
            Is("Sakura", AppDesignPresets.NameOf(profile.Design));
            Is("#FF7AB8", profile.Design.Accent);
            Is(AppFeature.Material, profile.Seen!.Rejected!.Single());
        });
        test("Vorlagen sind gültig und unabhängig", () =>
        {
            foreach (var preset in AppDesignPresets.All)
            {
                var copy = AppDesignPresets.Create(preset.Id);
                var before = System.Text.Json.JsonSerializer.Serialize(copy);
                copy.Normalize();
                Is(before, System.Text.Json.JsonSerializer.Serialize(copy), preset.Name);
                copy.Opacity = 0.6;
                True(preset.Design.Opacity != 0.6, "Änderung schlägt auf die Vorlage durch");
            }
        });
    }
}
