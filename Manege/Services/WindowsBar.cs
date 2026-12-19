using System.Runtime.InteropServices;

namespace Manege.Services;

// La barre de Windows : la faire se cacher toute seule, garder sa place pour Manège, et tout remettre en partant.
internal static class WindowsBar
{
    private const uint New = 0, Remove = 1, QueryPos = 2, SetPos = 3, GetState = 4, SetState = 10;
    private const int AutoHide = 1, AlwaysOnTop = 2, BottomEdge = 3;

    internal static bool IsAutoHidden
    {
        get { var data = Data(IntPtr.Zero); return ((int)SHAppBarMessage(GetState, ref data) & AutoHide) != 0; }
    }

    // Hauteur de la barre de Windows, en vrais pixels.
    internal static int Height
    {
        get { GetWindowRect(FindWindow("Shell_TrayWnd", null), out var r); return r.Bottom - r.Top; }
    }

    internal static void SetAutoHide(bool on)
    {
        if (Config.Capture) return;
        var data = Data(FindWindow("Shell_TrayWnd", null));
        data.Param = on ? AutoHide : AlwaysOnTop;
        SHAppBarMessage(SetState, ref data);
    }

    // Garde exactement la place que prenait la barre de Windows : la zone de travail,
    // et donc les icônes du bureau, finissent là où elles étaient.
    internal static void Reserve(IntPtr window, int screenWidth, int screenHeight, int height)
    {
        if (Config.Capture) return;
        var data = Data(window);
        SHAppBarMessage(New, ref data);
        data.Edge = BottomEdge;
        data.Rect = new Rect32 { Left = 0, Top = screenHeight - height, Right = screenWidth, Bottom = screenHeight };
        SHAppBarMessage(QueryPos, ref data);
        data.Rect.Top = data.Rect.Bottom - height;
        SHAppBarMessage(SetPos, ref data);
    }

    internal static void Release(IntPtr window)
    {
        if (Config.Capture) return;
        var data = Data(window);
        SHAppBarMessage(Remove, ref data);
    }

    private static AppBarData Data(IntPtr window) => new() { Size = Marshal.SizeOf<AppBarData>(), Window = window };

    internal const byte B = 0x42, A = 0x41, N = 0x4E;

    // Les raccourcis de Windows : menu Démarrer (seule), icônes près de l'heure (B), Wi-Fi et volume (A), notifications (N).
    internal static void WindowsKey(byte? key = null)
    {
        if (Config.Capture) return;
        keybd_event(0x5B, 0, 1, 0);
        if (key is { } k) { keybd_event(k, 0, 0, 0); keybd_event(k, 0, 2, 0); }
        keybd_event(0x5B, 0, 3, 0);
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct AppBarData { public int Size; public IntPtr Window; public uint Message; public uint Edge; public Rect32 Rect; public nint Param; }
    [DllImport("shell32.dll")] private static extern nint SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
}
