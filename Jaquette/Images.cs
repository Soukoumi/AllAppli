using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jaquette;

// Les deux images d'un jeu : la pochette, et la grande image de sa bande.
internal static class Images
{
    internal static BitmapSource? Read(string? file, int most)
    {
        if (file is null || !File.Exists(file)) return null;
        try
        {
            // Lu d'un coup : le fichier reste libre, et l'image n'est jamais plus grande que nécessaire.
            var bytes = File.ReadAllBytes(file);
            var size = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var image = new BitmapImage();
            image.BeginInit();
            (image.CacheOption, image.CreateOptions, image.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, new MemoryStream(bytes));
            if (size.PixelWidth > most) image.DecodePixelWidth = most;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    // Sans image, on en fait une simple : le logo du jeu sur sa couleur.
    internal static (BitmapSource Cover, BitmapSource Hero) Make(string? icon)
    {
        var logo = icon is null ? null : ImageService.ShellIcon(icon, 256);
        var tone = new SolidColorBrush(Tone(logo));
        tone.Freeze();
        return (Draw(600, 900, 260), Draw(1920, 620, 0));

        BitmapSource Draw(int w, int h, double side)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(tone, null, new Rect(0, 0, w, h));
                if (logo is not null && side > 0) dc.DrawImage(logo, new Rect((w - side) / 2, (h - side) / 2, side, side));
            }
            var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            return image;
        }
    }

    // La pochette découpée dans la grande image, ou l'inverse.
    internal static BitmapSource Cut(BitmapSource image, double shape, double focus)
    {
        var (w, h) = (image.PixelWidth, image.PixelHeight);
        var (wide, high) = (double)w / h > shape ? ((int)(h * shape), h) : (w, (int)(w / shape));
        var part = new CroppedBitmap(image, new Int32Rect((int)Math.Clamp(w * focus - wide / 2.0, 0, w - wide), (h - high) / 3, Math.Max(1, wide), Math.Max(1, high)));
        part.Freeze();
        return part;
    }

    // La couleur la plus présente du logo, assez sombre pour qu'il se détache.
    private static Color Tone(BitmapSource? logo)
    {
        if (logo is null) return Color.FromRgb(0x2B, 0x2B, 0x2B);
        var small = new FormatConvertedBitmap(new TransformedBitmap(logo, new ScaleTransform(32.0 / logo.PixelWidth, 32.0 / logo.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(pixels, small.PixelWidth * 4, 0);
        var (sum, r, g, b) = (0.0, 0.0, 0.0, 0.0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var (high, low) = (Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])), Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2])));
            var weight = pixels[i + 3] < 128 ? 0 : 1 + (high - low);
            (sum, b, g, r) = (sum + weight, b + pixels[i] * weight, g + pixels[i + 1] * weight, r + pixels[i + 2] * weight);
        }
        if (sum == 0) return Color.FromRgb(0x2B, 0x2B, 0x2B);
        return Color.FromRgb((byte)(r / sum * 0.45), (byte)(g / sum * 0.45), (byte)(b / sum * 0.45));
    }
}
