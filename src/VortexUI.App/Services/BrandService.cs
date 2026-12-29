using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace VortexUI.App;

public sealed record BrandIcon(string Id, string Name, string File, bool IsOwn = false);

/// <summary>Symbole für die Startfläche der Leiste: mitgelieferter Katalog und eigene, importierte Dateien.</summary>
public sealed class BrandService(VortexHost host)
{
    public static readonly string[] Extensions = [".svg", ".png", ".ico", ".jpg", ".jpeg", ".webp"];
    private const long MaxBytes = 12_000_000;
    private static string CatalogFolder => Path.Combine(AppFiles.Assets, "Icons");
    private static string OwnFolder => Path.Combine(VortexPaths.Icons, "leiste");
    private readonly Dictionary<string, ImageSource?> _cache = [];
    private List<BrandIcon>? _catalog;

    public IReadOnlyList<BrandIcon> Catalog
    {
        get
        {
            if (_catalog is not null) return _catalog;
            try { _catalog = JsonSerializer.Deserialize<List<BrandIcon>>(File.ReadAllText(Path.Combine(CatalogFolder, "symbole.json")), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })?.FindAll(i => File.Exists(Path.Combine(CatalogFolder, i.File))); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { Log.Error("Symbolkatalog", ex); }
            return _catalog ??= [];
        }
    }

    public IReadOnlyList<BrandIcon> Own => !Directory.Exists(OwnFolder) ? [] :
        [.. new DirectoryInfo(OwnFolder).GetFiles().Where(f => Extensions.Contains(f.Extension.ToLowerInvariant())).OrderBy(f => f.CreationTimeUtc).Select(f => new BrandIcon(BrandSettings.OwnPrefix + f.Name, Title(f.Name), f.Name, true))];

