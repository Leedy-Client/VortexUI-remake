namespace VortexUI.Core;

public sealed class WidgetInstance
{
    public const string PrimaryMonitor = "primary";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "";
    public string Monitor { get; set; } = PrimaryMonitor;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    /// <summary>Größe der Desktop-Fläche (DIP), für die X/Y gespeichert wurden. Grundlage der Umrechnung bei anderer Auflösung.</summary>
    public double RefWidth { get; set; }
    public double RefHeight { get; set; }
    public bool Visible { get; set; } = true;
    public Dictionary<string, string> Options { get; set; } = [];

    public WidgetInstance Clone() => new()
    {
        Type = Type, Monitor = Monitor, X = X, Y = Y, Width = Width, Height = Height,
        RefWidth = RefWidth, RefHeight = RefHeight, Visible = Visible, Options = new(Options),
    };
}

public sealed class DesktopLayout
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Layout";
    public List<WidgetInstance> Widgets { get; set; } = [];

    public DesktopLayout Duplicate(string name) => new() { Name = name, Widgets = Widgets.Select(w => w.Clone()).ToList() };
}

public sealed class LayoutCollection
{
    public string ActiveId { get; set; } = "";
    public List<DesktopLayout> Layouts { get; set; } = [];

    public DesktopLayout Active
    {
        get
        {
            Normalize();
            return Layouts.First(l => l.Id == ActiveId);
        }
    }

    public DesktopLayout Next()
    {
        Normalize();
        var index = Layouts.FindIndex(l => l.Id == ActiveId);
        return Layouts[(index + 1) % Layouts.Count];
    }

    public void Normalize()
    {
        Layouts ??= [];
        Layouts.RemoveAll(l => l is null);
        foreach (var layout in Layouts)
        {
            layout.Widgets ??= [];
            layout.Widgets.RemoveAll(w => w is null || string.IsNullOrEmpty(w.Type) || !double.IsFinite(w.X + w.Y + w.Width + w.Height));
            foreach (var w in layout.Widgets) w.Options ??= [];
        }
        if (Layouts.Count == 0) Layouts.AddRange(DefaultLayouts.Create());
        if (Layouts.All(l => l.Id != ActiveId)) ActiveId = Layouts[0].Id;
    }
}

/// <summary>Mitgelieferte Startlayouts, bezogen auf eine Fläche von 2560×1440 DIP.</summary>
public static class DefaultLayouts
{
    private const double W = 2560, H = 1440;

    private static WidgetInstance Make(string type, double x, double y, double w, double h) => new()
    {
        Type = type, X = x, Y = y, Width = w, Height = h, RefWidth = W, RefHeight = H,
    };

    public static List<DesktopLayout> Create() =>
    [
        new()
        {
            Name = "Mondnacht",
            Widgets =
            [
                Make("clock.large", 1000, 48, 560, 210),
                Make("music", 1020, 274, 520, 150),
                Make("system", 2136, 48, 384, 300),
                Make("weather", 2136, 368, 384, 190),
                Make("todo", 2136, 578, 384, 290),
                Make("network", 2136, 888, 384, 170),
            ],
        },
        new()
        {
            Name = "Fokus",
            Widgets = [Make("clock.large", 960, 90, 640, 240), Make("notes", 2120, 60, 390, 400)],
        },
        new()
        {
            Name = "Übersicht",
            Widgets =
            [
                Make("clock.small", 48, 48, 260, 100),
                Make("calendar", 48, 168, 340, 360),
                Make("quickaccess", 48, 548, 340, 300),
                Make("system", 2136, 48, 384, 300),
                Make("sysinfo", 2136, 368, 384, 300),
                Make("volume", 2136, 688, 384, 120),
                Make("music", 2136, 828, 384, 190),
            ],
        },
    ];
}
