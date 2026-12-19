using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Benne;

// Ce qu'on voit d'un objet : un tirage photo, une icône, une feuille ou une balle.
internal static class Images
{
    internal static readonly Typeface Plain = new("Segoe UI"), Strong = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Paper = Frozen("#F3F1EA"), Line = Frozen("#BBBBBB"), Ink = Frozen("#1A1A1A");
    internal static Brush Frozen(string tone) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(tone)); b.Freeze(); return b; }

    // L'image d'un fichier, jamais plus grande que nécessaire. Le fichier reste libre.
    internal static BitmapSource? Photo(string file, int most)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var (wide, high) = (frame.PixelWidth, frame.PixelHeight);
            // Une photo de téléphone peut être enregistrée couchée.
            var turn = 0;
            try { if (frame.Metadata is BitmapMetadata m && m.GetQuery("/app1/ifd/{ushort=274}") is ushort o) turn = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }; } catch { }
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            (image.CacheOption, image.CreateOptions, image.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, stream);
            if (Math.Max(wide, high) > most) { if (wide >= high) image.DecodePixelWidth = most; else image.DecodePixelHeight = most; }
            image.EndInit();
            image.Freeze();
            if (turn == 0) return image;
            var turned = new TransformedBitmap(image, new RotateTransform(turn));
            turned.Freeze();
            return turned;
        }
        catch { return null; }
    }

    // En gris, pour les applis qui dorment.
    internal static BitmapSource Gray(BitmapSource image)
    {
        var source = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        var (w, h) = (source.PixelWidth, source.PixelHeight);
        var pixels = new byte[w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var g = (pixels[i] * 29 + pixels[i + 1] * 150 + pixels[i + 2] * 77) >> 8;
            (pixels[i], pixels[i + 1], pixels[i + 2]) = ((byte)g, (byte)g, (byte)g);
        }
        var gray = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        gray.Freeze();
        return gray;
    }

    internal static FormattedText Text(string text, double size, Brush brush, bool strong = false, double most = 0) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, strong ? Strong : Plain, size, brush, 1.25)
    { MaxTextWidth = most, MaxLineCount = most > 0 ? 1 : int.MaxValue, Trimming = TextTrimming.CharacterEllipsis };

    internal static void DrawPhoto(DrawingContext dc, BitmapSource image, double w, double h, bool video)
    {
        var edge = Math.Min(5, w * 0.03);
        dc.DrawRectangle(Brushes.White, null, new Rect(-w / 2, -h / 2, w, h));
        // L'image remplit le tirage sans se déformer.
        var inside = new Rect(-w / 2 + edge, -h / 2 + edge, w - 2 * edge, h - 2 * edge);
        var scale = Math.Max(inside.Width / image.PixelWidth, inside.Height / image.PixelHeight);
        var (iw, ih) = (image.PixelWidth * scale, image.PixelHeight * scale);
        dc.PushClip(new RectangleGeometry(inside));
        dc.DrawImage(image, new Rect(-iw / 2, -ih / 2, iw, ih));
        dc.Pop();
        if (!video) return;
        var s = h * 0.13;
        var play = new StreamGeometry();
        using (var g = play.Open()) { g.BeginFigure(new(-s * 0.7, -s), true, true); g.LineTo(new(s, 0), true, false); g.LineTo(new(-s * 0.7, s), true, false); }
        play.Freeze();
        dc.DrawGeometry(Brushes.White, null, play);
    }

    internal static void DrawSheet(DrawingContext dc, string kind, double w, double h)
    {
        dc.DrawRectangle(Paper, null, new Rect(-w / 2, -h / 2, w, h));
        dc.DrawText(Text(kind, h * 0.16, Ink, true, w * 0.82), new Point(-w * 0.41, -h * 0.44));
        for (var y = -h * 0.12; y < h * 0.4; y += h * 0.1) dc.DrawRectangle(Line, null, new Rect(-w * 0.4, y, w * 0.8, Math.Max(1, h * 0.016)));
    }

    internal static void DrawBall(DrawingContext dc, double r, string tone, BitmapSource? icon, string name, string size)
    {
        var c = (Color)ColorConverter.ConvertFromString(tone);
        var ink = c.R * 0.3 + c.G * 0.6 + c.B * 0.1 > 130 ? Brushes.Black : Brushes.White;
        dc.DrawEllipse(Frozen(tone), null, new Point(), r, r);
        if (icon is not null && r < 52) { dc.DrawImage(icon, new Rect(-r * 0.55, -r * 0.55, r * 1.1, r * 1.1)); return; }
        var font = Math.Max(13, r * 0.19);
        var (first, second) = (Text(name, font, ink, true), Text(size, font, ink, true));
        // Trop petite pour son nom : il s'affiche en passant la souris.
        var named = first.Width < r * 1.75;
        var y = -((icon is null ? 0 : r * 0.8) + (named ? first.Height : 0) + second.Height) / 2;
        if (icon is not null) { dc.DrawImage(icon, new Rect(-r * 0.36, y, r * 0.72, r * 0.72)); y += r * 0.8; }
        if (named) { dc.DrawText(first, new Point(-first.Width / 2, y)); y += first.Height * 0.92; }
        dc.DrawText(second, new Point(-second.Width / 2, y));
    }
}
