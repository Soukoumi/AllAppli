using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Barillet;

// Un clic de molette ouvre le rouleau, un autre choisit. Gardée appuyée ou déplacée, elle reste à l'appli en dessous.
internal sealed class Molette
{
    internal const int HoldTime = 200, Still = 8;
    private const nint Ours = 0x42415249;

    internal Action<int, int>? Clicked;     // Un clic : on ouvre ici.
    internal Action<int>? Turned;           // Un cran, vers le bas (1) ou vers le haut (-1).
    internal Action? Pressed, Away;
    internal Func<bool> Refuse = () => false;
    internal Action Replay = SendPress;

    // Écrits par la fenêtre, lus par le fil de la souris.
    internal volatile bool Open;
    internal Zone Area;

    private bool waiting, swallowUp;
    private int startX, startY, rest;
    private HookProc? proc;
    private DispatcherTimer? timer;

    // Vrai : l'appli en dessous ne doit pas voir cet événement.
    internal bool Feed(int what, int x, int y, int wheel)
    {
        switch (what)
        {
            case 0x207: // molette enfoncée
                if (Open) { swallowUp = true; Pressed?.Invoke(); return true; }
                if (Refuse()) return false;
                (waiting, startX, startY) = (true, x, y);
                timer?.Start();
                return true;
            case 0x200: // mouvement
                // Un logiciel de dessin s'en sert pour se déplacer : on lui rend son appui tout de suite.
                if (waiting && Math.Abs(x - startX) + Math.Abs(y - startY) > Still) GiveBack();
                return false;
            case 0x208: // molette relâchée
                if (waiting)
                {
                    (waiting, rest) = (false, 0);
                    timer?.Stop();
                    // Tout de suite : un deuxième clic très rapide doit déjà choisir.
                    Open = true;
                    Clicked?.Invoke(startX, startY);
                    return true;
                }
                if (!swallowUp) return false;
                swallowUp = false;
                return true;
            case 0x20A: // molette tournée
                if (!Open) { rest = 0; return false; }
                rest += wheel;
                for (; rest >= 120; rest -= 120) Turned?.Invoke(-1);
                for (; rest <= -120; rest += 120) Turned?.Invoke(1);
                return true;
            case 0x201 or 0x204: // clic à côté
                if (Open && (x < Area.Left || x >= Area.Right || y < Area.Top || y >= Area.Bottom)) Away?.Invoke();
                return false;
        }
        return false;
    }

    // Gardée appuyée : c'est le clic normal de l'appli (ouvrir un lien à part, fermer un onglet).
    internal void Long() { if (waiting) GiveBack(); }

    private void GiveBack()
    {
        waiting = false;
        timer?.Stop();
        Replay();
    }

    internal void Start()
    {
        // Un fil rien que pour ça : la souris n'attend jamais le dessin.
        new Thread(() =>
        {
            timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(HoldTime) };
            timer.Tick += (_, _) => Long();
            var hook = IntPtr.Zero;
            proc = (code, what, data) =>
            {
                // Ce qu'on a rendu nous-mêmes à l'appli passe sans être regardé.
                if (code < 0 || Marshal.ReadIntPtr(data, 24) == Ours) return CallNextHookEx(hook, code, what, data);
                return Feed((int)what, Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4), Marshal.ReadInt32(data, 8) >> 16) ? 1 : CallNextHookEx(hook, code, what, data);
            };
            hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0);
            Dispatcher.Run();
            UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "Molette", Priority = ThreadPriority.Highest }.Start();
    }

    private static void SendPress() => mouse_event(0x20, 0, 0, 0, Ours);

    private delegate nint HookProc(int code, nint what, nint data);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(IntPtr hook, int code, nint what, nint data);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nint extra);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
