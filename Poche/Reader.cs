using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Poche;

// Reconnaît ce qui vient d'être copié.
internal static partial class Reader
{
    private const int LongestText = 200_000;
    private const long BiggestImage = 40_000_000;

    internal static Copy? Read(IDataObject data, out byte[]? png)
    {
        png = null;
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            return new Copy { Kind = "fichiers", Files = [.. files], Key = "f" + string.Join('|', files) };
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text && text.Trim().Length > 0)
        {
            if (text.Length > LongestText) return null;
            var bare = text.Trim();
            var kind = ColorShape().IsMatch(bare) ? "couleur" : LinkShape().IsMatch(bare) ? "lien" : "texte";
            return new Copy { Kind = kind, Text = text, Key = "t" + text };
        }
        png = Picture(data);
        return png is null ? null : new Copy { Kind = "image", Key = "i" + Convert.ToHexString(SHA256.HashData(png)) };
    }

    private static byte[]? Picture(IDataObject data)
    {
        // Les navigateurs donnent une image PNG, avec sa vraie transparence.
        if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream stream && stream.Length is > 0 and < BiggestImage) return stream.ToArray();
        if (!data.GetDataPresent(DataFormats.Bitmap) || data.GetData(DataFormats.Bitmap) is not BitmapSource image || (long)image.PixelWidth * image.PixelHeight > BiggestImage) return null;
        // Sinon, Windows annonce souvent une transparence qui n'existe pas : on l'enlève.
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0)));
        var memory = new MemoryStream();
        encoder.Save(memory);
        return memory.ToArray();
    }

    [GeneratedRegex("^#([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$")] private static partial Regex ColorShape();
    [GeneratedRegex(@"^(https?://|www\.)\S+$", RegexOptions.IgnoreCase)] private static partial Regex LinkShape();
}
