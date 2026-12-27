using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace VortexUI.App;

/// <summary>Eigene Widgets: je Widget eine JSON-Datei, Bilder als bereinigte Kopien im Unterordner.</summary>
public sealed class CustomWidgetStore
{
    private const int MaxPixels = 1920;
    private readonly Dictionary<string, ImageSource?> _images = [];
    private List<CustomWidget>? _all;

    private static string Folder => VortexPaths.CustomWidgets;
    private static string ImageFolder => Path.Combine(Folder, "images");
    private static string FileFor(string id) => Path.Combine(Folder, id + ".json");

    /// <summary>Kennung des geänderten Widgets.</summary>
    public event Action<string>? Changed;

    public IReadOnlyList<CustomWidget> All => _all ??= Load();
    public CustomWidget? Find(string id) => All.FirstOrDefault(w => w.Id == id);

    private static List<CustomWidget> Load()
    {
        var list = new List<CustomWidget>();
        if (!Directory.Exists(Folder)) return list;
        foreach (var file in Directory.EnumerateFiles(Folder, "*.json").Order())
        {
            var widget = JsonStore.Load<CustomWidget>(file);
            widget.Id = Path.GetFileNameWithoutExtension(file);
            widget.Normalize();
            list.Add(widget);
        }
        return [.. list.OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public bool Save(CustomWidget widget)
    {
        widget.Normalize();
        try { JsonStore.Save(FileFor(widget.Id), widget); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Eigenes Widget speichern", ex); return false; }
        _ = All;
        _all!.RemoveAll(w => w.Id == widget.Id);
        _all.Add(widget);
        _all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        Changed?.Invoke(widget.Id);
        return true;
    }

    public CustomWidget? Duplicate(CustomWidget widget)
    {
        var copy = widget.Clone(newId: true);
        copy.Name = widget.Name + " Kopie";
        return Save(copy) ? copy : null;
    }

    public void Delete(string id)
    {
        try
        {
            File.Delete(FileFor(id));
            File.Delete(FileFor(id) + ".bak"); // Sonst käme das Widget beim nächsten Start aus der Sicherung zurück.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Eigenes Widget löschen", ex); return; }
        _all?.RemoveAll(w => w.Id == id);
        RemoveUnusedImages();
        Changed?.Invoke(id);
    }

    /// <summary>Entfernt Bildkopien, die kein Widget mehr benutzt.</summary>
    public void RemoveUnusedImages()
    {
        if (!Directory.Exists(ImageFolder)) return;
        var used = All.SelectMany(w => w.Images).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(ImageFolder))
            if (!used.Contains(Path.GetFileName(file)))
                try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- Bilder

    /// <summary>
    /// Übernimmt ein Bild als neu geschriebene, höchstens 1920 Pixel große Kopie. So wandern weder Dateiname noch
    /// Aufnahmeort oder andere Metadaten in ein exportiertes Widget.
    /// </summary>
    public string? AddImage(string path)
    {
        try { return Write(File.ReadAllBytes(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Bild lesen: " + ex.Message); return null; }
    }

    public string? AddImage(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var memory = new MemoryStream();
        encoder.Save(memory);
        return Write(memory.ToArray());
    }

    private string? Write(byte[] data)
    {
        try
        {
            var frame = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var transform = new TransformGroup();
            var scale = Math.Min(1, (double)MaxPixels / Math.Max(frame.PixelWidth, frame.PixelHeight));
            if (scale < 1) transform.Children.Add(new ScaleTransform(scale, scale));
            if (Orientation(frame) is var angle and > 0) transform.Children.Add(new RotateTransform(angle));
            BitmapSource image = transform.Children.Count > 0 ? new TransformedBitmap(frame, transform) : frame;
            var opaque = image.Format.Masks.Count < 4 && image.Format != PixelFormats.Indexed8 && image.Format != PixelFormats.Indexed4;
            BitmapEncoder encoder = opaque ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, opaque ? PixelFormats.Bgr24 : PixelFormats.Bgra32, null, 0)));
            var name = Guid.NewGuid().ToString("N") + (opaque ? ".jpg" : ".png");
            Directory.CreateDirectory(ImageFolder);
            using var output = File.Create(Path.Combine(ImageFolder, name));
            encoder.Save(output);
            return name;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or COMException or UnauthorizedAccessException or OverflowException or InvalidOperationException)
        {
            Log.Warn("Bild übernehmen: " + ex.Message);
            return null;
        }
    }

    /// <summary>Lädt ein Bild verkleinert und richtig herum gedreht. Kann in jedem Thread laufen.</summary>
    public static ImageSource? LoadOriented(string path, int pixels)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None).Frames[0];
            var (width, height, angle) = (head.PixelWidth, head.PixelHeight, Orientation(head));
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            if (Math.Max(width, height) > pixels) { if (width >= height) image.DecodePixelWidth = pixels; else image.DecodePixelHeight = pixels; }
            image.Rotation = angle switch { 90 => Rotation.Rotate90, 180 => Rotation.Rotate180, 270 => Rotation.Rotate270, _ => Rotation.Rotate0 };
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or COMException or UnauthorizedAccessException or OverflowException or InvalidOperationException)
        {
            Log.Warn("Bild laden: " + ex.Message);
            return null;
        }
    }

    private static double Orientation(BitmapFrame frame)
    {
        try
        {
            return (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") switch { (ushort)3 => 180, (ushort)6 => 90, (ushort)8 => 270, _ => 0 };
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException) { return 0; }
    }

    public ImageSource? GetImage(string name)
    {
        if (name.Length == 0) return null;
        if (_images.TryGetValue(name, out var known)) return known;
        if (_images.Count > 60) _images.Clear();
        var file = Path.Combine(ImageFolder, name);
        return _images[name] = File.Exists(file) ? IconService.LoadFile(file, MaxPixels) : null;
    }

    // ---------------------------------------------------------------- Austausch

    public void Export(CustomWidget widget, string path) => File.WriteAllBytes(path, WidgetPackage.Export(widget, name =>
    {
        var file = Path.Combine(ImageFolder, name);
        return File.Exists(file) ? File.ReadAllBytes(file) : null;
    }));

    /// <summary>Liest eine Austauschdatei, ohne sie schon zu übernehmen. Wirft <see cref="InvalidDataException"/> mit verständlicher Meldung.</summary>
    public static WidgetPackage Read(string path)
    {
        if (new FileInfo(path).Length > WidgetPackage.MaxFile) throw new InvalidDataException("Die Datei ist zu groß.");
        return WidgetPackage.Import(File.ReadAllBytes(path));
    }

    public CustomWidget? Accept(WidgetPackage package)
    {
        var widget = package.Widget!;
        // Bilder werden neu kodiert statt kopiert. Was sich nicht als Bild lesen lässt, fällt weg.
        var names = package.Images.ToDictionary(p => p.Key, p => Write(p.Value) ?? "");
        foreach (var element in widget.Elements) element.Image = names.GetValueOrDefault(element.Image, "");
        widget.BackgroundImage = names.GetValueOrDefault(widget.BackgroundImage, "");
        return Save(widget) ? widget : null;
    }
}
