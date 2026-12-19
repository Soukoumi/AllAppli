using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace Manege.Services;

// Les deux couleurs de la pochette du morceau en cours.
internal static class CoverColors
{
    internal static readonly (Color, Color) Default = (Color.FromRgb(0x8B, 0x7C, 0xFF), Color.FromRgb(0xFF, 0x5F, 0x9E));
    private static GlobalSystemMediaTransportControlsSessionManager? manager;
    private static string last = "";

    // Null si le morceau n'a pas changé.
    internal static async Task<(Color, Color)?> ReadAsync()
    {
        try
        {
            manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (manager.GetCurrentSession() is not { } session) return Changed("") ? Default : null;
            var song = await session.TryGetMediaPropertiesAsync();
            // La pochette arrive parfois après le titre : elle compte comme un changement.
            if (!Changed($"{song.Title}|{song.Artist}|{song.Thumbnail is not null}")) return null;
            if (song.Thumbnail is null) return Default;
            using var stream = await song.Thumbnail.OpenReadAsync();
            using var source = stream.AsStreamForRead();
            var memory = new MemoryStream();
            await source.CopyToAsync(memory);
            memory.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 40;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return Pick(image);
        }
        catch { return null; }
    }

    private static bool Changed(string song)
    {
        if (song == last) return false;
        last = song;
        return true;
    }

    internal static (Color, Color) Pick(BitmapSource image)
    {
        var flat = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = flat.PixelWidth * 4;
        var pixels = new byte[stride * flat.PixelHeight];
        flat.CopyPixels(pixels, stride, 0);
        var weight = new double[24];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var (h, s, v) = ToHsv(pixels[i + 2], pixels[i + 1], pixels[i]);
            weight[(int)(h / 15) % 24] += s * s * v;
        }
        // Pochette presque grise : nos couleurs à nous.
        if (weight.Sum() < pixels.Length / 4 * 0.02) return Default;
        var first = Array.IndexOf(weight, weight.Max());
        var second = Enumerable.Range(0, 24).Where(i => Math.Min(Math.Abs(i - first), 24 - Math.Abs(i - first)) >= 3).MaxBy(i => weight[i]);
        // Une seule couleur dans la pochette : on prend sa voisine.
        if (weight[second] < weight[first] * 0.08) second = (first + 3) % 24;
        return (FromHue(first * 15 + 7.5), FromHue(second * 15 + 7.5));
    }

    private static (double, double, double) ToHsv(byte red, byte green, byte blue)
    {
        double r = red / 255.0, g = green / 255.0, b = blue / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        if (d == 0) return (0, 0, max);
        var h = max == r ? (g - b) / d + 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60 % 360, d / max, max);
    }

    private static Color FromHue(double h)
    {
        const double s = 0.66, v = 0.92;
        byte Channel(double n) { var k = (n + h / 60) % 6; return (byte)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); }
        return Color.FromRgb(Channel(5), Channel(3), Channel(1));
    }
}
