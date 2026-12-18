using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AllAppli.Services;

internal sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int RestoreHotkeyId = 0xA112;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkF12 = 0x7B;
    private HwndSource? source;
    private IntPtr windowHandle;

    internal event EventHandler? RestoreRequested;

    internal bool Attach(Window window)
    {
        windowHandle = new WindowInteropHelper(window).Handle;
        if (windowHandle == IntPtr.Zero) return false;
        source = HwndSource.FromHwnd(windowHandle);
        source?.AddHook(WindowProcedure);
        return RegisterHotKey(windowHandle, RestoreHotkeyId, ModControl | ModShift | ModNoRepeat, VkF12);
    }

    public void Dispose()
    {
        if (windowHandle != IntPtr.Zero) UnregisterHotKey(windowHandle, RestoreHotkeyId);
        source?.RemoveHook(WindowProcedure);
        source = null;
        windowHandle = IntPtr.Zero;
    }

    private IntPtr WindowProcedure(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == RestoreHotkeyId)
        {
            RestoreRequested?.Invoke(this, EventArgs.Empty);
            handled = true;
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
