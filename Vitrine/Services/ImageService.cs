using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vitrine.Services;

internal static class ImageService
{
    internal static BitmapImage? Load(string? path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = decodeWidth;
            image.UriSource = new Uri(path!);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    private const int SmallIcon = 128;
    private static readonly Dictionary<string, (DateTime Changed, BitmapSource Icon)> small = new(StringComparer.OrdinalIgnoreCase);

    // L'icône d'une appli. Les petites sont gardées en mémoire : un groupe s'ouvre sans les relire.
    internal static BitmapSource? ShellIcon(string path, double pixels)
    {
        // La corbeille change de dessin quand elle se remplit.
        if (pixels > SmallIcon || path == DesktopIcons.RecycleBin) return ReadIcon(path);
        var changed = DesktopIcons.IsSpecial(path) ? default : File.GetLastWriteTimeUtc(path);
        if (small.TryGetValue(path, out var known) && known.Changed == changed) return known.Icon;
        if (ReadIcon(path) is not { } icon) return null;
        if (icon.PixelWidth > SmallIcon)
        {
            var scale = (double)SmallIcon / icon.PixelWidth;
            // Une vraie copie réduite : la grande image n'est pas gardée derrière.
            var reduced = new FormatConvertedBitmap(new TransformedBitmap(icon, new ScaleTransform(scale, scale)), PixelFormats.Pbgra32, null, 0);
            var copy = new WriteableBitmap(reduced);
            copy.Freeze();
            icon = copy;
        }
        small[path] = (changed, icon);
        return icon;
    }

    // Grande icône nette d'un programme, raccourci ou fichier, comme dans l'explorateur.
    private static BitmapSource? ReadIcon(string path)
    {
        const int size = 256;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            var guid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref guid, out var factory);
            if (factory.GetImage(new NativeSize { Width = size, Height = size }, 0, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;
            if (GetObject(bitmap, Marshal.SizeOf<DibSection>(), out var dib) == 0) return null;
            var stride = dib.Bitmap.WidthBytes;
            var height = dib.Bitmap.Height;
            var pixels = new byte[stride * height];
            Marshal.Copy(dib.Bitmap.Bits, pixels, 0, pixels.Length);
            if (dib.Header.Height > 0)
            {
                var flipped = new byte[pixels.Length];
                for (var row = 0; row < height; row++)
                    Buffer.BlockCopy(pixels, row * stride, flipped, (height - 1 - row) * stride, stride);
                pixels = flipped;
            }
            Clean(pixels);
            var source = BitmapSource.Create(dib.Bitmap.Width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            source.Freeze();
            return Unframe(source, pixels, stride);
        }
        catch { return null; }
        finally { if (bitmap != IntPtr.Zero) DeleteObject(bitmap); }
    }

    // Certaines icônes gardent de la couleur dans leurs pixels transparents, ce qui dessine des traits parasites.
    private static void Clean(byte[] pixels)
    {
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length && !hasAlpha; i += 4) hasAlpha = pixels[i] != 0;
        if (!hasAlpha) return;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
            for (var c = 0; c < 3; c++)
                if (pixels[i + c] > pixels[i + 3]) pixels[i + c] = pixels[i + 3];
    }

    // Quand un jeu n'a qu'une petite icône, Windows la colle au milieu d'un grand cadre vide : on garde juste le logo.
    private static BitmapSource Unframe(BitmapSource source, byte[] pixels, int stride)
    {
        var (width, height) = (source.PixelWidth, source.PixelHeight);
        var margin = width / 12;
        var (left, top, right, bottom) = (width, height, -1, -1);
        for (var y = margin; y < height - margin; y++)
            for (var x = margin; x < width - margin; x++)
            {
                if (pixels[y * stride + x * 4 + 3] <= 20) continue;
                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            }
        var side = Math.Max(right - left, bottom - top) + 1;
        if (right < 0 || side > width * 0.3) return source;
        var area = new System.Windows.Int32Rect(
            Math.Clamp((left + right + 1 - side) / 2, 0, width - side), Math.Clamp((top + bottom + 1 - side) / 2, 0, height - side), side, side);
        var logo = new CroppedBitmap(source, area);
        logo.Freeze();
        return logo;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DibSection
    {
        public NativeBitmap Bitmap;
        public BitmapInfoHeader Header;
        public uint Field0, Field1, Field2;
        public IntPtr Section;
        public uint Offset;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr handle, int size, out DibSection dib);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
