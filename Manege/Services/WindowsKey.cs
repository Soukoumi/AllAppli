using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Manege.Services;

// La touche Windows appuyée toute seule ouvre notre menu Démarrer. Win+E, Win+L et les autres restent à Windows.
// On regarde seulement si une autre touche est venue entre les deux, jamais laquelle : rien n'est lu ni gardé.
internal sealed class WindowsKey(Action pressed)
{
    private const int Left = 0x5B, Right = 0x5C, Nothing = 0xE8;
    private bool down, alone;
    private long lastDown;
    private Dispatcher? loop;
    private HookProc? proc;

    // Vrai quand la touche vient d'être relâchée sans rien d'autre : c'est pour nous.
    internal bool Feed(int key, bool isDown, long now)
    {
        if (key is not (Left or Right))
        {
            if (isDown) alone = false;
            return false;
        }
        if (isDown)
        {
            // Gardée enfoncée, la touche se répète. Après Win+L, son relâchement se perd : un long silence vaut un nouvel appui.
            if (!down || now - lastDown > 1500) alone = true;
            (down, lastDown) = (true, now);
            return false;
        }
        var ours = down && alone;
        down = alone = false;
        return ours;
    }

    internal void Set(bool on)
    {
        if (Config.Capture || on == loop is not null) return;
        if (!on)
        {
            loop!.InvokeShutdown();
            loop = null;
            return;
        }
        // Un fil rien que pour ça : le clavier n'attend jamais la barre.
        using var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            loop = Dispatcher.CurrentDispatcher;
            ready.Set();
            (down, alone) = (false, false);
            var hook = IntPtr.Zero;
            proc = (code, what, data) =>
            {
                if (code < 0) return CallNextHookEx(hook, code, what, data);
                var key = Marshal.ReadInt32(data);
                var isDown = what is 0x100 or 0x104;
                // Les touches envoyées par un programme ne comptent pas.
                if ((Marshal.ReadInt32(data, 8) & 0x10) != 0 || !Feed(key, isDown, Environment.TickCount64)) return CallNextHookEx(hook, code, what, data);
                // Windows n'ouvre son menu que si la touche était seule : on glisse une touche qui ne fait rien avant de la relâcher.
                keybd_event(Nothing, 0, 0, 0);
                keybd_event(Nothing, 0, 2, 0);
                keybd_event((byte)key, 0, 3, 0);
                pressed();
                return 1;
            };
            hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
            Dispatcher.Run();
            UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "Touche Windows", Priority = ThreadPriority.Highest }.Start();
        ready.Wait();
    }

    private delegate nint HookProc(int code, nint what, nint data);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(IntPtr hook, int code, nint what, nint data);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
