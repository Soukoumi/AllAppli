using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Poche;

internal sealed class Config
{
    public double Height { get; set; } = 0.42;   // La place de la bosse, du haut (0) au bas (1) de l'écran.
    public bool Paused { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public List<string> Hidden { get; set; } = [];
}

public sealed partial class App : Application
{
    private const int Most = 60;
    internal Config Config { get; private set; } = new();
    internal List<Copy> Kept { get; private set; } = [];
    private List<Copy>? before;
    private Pocket pocket = null!;
    private DispatcherTimer timer = null!;
    private IntPtr handle;
    private string? lastApp;
    private int turn;

    [STAThread]
    public static void Main() => new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Run();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Soi.Begin(e.Args, () => pocket?.OpenUp())) { Shutdown(); return; }
        // Sans la carte graphique, Poche prend beaucoup moins de mémoire.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        Config = Soi.Load<Config>(out var firstTime);
        Kept = Copies.Load();
        Copies.Sweep(Kept);
        pocket = new Pocket(this);
        handle = new WindowInteropHelper(pocket).EnsureHandle();
        if (!Soi.Capture)
        {
            AddClipboardFormatListener(handle);
            HwndSource.FromHwnd(handle).AddHook(OnMessage);
        }
        pocket.Show();
        pocket.Put();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(pocket.Put);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) => Look(), Dispatcher);
        if (firstTime && !Soi.Capture) { Soi.Save(Config); StartupService.SetEnabled(true); pocket.OpenUp(); }
        Soi.KeepFresh(e.Args, Config.AutoUpdate);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!Soi.Capture && handle != IntPtr.Zero) RemoveClipboardFormatListener(handle);
        base.OnExit(e);
    }

    // Pas de bosse dans un jeu, ni dans les applis où on n'en veut pas.
    private void Look()
    {
        if (Soi.Capture) return;
        var app = Fenetres.FrontApp();
        if (app is not null) lastApp = app;
        var away = Fenetres.FullScreen() || app is not null && Config.Hidden.Contains(app, StringComparer.OrdinalIgnoreCase);
        if (away == pocket.IsVisible)
        {
            if (away) pocket.Vanish(); else { pocket.Show(); pocket.Put(); }
        }
        if (!away) Fenetres.KeepOnTop(handle);
    }

    // ——— Ce qu'on copie ———

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x0021) { handled = true; return 3; } // Cliquer ne prend pas la main à la fenêtre ouverte.
        if (message == 0x031D && !Config.Paused) Receive();
        return IntPtr.Zero;
    }

    private async void Receive()
    {
        var mine = ++turn;
        // Certaines applis écrivent en plusieurs fois : on attend la fin.
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(i == 0 ? 80 : 60);
            if (mine != turn) return;
            try { if (Clipboard.GetDataObject() is { } data) Keep(data); return; }
            catch { }
        }
    }

    internal void Keep(IDataObject data)
    {
        if (data.GetDataPresent(Copies.Mark) || IsSecret(data)) return;
        if (Reader.Read(data, out var png) is not { } copy) return;
        var known = Kept.Find(c => c.Key == copy.Key);
        if (known is not null) { Kept.Remove(known); copy = known; }
        else if (png is not null && !Copies.SaveImage(copy, png)) return;
        Kept.Insert(0, copy);
        // Les plus vieilles s'en vont, jamais celles qui sont épinglées.
        while (Kept.Count(c => !c.Pinned) > Most) Kept.Remove(Kept.Last(c => !c.Pinned));
        Changed();
        pocket.Bounce();
    }

    // Les gestionnaires de mots de passe signalent ce qu'il ne faut pas garder.
    private static bool IsSecret(IDataObject data)
    {
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return true;
        return data.GetDataPresent("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } stream && BitConverter.ToInt32(stream.ToArray()) == 0;
    }

    internal bool CanUndo => before is not null;

    private void Changed()
    {
        Copies.Save(Kept);
        pocket.Refresh();
    }

    internal void Remove(Copy copy) { Remember(); Kept.Remove(copy); Changed(); }
    internal void Clear() { Remember(); Kept.RemoveAll(c => !c.Pinned); Changed(); }
    internal void Pin(Copy copy) { copy.Pinned = !copy.Pinned; Changed(); }

    // On peut revenir d'un pas. Ce qui avait été supprimé avant ça quitte le disque pour de bon.
    private void Remember() { Copies.Sweep(Kept); before = [.. Kept]; }

    internal void Undo()
    {
        if (before is null) return;
        Kept = [.. Kept.Where(c => !before.Contains(c)), .. before];
        before = null;
        Changed();
    }

    internal async void Paste(Copy copy)
    {
        pocket.CloseUp();
        if (await Copies.Paste(copy) && Kept.Remove(copy)) { Kept.Insert(0, copy); Changed(); }
    }

    internal ContextMenu Menu()
    {
        var m = new ContextMenu();
        m.Items.Add(Soi.Item("Ne plus rien garder pour l’instant", () => { Config.Paused = !Config.Paused; Soi.Save(Config); pocket.Refresh(); }, Config.Paused));
        if (lastApp is { } app && !Config.Hidden.Contains(app, StringComparer.OrdinalIgnoreCase))
            m.Items.Add(Soi.Item($"Cacher la bosse dans {app}", () => { Config.Hidden.Add(app); Soi.Save(Config); }));
        foreach (var hidden in Config.Hidden.ToList()) m.Items.Add(Soi.Item($"Cachée dans {hidden}", () => { Config.Hidden.Remove(hidden); Soi.Save(Config); }, true));
        m.Items.Add(new Separator());
        m.Items.Add(Soi.Item("Ouvrir au démarrage du PC", () => StartupService.SetEnabled(!StartupService.IsEnabled()), StartupService.IsEnabled()));
        m.Items.Add(Soi.Item("Se mettre à jour toute seule", () => { Config.AutoUpdate = !Config.AutoUpdate; Soi.Save(Config); }, Config.AutoUpdate));
        m.Items.Add(new Separator());
        m.Items.Add(Soi.Item("Quitter Poche", Shutdown));
        return m;
    }

    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
