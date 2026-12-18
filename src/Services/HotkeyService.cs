using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace AllAppli.Services;

// Raccourci global Ctrl+Alt+W, même quand une autre appli est au premier plan.
internal sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int Id = 0xA11A;
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModNoRepeat = 0x4000;
    private const uint VkW = 0x57;
    private readonly HwndSource source;
    private readonly Action pressed;

    internal bool Registered { get; }

    internal HotkeyService(Action pressed)
    {
        this.pressed = pressed;
        source = new HwndSource(new HwndSourceParameters("AllAppliHotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        source.AddHook(Hook);
        Registered = RegisterHotKey(source.Handle, Id, ModControl | ModAlt | ModNoRepeat, VkW);
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == Id)
        {
            pressed();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterHotKey(source.Handle, Id);
        source.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
