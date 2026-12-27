using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;
using MediaPlayer = Windows.Media.Playback.MediaPlayer;

namespace VortexUI.AssetGen;

/// <summary>
/// Meldet sich bei Windows als Musikplayer an und spielt eine leise berechnete Tonfolge.
/// Damit lassen sich Musik-, Cover-, Lyrics- und Visualizer-Widget ohne fremden Player prüfen.
/// </summary>
public static class TestPlayer
{
    public static async Task<int> RunAsync(string[] args)
    {
        var seconds = args.Length > 1 ? int.Parse(args[1]) : 60;
        var cover = args.Length > 2 ? Path.GetFullPath(args[2]) : null;
        var title = args.Length > 3 ? args[3] : "Laternen im Regen";
        var artist = args.Length > 4 ? args[4] : "VortexUI Testton";
        var wav = Path.Combine(Path.GetTempPath(), "vortexui-testton.wav");
        File.WriteAllBytes(wav, Tone(seconds));

        using var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media };
        var item = new MediaPlaybackItem(MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(wav)));
        var display = item.GetDisplayProperties();
        display.Type = Windows.Media.MediaPlaybackType.Music;
        (display.MusicProperties.Title, display.MusicProperties.Artist, display.MusicProperties.AlbumTitle) = (title, artist, "Prüfstand");
        if (cover is not null) display.Thumbnail = RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(cover));
        item.ApplyDisplayProperties(display);
        player.Source = item;
        var done = new TaskCompletionSource();
        player.MediaEnded += (_, _) => done.TrySetResult();
        player.MediaFailed += (_, e) => { Console.Error.WriteLine(e.ErrorMessage); done.TrySetResult(); };
        player.PlaybackSession.PlaybackStateChanged += (s, _) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {s.PlaybackState} {s.Position.TotalSeconds:0.00}");
        player.Play();
        await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds + 120)));
        return 0;
    }

    /// <summary>Kurze Zupftöne aus einer pentatonischen Leiter, etwa 30 dB unter Vollaussteuerung.</summary>
    private static byte[] Tone(int seconds)
    {
        const int rate = 44_100;
        double[] scale = [110, 220, 261.63, 293.66, 392, 440, 523.25, 587.33, 784, 1046.5];
        var random = new Random(7);
        var samples = new double[rate * seconds];
        for (var at = 0.0; at < seconds - 1.2; at += 0.24)
        {
            var f = scale[random.Next(scale.Length)];
            var start = (int)(at * rate);
            for (var i = 0; i < rate; i++)
            {
                var t = (double)i / rate;
                samples[start + i] += (Math.Sin(2 * Math.PI * f * t) + 0.5 * Math.Sin(4 * Math.PI * f * t) + 0.25 * Math.Sin(6 * Math.PI * f * t) + (i < 900 ? random.NextDouble() - 0.5 : 0)) * Math.Exp(-t * 5) * 0.016;
            }
        }
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8); writer.Write(36 + samples.Length * 2); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(samples.Length * 2);
        foreach (var s in samples) writer.Write((short)(Math.Clamp(s, -1, 1) * short.MaxValue));
        return stream.ToArray();
    }
}
