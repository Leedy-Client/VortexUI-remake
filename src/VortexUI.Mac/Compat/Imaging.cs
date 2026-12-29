using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace System.Windows
{
    public readonly record struct Int32Rect(int X, int Y, int Width, int Height) { public static Int32Rect Empty => default; }
}

namespace System.Windows.Media
{
    public readonly record struct PixelFormat(string Name, int BitsPerPixel, int Channels) { public IReadOnlyList<int> Masks => new int[Channels]; }

    public static class PixelFormats
    {
        public static readonly PixelFormat Bgr24 = new("Bgr24", 24, 3), Bgr32 = new("Bgr32", 32, 3), Bgra32 = new("Bgra32", 32, 4), Pbgra32 = new("Pbgra32", 32, 4), Indexed8 = new("Indexed8", 8, 1), Indexed4 = new("Indexed4", 4, 1);
    }
}

namespace System.Windows.Media.Imaging
{
    [Flags] public enum BitmapCreateOptions { None = 0, PreservePixelFormat = 1, DelayCreation = 2, IgnoreColorProfile = 4 }
    public enum BitmapCacheOption { Default, OnLoad, None }
    public enum Rotation { Rotate0, Rotate90, Rotate180, Rotate270 }

    /// <summary>
    /// Bilder unter den WPF-Namen, gelesen und umgerechnet von Skia. Im Speicher liegen sie immer als BGRA mit vormultipliziertem Alpha,
    /// <see cref="Format"/> sagt nur, wie der gemeinsame Quelltext die Pixel lesen und schreiben möchte.
    /// </summary>
    public class BitmapSource : IImage
    {
        public Bitmap Inner { get; private protected set; } = null!;
        public PixelFormat Format { get; private protected set; } = PixelFormats.Pbgra32;
        public int PixelWidth => Inner.PixelSize.Width;
        public int PixelHeight => Inner.PixelSize.Height;
        public Size Size => Inner.Size;
        void IImage.Draw(Avalonia.Media.DrawingContext context, Rect source, Rect target) => ((IImage)Inner).Draw(context, source, target);
        public void Freeze() { }

        private protected BitmapSource() { }
        internal BitmapSource(SKBitmap pixels, PixelFormat? format = null) => Take(pixels, format);

        private protected void Take(SKBitmap pixels, PixelFormat? format = null)
        {
            using (pixels)
            {
                Inner = Wrap(pixels.GetPixels(), pixels.Width, pixels.Height, pixels.RowBytes, pixels.AlphaType == SKAlphaType.Opaque);
                Format = format ?? (pixels.AlphaType == SKAlphaType.Opaque ? PixelFormats.Bgr32 : PixelFormats.Bgra32);
            }
        }

        private static Bitmap Wrap(IntPtr data, int width, int height, int stride, bool opaque) =>
            new(Avalonia.Platform.PixelFormat.Bgra8888, opaque ? AlphaFormat.Opaque : AlphaFormat.Premul, data, new PixelSize(width, height), new Vector(96, 96), stride);

        public static unsafe BitmapSource Create(int width, int height, double dpiX, double dpiY, PixelFormat format, object? palette, byte[] pixels, int stride)
        {
            if (format == PixelFormats.Bgra32) pixels = Convert(pixels, (c, a) => (byte)((c * a + 127) / 255));
            fixed (byte* data = pixels) return new BitmapSource { Inner = Wrap((IntPtr)data, width, height, stride, format == PixelFormats.Bgr32), Format = format };
        }

        public void CopyPixels(byte[] target, int stride, int offset) => CopyPixels(new Int32Rect(0, 0, PixelWidth, PixelHeight), target, stride, offset);

        public unsafe void CopyPixels(Int32Rect area, byte[] target, int stride, int offset)
        {
            fixed (byte* data = target) Inner.CopyPixels(new PixelRect(area.X, area.Y, area.Width, area.Height), (IntPtr)(data + offset), target.Length - offset, stride);
            if (Format == PixelFormats.Bgra32 && Inner.AlphaFormat != AlphaFormat.Opaque) Convert(target, (c, a) => a == 0 ? (byte)0 : (byte)Math.Min(255, (c * 255 + a / 2) / a));
        }

