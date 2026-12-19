using System.Runtime.InteropServices;
using System.Text;

namespace Commun;

[StructLayout(LayoutKind.Sequential)]
internal struct Zone
{
    public int Left, Top, Right, Bottom;
    internal readonly int Width => Right - Left;
    internal readonly int Height => Bottom - Top;
}

// Les fenêtres des autres applis.
internal static class Fenetres
{
    internal static IntPtr Front => GetForegroundWindow();

    // Celles d'Alt+Tab, la plus récente en premier.
    internal static List<IntPtr> Open()
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
            var style = GetWindowLongPtr(hwnd, -20).ToInt64();
            var appWindow = (style & 0x40000) != 0;
            if ((style & 0x80) != 0 || !appWindow && ((style & 0x08000000) != 0 || GetWindow(hwnd, 4) != IntPtr.Zero)) return true;
            if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            if (ClassOf(hwnd) is "Progman" or "WorkerW") return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != Environment.ProcessId) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // Les applis du Store sont dans une fenêtre tenue par un autre programme : on cherche la vraie à l'intérieur.
    internal static uint PidOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (ClassOf(hwnd) == "ApplicationFrameWindow")
        {
            var host = pid;
            EnumChildWindows(hwnd, (child, _) =>
            {
                GetWindowThreadProcessId(child, out var other);
                if (other == host) return true;
                pid = other;
                return false;
            }, IntPtr.Zero);
        }
        return pid;
    }

    internal static string? ExeOf(IntPtr hwnd)
    {
        var process = OpenProcess(0x1000, false, PidOf(hwnd));
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    internal static string TitleOf(IntPtr hwnd)
    {
        var text = new StringBuilder(256);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }

    internal static string ClassOf(IntPtr hwnd)
    {
        var text = new StringBuilder(128);
        GetClassName(hwnd, text, text.Capacity);
        return text.ToString();
    }

    internal static bool Exists(IntPtr hwnd) => IsWindow(hwnd) && IsWindowVisible(hwnd);
    internal static bool Minimized(IntPtr hwnd) => IsIconic(hwnd);
    internal static void Close(IntPtr hwnd) => PostMessage(hwnd, 0x0010, 0, 0);

    internal static void Show(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, 9);
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return;
        // Windows refuse parfois de donner la main : un mouvement de souris nul, envoyé par nous, lève ce refus.
        mouse_event(1, 0, 0, 0, 0);
        SetForegroundWindow(hwnd);
    }

    // Un jeu ou une vidéo en plein écran : la fenêtre couvre tout l'écran et n'a pas de barre de titre.
    internal static bool FullScreen()
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero || ClassOf(front) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow" or "ForegroundStaging") return false;
        GetWindowThreadProcessId(front, out var pid);
        if (pid == Environment.ProcessId || (GetWindowLongPtr(front, -16).ToInt64() & 0xC00000) == 0xC00000) return false;
        if (!GetWindowRect(front, out var r)) return false;
        var screen = ScreenOf((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2).Full;
        return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
    }

    // L'appli de devant, par le nom de son programme. Sert à la liste « pas dans cette appli ».
    internal static string? FrontApp()
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero || ClassOf(front) is "Progman" or "WorkerW" or "Shell_TrayWnd") return null;
        GetWindowThreadProcessId(front, out var pid);
        return pid == Environment.ProcessId ? null : Path.GetFileNameWithoutExtension(ExeOf(front));
    }

    internal static (Zone Full, Zone Work) ScreenOf(int x, int y)
    {
        var info = new MonitorInfo { Size = 40 };
        GetMonitorInfo(MonitorFromPoint(new Point32 { X = x, Y = y }, 2), ref info);
        return (info.Full, info.Work);
    }

    internal static (int X, int Y) Cursor() { GetCursorPos(out var p); return (p.X, p.Y); }

    // Cliquer dessus ne prend pas la main à la fenêtre ouverte, et elle n'apparaît pas dans Alt+Tab.
    internal static void MakeQuiet(IntPtr hwnd) => SetWindowLongPtr(hwnd, -20, new IntPtr(GetWindowLongPtr(hwnd, -20).ToInt64() | 0x80 | 0x08000000));
    internal static void Place(IntPtr hwnd, int x, int y, int w, int h) => SetWindowPos(hwnd, new IntPtr(-1), x, y, w, h, 0x10);
    internal static void KeepOnTop(IntPtr hwnd) => SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x13);

    internal static void PressPaste()
    {
        keybd_event(0x11, 0, 0, 0);
        keybd_event(0x56, 0, 0, 0);
        keybd_event(0x56, 0, 2, 0);
        keybd_event(0x11, 0, 2, 0);
    }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct Point32 { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Zone Full, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point32 point);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Zone rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point32 point, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
}
