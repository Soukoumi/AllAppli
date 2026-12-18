using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AllAppli.Services;

// Colle une fenêtre au bureau : pas dans la barre des tâches ni Alt+Tab,
// toujours sous les autres fenêtres, et toujours visible avec Win+D.
internal static class DesktopPin
{
    private const int GwlExStyle = -20;
    private const int GwlpHwndParent = -8;
    private const long WsExToolWindow = 0x80;
    private const long WsExAppWindow = 0x40000;
    private const int WmWindowPosChanging = 0x0046;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndBottom = new(1);
    private static readonly IntPtr HwndTopMost = new(-1);
    private static readonly IntPtr HwndNoTopMost = new(-2);

    // Pendant un « coup d'œil », les widgets passent devant les fenêtres.
    internal static bool Peeking { get; set; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X, Y, Cx, Cy;
        public uint Flags;
    }

    internal static void Pin(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr((style | WsExToolWindow) & ~WsExAppWindow));
        var desktop = FindWindow("Progman", null);
        if (desktop != IntPtr.Zero) SetWindowLongPtr(handle, GwlpHwndParent, desktop);
        HwndSource.FromHwnd(handle)?.AddHook(Hook);
        SetWindowPos(handle, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    private static IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmWindowPosChanging || Peeking) return IntPtr.Zero;
        var position = Marshal.PtrToStructure<WindowPos>(lParam);
        position.HwndInsertAfter = HwndBottom;
        position.Flags &= ~SwpNoZOrder;
        Marshal.StructureToPtr(position, lParam, false);
        return IntPtr.Zero;
    }

    // Pendant le coup d'œil, le widget n'appartient plus au bureau pour pouvoir passer devant tout.
    internal static void SetPeek(Window window, bool peek)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var desktop = peek ? IntPtr.Zero : FindWindow("Progman", null);
        SetWindowLongPtr(handle, GwlpHwndParent, desktop);
        SetWindowPos(handle, peek ? HwndTopMost : HwndNoTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        if (!peek) SetWindowPos(handle, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