        private static byte[] Convert(byte[] pixels, Func<int, int, byte> color)
        {
            for (var i = 0; i + 3 < pixels.Length; i += 4)
                if (pixels[i + 3] is var a and < 255) (pixels[i], pixels[i + 1], pixels[i + 2]) = (color(pixels[i], a), color(pixels[i + 1], a), color(pixels[i + 2], a));
            return pixels;
        }

        internal SKBitmap ToSkia()
        {
            var copy = new SKBitmap(new SKImageInfo(PixelWidth, PixelHeight, SKColorType.Bgra8888, Format.Channels == 3 || Inner.AlphaFormat == AlphaFormat.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul));
            Inner.CopyPixels(new PixelRect(Inner.PixelSize), copy.GetPixels(), copy.ByteCount, copy.RowBytes);
            return copy;
        }

        internal static SKBitmap Draw(SKBitmap source, SKMatrix matrix)
        {
            var area = matrix.MapRect(new SKRect(0, 0, source.Width, source.Height));
            var result = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Round(area.Width)), Math.Max(1, (int)Math.Round(area.Height)), SKColorType.Bgra8888, source.AlphaType));
            using var canvas = new SKCanvas(result);
            // Stark verkleinert wird über Zwischenstufen, sonst flimmern feine Linien.
            using var paint = new SKPaint { FilterQuality = area.Width * area.Height < source.Width * (float)source.Height ? SKFilterQuality.Medium : SKFilterQuality.High, BlendMode = SKBlendMode.Src };
            canvas.SetMatrix(matrix.PostConcat(SKMatrix.CreateTranslation(-area.Left, -area.Top)));
            canvas.DrawBitmap(source, 0, 0, paint);
            return result;
        }

        /// <summary>Kleine, weichgezeichnete Fassung für unscharfe Flächen.</summary>
        internal BitmapSource Soften(int width, float blur)
        {
            using var source = Resize(ToSkia(), width, Math.Max(1, PixelHeight * width / PixelWidth));
            var soft = new SKBitmap(source.Info);
            using var canvas = new SKCanvas(soft);
            using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(blur, blur, SKShaderTileMode.Clamp) };
            canvas.DrawBitmap(source, 0, 0, paint);
            canvas.Flush();
            return new BitmapSource(soft);
        }

        internal static SKBitmap Resize(SKBitmap source, int width, int height)
        {
            if (source.Width == width && source.Height == height) return source;
            using (source) return source.Resize(new SKImageInfo(width, height, SKColorType.Bgra8888, source.AlphaType), width < source.Width ? SKFilterQuality.Medium : SKFilterQuality.High);
        }
    }

    public sealed class BitmapMetadata(ushort orientation) { public object? GetQuery(string query) => query == "System.Photo.Orientation" ? orientation : null; }

    /// <summary>Maße und Ausrichtung sofort, die Pixel erst, wenn sie jemand braucht.</summary>
    public sealed class BitmapFrame : BitmapSource
    {
        private readonly SKSizeI _size;
        public object? Metadata { get; private init; }
        public new int PixelWidth => _size.Width;
        public new int PixelHeight => _size.Height;

        private BitmapFrame(SKSizeI size) => _size = size;
        public static BitmapFrame Create(BitmapSource source) => new(new SKSizeI(source.PixelWidth, source.PixelHeight)) { Inner = source.Inner, Format = source.Format };
        public static BitmapFrame Create(Stream stream, BitmapCreateOptions options, BitmapCacheOption cache)
        {
            using var codec = Codec.Open(stream);
            var origin = codec.EncodedOrigin switch { SKEncodedOrigin.BottomRight => 3, SKEncodedOrigin.RightTop => 6, SKEncodedOrigin.LeftBottom => 8, _ => 1 };
            var frame = new BitmapFrame(codec.Info.Size) { Metadata = new BitmapMetadata((ushort)origin) };
            if (options.HasFlag(BitmapCreateOptions.DelayCreation)) frame.Format = codec.Info.IsOpaque ? PixelFormats.Bgr32 : PixelFormats.Bgra32;
            else frame.Take(Codec.Read(codec, 0, 0));
            return frame;
        }
    }

    public sealed class BitmapDecoder
    {
        public IReadOnlyList<BitmapFrame> Frames { get; private init; } = [];
        /// <summary>Aus einer Symboldatei mit mehreren Größen nimmt Skia von selbst die größte.</summary>
        public static BitmapDecoder Create(Stream stream, BitmapCreateOptions options, BitmapCacheOption cache) => new() { Frames = [BitmapFrame.Create(stream, options, cache)] };
    }

    internal static class Codec
    {
        public static SKCodec Open(Stream stream)
        {
            var data = SKData.Create(stream) ?? throw new IOException("Die Datei ist leer.");
            if (SKCodec.Create(data) is { } codec) return codec;
            // HEIC und TIFF kennt Skia nicht, macOS schon.
            if (VortexUI.Platform.ShellIcons.ToPng(data.ToArray()) is { } png && SKCodec.Create(SKData.CreateCopy(png)) is { } converted) return converted;
            throw new NotSupportedException("Das Bildformat wird nicht unterstützt.");
        }

        /// <param name="width">0 = aus der Höhe berechnen, beides 0 = volle Größe.</param>
        public static SKBitmap Read(SKCodec codec, int width, int height)
        {
            var full = codec.Info.Size;
            if (width == 0) width = height == 0 ? full.Width : Math.Max(1, (int)Math.Round((double)full.Width * height / full.Height));
            if (height == 0) height = Math.Max(1, (int)Math.Round((double)full.Height * width / full.Width));
            // JPEG lässt sich gleich in Achteln verkleinert lesen. Bei Kamerabildern spart das den größten Teil von Zeit und Speicher.
            var wanted = Math.Min(1, Math.Ceiling(8.0 * Math.Max((double)width / full.Width, (double)height / full.Height)) / 8);
            var size = wanted < 1 ? codec.GetScaledDimensions((float)wanted) : full;
            var bitmap = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, codec.Info.IsOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul));
            if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput or SKCodecResult.ErrorInInput)) { bitmap.Dispose(); throw new NotSupportedException("Das Bild ist beschädigt."); }
            return BitmapSource.Resize(bitmap, width, height);
        }
    }

    public sealed class BitmapImage : BitmapSource
    {
        public BitmapCacheOption CacheOption { get; set; }
        public BitmapCreateOptions CreateOptions { get; set; }
        public int DecodePixelWidth { get; set; }
        public int DecodePixelHeight { get; set; }
        public Stream? StreamSource { get; set; }
        public Rotation Rotation { get; set; }
        public void BeginInit() { }

        public void EndInit()
        {
            using var codec = Codec.Open(StreamSource!);
            var pixels = Codec.Read(codec, DecodePixelWidth, DecodePixelHeight);
            if (Rotation != Rotation.Rotate0) using (var upright = pixels) pixels = Draw(upright, SKMatrix.CreateRotationDegrees(90 * (int)Rotation));
            Take(pixels);
        }
    }

    public sealed class TransformedBitmap : BitmapSource
    {
        public TransformedBitmap(BitmapSource source, Transform transform)
        {
            var m = transform.Value;
            using var pixels = source.ToSkia();
            Take(Draw(pixels, new SKMatrix((float)m.M11, (float)m.M21, (float)m.M31, (float)m.M12, (float)m.M22, (float)m.M32, 0, 0, 1)), source.Format);
        }
    }

    public sealed class FormatConvertedBitmap : BitmapSource
    {
        public FormatConvertedBitmap(BitmapSource source, PixelFormat format, object? palette, double threshold)
        {
            (Inner, Format) = (source.Inner, format);
            if (format.Channels == 3 && Inner.AlphaFormat != AlphaFormat.Opaque) Take(ToSkia(), format); // Durchsichtiges wird schwarz.
        }
    }

    public abstract class BitmapEncoder
    {
        public List<BitmapFrame> Frames { get; } = [];
        private protected abstract (SKEncodedImageFormat Format, int Quality) Target { get; }

        public void Save(Stream stream)
        {
            using var pixels = Frames[0].ToSkia();
            using var image = SKImage.FromBitmap(pixels);
            using var data = image.Encode(Target.Format, Target.Quality) ?? throw new InvalidOperationException("Das Bild lässt sich nicht speichern.");
            data.SaveTo(stream);
        }
    }

    public sealed class PngBitmapEncoder : BitmapEncoder { private protected override (SKEncodedImageFormat, int) Target => (SKEncodedImageFormat.Png, 100); }
    public sealed class JpegBitmapEncoder : BitmapEncoder { public int QualityLevel { get; set; } = 75; private protected override (SKEncodedImageFormat, int) Target => (SKEncodedImageFormat.Jpeg, QualityLevel); }
}
