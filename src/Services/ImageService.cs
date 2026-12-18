using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AllAppli.Services;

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

    // Grande icône nette d'un programme, raccourci ou fichier, comme dans l'explorateur.
    internal static BitmapSource? ShellIcon(string path, int size)
    {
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
            var source = BitmapSource.Create(dib.Bitmap.Width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            source.Freeze();
            return source;
        }
        catch { return null; }
        finally { if (bitmap != IntPtr.Zero) DeleteObject(bitmap); }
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
