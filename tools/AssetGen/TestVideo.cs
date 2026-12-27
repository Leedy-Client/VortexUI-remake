using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace VortexUI.AssetGen;

/// <summary>Erzeugt ein kurzes H.264-Video aus den mitgelieferten Hintergründen, um Videohintergründe ohne fremdes Material zu testen.</summary>
public static class TestVideo
{
    public static async Task<int> WriteAsync(string target)
    {
        target = Path.GetFullPath(target);
        var folder = Path.Combine(Path.GetTempPath(), "vx-video-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        try
        {
            var composition = new MediaComposition();
            for (var i = 0; i < 48; i++)
            {
                var file = await StorageFile.GetFileFromPathAsync(Frame(folder, i, 48));
                composition.Clips.Add(await MediaClip.CreateFromImageFileAsync(file, TimeSpan.FromMilliseconds(125)));
            }
            var parent = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(target)!);
            var output = await parent.CreateFileAsync(Path.GetFileName(target), CreationCollisionOption.ReplaceExisting);
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            var result = await composition.RenderToFileAsync(output, MediaTrimmingPreference.Precise, profile);
            Console.WriteLine($"{target}: {result}, {new FileInfo(target).Length / 1024} KB");
            return result == Windows.Media.Transcoding.TranscodeFailureReason.None ? 0 : 1;
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Wandernder Lichtkreis auf einem Farbverlauf, der sich im Umlauf einmal durch die Farbtöne dreht.</summary>
    private static string Frame(string folder, int index, int count)
    {
        var angle = 2 * Math.PI * index / count;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            Color Hue(double shift, double level) => Color.FromRgb((byte)(255 * level * (0.5 + 0.5 * Math.Sin(angle + shift))), (byte)(255 * level * (0.35 + 0.35 * Math.Sin(angle + shift + 2.1))), (byte)(255 * level * (0.6 + 0.4 * Math.Sin(angle + shift + 4.2))));
            dc.DrawRectangle(new LinearGradientBrush(Hue(0, 0.35), Hue(1.6, 0.9), 40), null, new Rect(0, 0, 1920, 1080));
            for (var i = 0; i < 6; i++)
            {
                var at = new Point(960 + Math.Cos(angle + i * 1.05) * (300 + i * 90), 540 + Math.Sin(angle + i * 1.05) * (180 + i * 50));
                dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(230, 255, 240, 255), Color.FromArgb(0, 255, 160, 255)), null, at, 70 + i * 22, 70 + i * 22);
            }
            for (var x = 0; x < 24; x++) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(x % 2 == 0 ? 60 : 0), 255, 255, 255)), null, new Rect(x * 80, 900, 80, 60));
        }
        var bitmap = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        var path = Path.Combine(folder, $"{index:000}.png");
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }
}