    /// <summary>Gespeichert wird "Name.Prüfsumme.svg", angezeigt nur der Name.</summary>
    private static string Title(string file) => Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file));

    public string Name(BrandSettings brand) => brand.OwnFile is { } own ? Title(own) : Catalog.FirstOrDefault(i => i.Id == brand.Icon)?.Name ?? "Unbekannt";

    /// <summary>Bild des gewählten Symbols. Fehlt die Datei, springt das erste Symbol des Katalogs ein, damit die Startfläche nie leer ist.</summary>
    public ImageSource? Load(string id) => LoadCached(id) ?? (id == "vortex" ? null : LoadCached("vortex"));

    private ImageSource? LoadCached(string id)
    {
        var own = id.StartsWith(BrandSettings.OwnPrefix, StringComparison.Ordinal);
        var file = own ? Path.GetFileName(id[BrandSettings.OwnPrefix.Length..]) : Catalog.FirstOrDefault(i => i.Id == id)?.File;
        if (string.IsNullOrEmpty(file)) return null;
        var path = Path.Combine(own ? OwnFolder : CatalogFolder, Path.GetFileName(file));
        var key = $"{path}|{host.Theme.Accent}|{host.Theme.Accent2}";
        if (_cache.TryGetValue(key, out var known)) return known;
        if (_cache.Count > 80) _cache.Clear();
        ImageSource? image = null;
        try { image = Read(path, out _); }
        catch (Exception ex) when (IsBadFile(ex)) { Log.Warn($"Leistensymbol {file}: {ex.Message}"); }
        return _cache[key] = image;
    }

    private static bool IsBadFile(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or NotSupportedException or FormatException or ArgumentException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException;

    private static ImageSource Read(string path, out string? note)
    {
        note = null;
        var data = File.ReadAllBytes(path);
        if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new StreamReader(new MemoryStream(data), System.Text.Encoding.UTF8, true);
            var svg = new SvgImage(reader.ReadToEnd(), key => (key == "currentColor" ? Application.Current.TryFindResource("AccentBrightBrush") : key == "vx-verlauf" ? Application.Current.TryFindResource("AccentGradient") : null) as Brush);
            if (svg.Missing.Count > 0) note = "Nicht dargestellt werden: " + string.Join(", ", svg.Missing) + ".";
            return svg.Image;
        }
        // Symboldateien enthalten mehrere Größen, die größte bleibt auch auf hochauflösenden Schirmen scharf.
        var decoder = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).ThenByDescending(f => f.Format.BitsPerPixel).First();
        if (frame.PixelWidth < 1 || frame.PixelHeight < 1) throw new InvalidDataException("Das Bild ist leer.");
        var factor = 256.0 / Math.Max(frame.PixelWidth, frame.PixelHeight);
        if (factor < 1) frame = new TransformedBitmap(frame, new ScaleTransform(factor, factor));
        frame = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        frame = BitmapFrame.Create(frame);
        frame.Freeze();
        return frame;
    }

    /// <summary>Prüft eine Datei, kopiert sie in den Datenordner und liefert ihre Kennung. Das Original kann danach gelöscht werden.</summary>
    public (string? Id, string Message) Import(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (!Extensions.Contains(extension)) return (null, $"„{name}“ ist kein unterstütztes Format. Möglich sind SVG, PNG, ICO, JPG und WEBP.");
            if (new FileInfo(path).Length > MaxBytes) return (null, $"„{name}“ ist größer als 12 MB und damit zu groß für ein Symbol.");
            Read(path, out var note); // Erst lesen, dann übernehmen: Kaputte Dateien kommen nie in die Auswahl.
            var data = File.ReadAllBytes(path);
            var title = new string([.. Path.GetFileNameWithoutExtension(path).Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')]).Trim();
            var file = $"{(title.Length == 0 ? "Symbol" : title.Length > 40 ? title[..40] : title)}.{Convert.ToHexString(SHA256.HashData(data), 0, 4).ToLowerInvariant()}{extension}";
            Directory.CreateDirectory(OwnFolder);
            File.WriteAllBytes(Path.Combine(OwnFolder, file), data);
            _cache.Clear();
            Log.Info($"Leistensymbol importiert: {file}");
            return (BrandSettings.OwnPrefix + file, note ?? "");
        }
        catch (Exception ex) when (IsBadFile(ex))
        {
            Log.Warn($"Symbolimport {name}: {ex.Message}");
            return (null, ex is InvalidDataException ? $"„{name}“ lässt sich nicht verwenden. {ex.Message}" : $"„{name}“ ist beschädigt oder kein gültiges Bild.");
        }
    }

    public void Delete(BrandIcon icon)
    {
        if (!icon.IsOwn) return;
        try { File.Delete(Path.Combine(OwnFolder, Path.GetFileName(icon.File))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Symbol löschen: " + ex.Message); }
        _cache.Clear();
    }

    /// <summary>Das gewählte Symbol in gewünschter Größe, auf Wunsch einfarbig.</summary>
    public FrameworkElement Element(BrandSettings brand, double size)
    {
        var source = Load(brand.Icon);
        var color = brand.Color.Length == 0 ? (Color?)null : brand.Color == BrandSettings.Accent ? host.Theme.Accent : ThemeService.Parse(brand.Color, host.Theme.Accent);
        FrameworkElement element;
        if (color is { } tint && source is not null)
        {
            var mask = Paint.Picture(source, Stretch.Uniform);
            RenderOptions.SetBitmapScalingMode(mask, BitmapScalingMode.HighQuality);
            element = new Border { Background = ThemeService.Solid(tint), OpacityMask = mask };
        }
        else
        {
            element = new Image { Source = source, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
        }
        (element.Width, element.Height, element.IsHitTestVisible) = (size, size, false);
        var glow = host.Settings.Current.Theme.Glow;
        if (!brand.Glow || glow <= 0) return element;
        // Der Schein liegt auf einem eigenen Element, sonst würde ihn die Farbmaske mit abschneiden.
        return new Grid { Width = size, Height = size, IsHitTestVisible = false, Children = { element }, Effect = new DropShadowEffect { Color = color ?? host.Theme.Accent, BlurRadius = size * 0.55, ShadowDepth = 0, Opacity = 0.85 * glow } };
    }
}