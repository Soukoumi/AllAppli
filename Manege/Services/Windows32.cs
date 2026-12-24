using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Manege.Services;

// Les fenêtres ouvertes, et l'appli à laquelle chacune appartient.
internal static class Windows32
{
    internal sealed record Owner(string Exe, string? AppId);
    private static readonly Dictionary<(IntPtr, uint), Owner?> owners = [];

    internal static List<IntPtr> TaskWindows()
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

    internal static Owner? OwnerOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        // Les applis du Store sont dans une fenêtre tenue par un autre programme : on cherche la vraie à l'intérieur.
        if (ClassOf(hwnd) == "ApplicationFrameWindow")
        {
            var inner = pid;
            EnumChildWindows(hwnd, (child, _) =>
            {
                GetWindowThreadProcessId(child, out var other);
                if (other == pid) return true;
                inner = other;
                return false;
            }, IntPtr.Zero);
            if (inner == pid) return null;
            pid = inner;
        }
        if (owners.TryGetValue((hwnd, pid), out var known)) return known;
        if (owners.Count > 300) owners.Clear();
        return owners[(hwnd, pid)] = Read(pid);
    }

    private static Owner? Read(uint pid)
    {
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            if (!QueryFullProcessImageName(process, 0, path, ref length)) return null;
            var id = new StringBuilder(512);
            var size = id.Capacity;
            return new Owner(path.ToString(), GetApplicationUserModelId(process, ref size, id) == 0 ? id.ToString() : null);
        }
        finally { CloseHandle(process); }
    }

    internal static Owner? OwnerOf(uint pid) => Read(pid);

    internal static string? PathOf(uint pid) => Read(pid)?.Exe;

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

    internal static IntPtr Foreground => GetForegroundWindow();

    internal static void Show(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, 9);
        SetForegroundWindow(hwnd);
    }

    // Windows refuse parfois de donner la main à un programme : un mouvement de souris nul, envoyé par nous, lève ce refus.
    internal static void TakeFocus(IntPtr hwnd)
    {
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return;
        mouse_event(1, 0, 0, 0, 0);
        SetForegroundWindow(hwnd);
    }

    internal static void Minimize(IntPtr hwnd) => ShowWindowAsync(hwnd, 6);
    internal static void Close(IntPtr hwnd) => PostMessage(hwnd, 0x0010, 0, 0);

    // La fenêtre de devant, sans son ombre, en vrais pixels. Null pour le bureau, les menus de Windows et Manège.
    internal static (WindowsBar.Rect32 Area, bool Maximized)? Front()
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero || IsIconic(front) || !IsWindowVisible(front)) return null;
        GetWindowThreadProcessId(front, out var pid);
        if (pid == Environment.ProcessId || IsShell(ClassOf(front))) return null;
        return DwmGetWindowAttribute(front, 9, out WindowsBar.Rect32 rect, 16) == 0 ? (rect, IsZoomed(front)) : null;
    }

    private static bool IsShell(string name) => name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow"
        or "XamlExplorerHostIslandWindow" or "TopLevelWindowForOverflowXamlIsland" or "ControlCenterWindow" or "ForegroundStaging";

    internal static (int X, int Y) Cursor() { GetCursorPos(out var p); return (p.X, p.Y); }

    // Cliquer sur la barre ne prend pas la main à la fenêtre ouverte, et la barre n'apparaît pas dans Alt+Tab.
    internal static void MakeBar(IntPtr hwnd) => SetWindowLongPtr(hwnd, -20, new IntPtr(GetWindowLongPtr(hwnd, -20).ToInt64() | 0x80 | 0x08000000));
    internal static void KeepOnTop(IntPtr hwnd) => SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x13);

    // Au moment où Windows range une fenêtre devant les autres (WM_WINDOWPOSCHANGING) : pas plus haut que celle-ci.
    internal static void StayUnder(IntPtr position, IntPtr above)
    {
        if ((Marshal.ReadInt32(position, 2 * IntPtr.Size + 16) & 4) == 0) Marshal.WriteIntPtr(position, IntPtr.Size, above);
    }

    internal static bool Launch(string target)
    {
        if (Config.Capture) return false;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); return true; }
        catch { return false; }
    }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct Point32 { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point32 point);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out WindowsBar.Rect32 value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);
}
