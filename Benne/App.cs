using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Benne;

public sealed class Config
{
    public bool AutoUpdate { get; set; } = true;
    public bool Ready { get; set; }
    // Le cache se vide tout seul au-dessus de cette limite, en Go.
    public bool Auto { get; set; } = true;
    public int Limit { get; set; } = 10;
    // Rien ne se vide tout seul avant que la personne ait vu ce réglage.
    public bool Seen { get; set; }
    public List<Garde> Gardes { get; set; } = [];
}

public sealed partial class App : Application
{
    private Config config = new();
    private Fenetre window = null!;
    private readonly DispatcherTimer renew = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly DispatcherTimer watch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(5) };
    private bool emptying;

    [STAThread]
    public static void Main() => new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Run();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Soi.Begin(e.Args, Toggle)) { Shutdown(); return; }
        config = Soi.Load<Config>(out _);
        window = new Fenetre(config, Save) { Gone = renew.Start, Options = Options };
        renew.Tick += (_, _) => Renew();
        watch.Tick += (_, _) => { watch.Interval = TimeSpan.FromHours(1); _ = Watch(); };
        if (!Soi.Capture)
        {
            TellWhere();
            watch.Start();
            // La toute première fois, elle s'inscrit au démarrage du PC.
            if (!config.Ready)
            {
                config.Ready = true;
                Save();
                StartupService.SetEnabled(true);
            }
            // Ouverte avec le PC, elle attend sans se montrer.
            if (e.Args.Contains("--autostart") || e.Args.Contains(UpdateService.Argument)) Tidy(); else window.Come();
        }
        Soi.KeepFresh(e.Args, config.AutoUpdate);
    }

    private void Save() { lock (config) Soi.Save(config); }

    // Le bouton de Manège ouvre, et referme.
    private void Toggle()
    {
        renew.Stop();
        if (window.IsVisible) window.Leave(); else window.Come();
    }

    // Manège lit ce fichier pour savoir où me trouver. Le menu Démarrer a un raccourci normal.
    private static void TellWhere()
    {
        if (Environment.ProcessPath is not { } exe || File.Exists(Path.ChangeExtension(exe, ".dll"))) return;
        Soi.Write(Path.Combine(Soi.Folder, "chemin.txt"), System.Text.Encoding.UTF8.GetBytes(exe));
        try
        {
            var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Benne.lnk");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic file = shell.CreateShortcut(link);
            if (string.Equals((string)file.TargetPath, exe, StringComparison.OrdinalIgnoreCase)) return;
            (file.TargetPath, file.Description) = (exe, "Ta poubelle");
            file.Save();
        }
        catch { }
    }

    // ——— Le cache, surveillé de loin ———

    internal async Task Watch()
    {
        if (!config.Auto || !config.Seen || emptying || window.IsVisible) return;
        emptying = true;
        try
        {
            await Task.Run(() =>
            {
                var all = Cache.All();
                foreach (var r in all) Cache.Measure(r);
                if (all.Sum(r => r.Size) <= config.Limit * 1_000_000_000L) return;
                // Jamais le cache d'une appli ouverte, ni pendant un jeu.
                if (!Soi.Capture && Fenetres.FullScreen()) return;
                foreach (var r in all) Cache.Empty(r);
            });
            Tidy();
        }
        finally { emptying = false; }
    }

    // La carte graphique garde beaucoup de mémoire après un dessin en plein écran : une fois fermée, Benne repart à neuf, cachée.
    private void Renew()
    {
        renew.Stop();
        if (Soi.Capture || window.IsVisible || emptying || Environment.ProcessPath is not { } exe) return;
        Save();
        try
        {
            Process.Start(new ProcessStartInfo(exe, UpdateService.Argument) { UseShellExecute = false })?.Dispose();
            Shutdown();
        }
        catch { }
    }

    private static void Tidy()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        if (!Soi.Capture) SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    // ——— Le clic droit ———

    private void Options()
    {
        var m = new ContextMenu { PlacementTarget = window };
        m.Items.Add(Soi.Item("Ouvrir au démarrage du PC", () => StartupService.SetEnabled(!StartupService.IsEnabled()), StartupService.IsEnabled()));
        m.Items.Add(new Separator());
        m.Items.Add(Soi.Item("Quitter Benne", Shutdown));
        window.Held = true;
        m.Closed += (_, _) => Dispatcher.BeginInvoke(() => window.Held = false, DispatcherPriority.Background);
        m.IsOpen = true;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
}
