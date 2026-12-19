using System.Runtime.InteropServices;

namespace Barillet;

// L'image en direct d'une fenêtre, dessinée par Windows. Coupée en bandes pour suivre l'arrondi du rouleau.
internal sealed class Vignette(IntPtr drum, int bands)
{
    private readonly IntPtr[] ids = new IntPtr[bands];
    private IntPtr source;
    private int width, height;

    // Faux si Windows n'a pas d'image de cette fenêtre (souvent : elle est réduite).
    internal bool Ready => width > 40 && height > 60;

    internal void Take(IntPtr hwnd)
    {
        if (hwnd == source) return;
        Free();
        source = hwnd;
        if (hwnd == IntPtr.Zero) return;
        for (var i = 0; i < ids.Length; i++)
            if (DwmRegisterThumbnail(drum, hwnd, out ids[i]) != 0) { Free(); source = hwnd; return; }
        if (DwmQueryThumbnailSourceSize(ids[0], out var size) == 0) (width, height) = (size.X, size.Y);
    }

    // La fenêtre remplit toute la largeur ; ce qui dépasse en bas n'est pas montré.
    internal void Band(int i, double from, double to, double ratio, Zone target, double light)
    {
        if (ids[i] == IntPtr.Zero) return;
        var tall = Math.Min(height, width / ratio);
        var wide = Math.Min(width, height * ratio);
        var side = (width - wide) / 2;
        var p = new Properties
        {
            Flags = 0xF, Target = target, Opacity = (byte)Math.Clamp(light * 255, 0, 255), Visible = target.Height > 0 && target.Width > 0 ? 1 : 0,
            Source = new Zone { Left = (int)side, Right = (int)(side + wide), Top = (int)Math.Round(tall * from), Bottom = Math.Max((int)Math.Round(tall * from) + 1, (int)Math.Round(tall * to)) }
        };
        DwmUpdateThumbnailProperties(ids[i], ref p);
    }

    internal void Hide(int i)
    {
        if (ids[i] == IntPtr.Zero) return;
        var p = new Properties { Flags = 8, Visible = 0 };
        DwmUpdateThumbnailProperties(ids[i], ref p);
    }

    internal void Free()
    {
        for (var i = 0; i < ids.Length; i++)
        {
            if (ids[i] != IntPtr.Zero) DwmUnregisterThumbnail(ids[i]);
            ids[i] = IntPtr.Zero;
        }
        (source, width, height) = (IntPtr.Zero, 0, 0);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Size32 { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Properties { public int Flags; public Zone Target, Source; public byte Opacity; public int Visible, ClientOnly; }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr target, IntPtr source, out IntPtr id);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr id);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr id, out Size32 size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr id, ref Properties properties);
}
