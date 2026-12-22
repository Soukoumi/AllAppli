using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Vitrine.Services;

// Place les widgets sur le bureau :
// - derrière les icônes (dans la couche du fond d'écran), comme un fond d'écran vivant ;
// - ou au-dessus des icônes, mais toujours sous les fenêtres.
// Pendant un « coup d'œil » (Ctrl+Alt+W), ils passent devant tout pour qu'on puisse les toucher.
internal static class DesktopPin
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const int GwlpHwndParent = -8;
    private const long WsChild = 0x40000000;
    private const long WsPopup = 0x80000000;
    private const long WsExToolWindow = 0x80;
    private const long WsExAppWindow = 0x40000;
    private const long WsExNoActivate = 0x08000000;
    private const int WmWindowPosChanging = 0x0046;
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010, SwpFrameChanged = 0x0020;
    private static readonly IntPtr HwndBottom = new(1);
    private static readonly IntPtr HwndTopMost = new(-1);
    private static readonly IntPtr HwndNoTopMost = new(-2);

    internal static bool Peeking { get; set; }
    internal static bool BehindIcons { get; set; } = true;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X, Y, Cx, Cy;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    // noActivate : cliquer le widget ne l'active pas, donc Windows ne remet pas les autres fenêtres par-dessus.
    internal static void Pin(Window window, bool noActivate)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        style = (style | WsExToolWindow) & ~WsExAppWindow;
        if (noActivate) style |= WsExNoActivate;
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style));
        HwndSource.FromHwnd(handle)?.AddHook(Hook);
    }

    internal static void HideFromAltTab(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr((style | WsExToolWindow) & ~WsExAppWindow));
    }

    // Fenêtre qui laisse passer les clics (le quadrillage), juste au-dessus du bureau.
    internal static void ClickThrough(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style | WsExToolWindow | WsExNoActivate | 0x20));
        var desktop = FindWindow("Progman", null);
        if (desktop != IntPtr.Zero) SetWindowLongPtr(handle, GwlpHwndParent, desktop);
    }

    // Toujours devant les icônes, même quand les widgets sont derrière.
    internal static void PlaceAbove(Window window, double x, double y)
    {
        var behind = BehindIcons;
        BehindIcons = false;
        Place(window, x, y);
        BehindIcons = behind;
    }

    // x et y sont en coordonnées WPF (pixels indépendants) sur l'écran.
    internal static void Place(Window window, double x, double y)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var dpi = VisualTreeHelper.GetDpi(window);
        var point = new NativePoint { X = (int)Math.Round(x * dpi.DpiScaleX), Y = (int)Math.Round(y * dpi.DpiScaleY) };
        var layer = BehindIcons && !Peeking ? IconLayer() : IntPtr.Zero;
        var style = GetWindowLongPtr(handle, GwlStyle).ToInt64();
        if (layer != IntPtr.Zero)
        {
            SetWindowLongPtr(handle, GwlStyle, new IntPtr((style | WsChild) & ~WsPopup));
            if (GetParent(handle) != layer) SetParent(handle, layer);
            ScreenToClient(layer, ref point);
            // Tout en bas parmi les enfants : sous la couche des icônes.
            SetWindowPos(handle, HwndBottom, point.X, point.Y, 0, 0, SwpNoSize | SwpNoActivate | SwpFrameChanged);
            return;
        }
        if ((style & WsChild) != 0)
        {
            SetParent(handle, IntPtr.Zero);
            SetWindowLongPtr(handle, GwlStyle, new IntPtr((style & ~WsChild) | WsPopup));
        }
        SetWindowLongPtr(handle, GwlpHwndParent, Peeking ? IntPtr.Zero : FindWindow("Progman", null));
        SetWindowPos(handle, Peeking ? HwndTopMost : HwndNoTopMost, point.X, point.Y, 0, 0, SwpNoSize | SwpNoActivate | SwpFrameChanged);
        if (!Peeking) SetWindowPos(handle, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    // La couche du fond d'écran, juste derrière les icônes du bureau.
    private static IntPtr IconLayer()
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return IntPtr.Zero;
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out _);
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out _);
        // Windows 11 récent : les icônes sont dans Progman. Le fond est soit une WorkerW dans Progman,
        // soit Progman lui-même : on se glisse alors dans Progman, sous la couche des icônes.
        if (FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
        {
            var inside = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            return inside != IntPtr.Zero && IsWindowVisible(inside) ? inside : progman;
        }
        // Windows 10 et 11 plus anciens : le fond est la WorkerW visible qui suit celle des icônes.
        var found = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
            var next = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            if (next != IntPtr.Zero && IsWindowVisible(next)) found = next;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr lifted;

    // Pendant un déplacement, les autres widgets passent dessous et celui-ci garde son rang.
    internal static void Lift(Window window, IEnumerable<Window> others)
    {
        lifted = new WindowInteropHelper(window).Handle;
        if (Peeking)
        {
            SetWindowPos(lifted, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            return;
        }
        foreach (var other in others)
            SetWindowPos(new WindowInteropHelper(other).Handle, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    internal static void Drop() => lifted = IntPtr.Zero;

    private static IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmWindowPosChanging || Peeking) return IntPtr.Zero;
        if ((GetWindowLongPtr(hwnd, GwlStyle).ToInt64() & WsChild) != 0) return IntPtr.Zero;
        var position = Marshal.PtrToStructure<WindowPos>(lParam);
        if (hwnd == lifted) position.Flags |= SwpNoZOrder;
        else
        {
            position.HwndInsertAfter = HwndBottom;
            position.Flags &= ~SwpNoZOrder;
        }
        Marshal.StructureToPtr(position, lParam, false);
        return IntPtr.Zero;
    }

    // Un widget n'a pas le clavier : WPF ne voit donc pas toujours la touche Ctrl.
    internal static bool CtrlDown => (GetAsyncKeyState(0x11) & 0x8000) != 0;

    // Vrai si d'autres fenêtres cachent le widget. On regarde cinq points : le bureau ou un widget à un seul suffit pour dire non.
    internal static bool Covered(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (Peeking || !GetWindowRect(handle, out var r)) return false;
        var (w, h) = (r.Right - r.Left, r.Bottom - r.Top);
        foreach (var (x, y) in new[] { (0.5, 0.5), (0.15, 0.2), (0.85, 0.2), (0.15, 0.8), (0.85, 0.8) })
        {
            var top = GetAncestor(WindowFromPoint(new NativePoint { X = r.Left + (int)(w * x), Y = r.Top + (int)(h * y) }), 2);
            if (top == IntPtr.Zero) return false;
            GetWindowThreadProcessId(top, out var owner);
            if (owner == (uint)Environment.ProcessId || top == FindWindow("Progman", null) || FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return false;
        }
        return true;
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    // Vrai si on vient de cliquer sur une fenêtre qui n’est pas à Vitrine.
    internal static bool ClickedElsewhere()
    {
        if ((GetAsyncKeyState(0x01) & 0x8000) == 0 && (GetAsyncKeyState(0x02) & 0x8000) == 0) return false;
        if (!GetCursorPos(out var point)) return false;
        var target = GetAncestor(WindowFromPoint(point), 2);
        if (target == IntPtr.Zero) return false;
        GetWindowThreadProcessId(target, out var processId);
        return processId != (uint)Environment.ProcessId;
    }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? windowName);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hwnd, ref NativePoint point);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
