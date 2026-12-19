using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Manege.Services;

// La matière de la barre et des panneaux : le fond d'écran de la personne, très flou et assombri.
internal static class Matter
{
    private const int Wide = 160, Tall = 90;
    private static readonly string Wallpaper = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
    private static Color? chosen;
    private static DateTime seen = DateTime.MaxValue;

    internal static BitmapSource Image { get; private set; } = Make(null);

    // Vrai si le fond d'écran a changé.
    internal static bool Refresh()
    {
        if (chosen is not null) return false;
        try
        {
            var time = File.GetLastWriteTimeUtc(Wallpaper);
            if (time == seen) return false;
            seen = time;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = Wide;
            image.UriSource = new Uri(Wallpaper);
            image.EndInit();
            Image = Make(image);
        }
        catch { Image = Make(null); }
        return true;
    }

    // La couleur choisie pour la barre teinte aussi les panneaux, en sombre.
    internal static void Choose(Color? color)
    {
        if (color == chosen) return;
        chosen = color;
        seen = DateTime.MaxValue;
        if (color is not { } c) { Refresh(); return; }
        Image = Make(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new[] { c.B, c.G, c.R, (byte)255 }, 4));
    }

    internal static BitmapSource Make(BitmapSource? source)
    {
        var pixels = new double[3][];
        for (var c = 0; c < 3; c++) { pixels[c] = new double[Wide * Tall]; Array.Fill(pixels[c], new[] { 62.0, 50, 56 }[c]); }
        if (source is not null)
        {
            var flat = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var (w, h) = (flat.PixelWidth, flat.PixelHeight);
            var raw = new byte[w * h * 4];
            flat.CopyPixels(raw, w * 4, 0);
            for (var y = 0; y < Tall; y++)
                for (var x = 0; x < Wide; x++)
                    for (var c = 0; c < 3; c++) pixels[c][y * Wide + x] = raw[(y * h / Tall * w + x * w / Wide) * 4 + c];
        }
        for (var c = 0; c < 3; c++)
            for (var pass = 0; pass < 3; pass++) pixels[c] = Blur(Blur(pixels[c], 1, Wide, Tall), Wide, Tall, Wide);

        var result = new byte[Wide * Tall * 4];
        for (var i = 0; i < Wide * Tall; i++)
        {
            var light = 0.114 * pixels[0][i] + 0.587 * pixels[1][i] + 0.299 * pixels[2][i];
            // Assez sombre pour lire du blanc dessus, même avec un fond d'écran tout blanc, mais jamais noir.
            var goal = 22 + 26 * light / 255;
            for (var c = 0; c < 3; c++)
                result[i * 4 + c] = (byte)Math.Clamp(goal + (pixels[c][i] - light) * 1.25 * goal / Math.Max(light, 40), 8, 120);
            result[i * 4 + 3] = 255;
        }
        var made = BitmapSource.Create(Wide, Tall, 96, 96, PixelFormats.Pbgra32, null, result, Wide * 4);
        made.Freeze();
        return made;
    }

    private static double[] Blur(double[] from, int step, int length, int lines)
    {
        const int radius = 9;
        var to = new double[from.Length];
        var next = step == 1 ? length : 1;
        for (var line = 0; line < lines; line++)
        {
            var start = line * next;
            double sum = 0;
            for (var k = -radius; k <= radius; k++) sum += from[start + Math.Clamp(k, 0, length - 1) * step];
            for (var i = 0; i < length; i++)
            {
                to[start + i * step] = sum / (2 * radius + 1);
                sum += from[start + Math.Min(i + radius + 1, length - 1) * step] - from[start + Math.Max(i - radius, 0) * step];
            }
        }
        return to;
    }

    // Le morceau qui se trouve derrière un endroit de l'écran (en fractions de l'écran).
    internal static Brush At(Rect place)
    {
        var brush = new ImageBrush(Image) { Viewbox = place, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.Linear);
        brush.Freeze();
        return brush;
    }

    // La barre entière, dessinée une fois pour toutes plutôt qu'à chaque image.
    internal static BitmapSource Strip(int width, int height, double share)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(At(new Rect(0, 1 - share, 1, share)), null, new Rect(0, 0, width, height));
        var strip = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        strip.Render(visual);
        strip.Freeze();
        return strip;
    }
}
