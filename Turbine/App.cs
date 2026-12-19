using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Turbine;

public sealed class Config
{
    public bool AutoUpdate { get; set; } = true;
    public bool Ready { get; set; }
    // Le mode Jeu s'allume avec un jeu, et s'éteint avec lui.
    public bool WithGames { get; set; }
    public Mode Last { get; set; }
    // « Jeu:Discord » : vrai si on la coupe, faux si on la garde.
    public Dictionary<string, bool> Choices { get; set; } = [];
}

public sealed partial class App : Application
{
    private Config config = new();
    private readonly Moteur motor = new();
    private Fenetre window = null!;
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(5) };
    // Le mode a déjà servi pour ce jeu : éteint à la main, il ne se rallume pas.
    private string? done;

    [STAThread]
    public static void Main() => new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Run();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Soi.Begin(e.Args, Toggle)) { Shutdown(); return; }
        // Sans la carte graphique : elle est pour le jeu.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        config = Soi.Load<Config>(out _);
        window = new Fenetre(motor, config, Save) { Menu = Options, Gone = Tidy };
        motor.Recall();
        if (!Soi.Capture)
        {
            TellWhere();
            watch.Tick += (_, _) => _ = Play(Applis.FrontGame());
            watch.IsEnabled = config.WithGames;
            // La toute première fois, elle s'inscrit au démarrage du PC.
            if (!config.Ready)
            {
                config.Ready = true;
                Save();
                StartupService.SetEnabled(true);
            }
            // Ouverte avec le PC, elle attend sans se montrer.
            if (e.Args.Contains("--autostart") || e.Args.Contains(UpdateService.Argument)) Tidy(); else _ = window.Come();
        }
        Soi.KeepFresh(e.Args, config.AutoUpdate);
    }

    private void Save() => Soi.Save(config);

    // Le bouton de Manège ouvre, et referme.
    private void Toggle() { if (window.IsVisible) window.Leave(); else _ = window.Come(); }

    // front : le jeu qui est devant. Un mode allumé à la main reste comme la personne l'a mis.
    internal async Task Play(string? front)
    {
        if (motor.Busy) return;
        if (motor.Now is { Game: { } game } && !Applis.Running(game)) await motor.Stop();
        else if (front is not null && front != done && motor.Now is null && !window.IsVisible)
        {
            done = front;
            var choices = await Task.Run(() => Moteur.Choices(Mode.Jeu, id => config.Choices.TryGetValue($"{Mode.Jeu}:{id}", out var cut) ? cut : null));
            await motor.Start(Mode.Jeu, choices, front, _ => { }, (_, _) => { });
        }
        else
        {
            if (done is not null && !Applis.Running(done)) done = null;
            return;
        }
        Tidy();
    }

    // Manège lit ce fichier pour savoir où me trouver. Le menu Démarrer a un raccourci normal.
    private static void TellWhere()
    {
        if (Environment.ProcessPath is not { } exe || File.Exists(Path.ChangeExtension(exe, ".dll"))) return;
        Soi.Write(Path.Combine(Soi.Folder, "chemin.txt"), System.Text.Encoding.UTF8.GetBytes(exe));
        try
        {
            var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Turbine.lnk");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic file = shell.CreateShortcut(link);
            if (string.Equals((string)file.TargetPath, exe, StringComparison.OrdinalIgnoreCase)) return;
            (file.TargetPath, file.Description) = (exe, "Booste ton PC");
            file.Save();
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
        m.Items.Add(Soi.Item("Allumer le mode Jeu avec mes jeux", () => { watch.IsEnabled = config.WithGames = !config.WithGames; Save(); }, config.WithGames));
        m.Items.Add(Soi.Item("Ouvrir au démarrage du PC", () => StartupService.SetEnabled(!StartupService.IsEnabled()), StartupService.IsEnabled()));
        m.Items.Add(new Separator());
        m.Items.Add(Soi.Item(motor.Now is null ? "Quitter Turbine" : "Tout remettre et quitter Turbine", async () =>
        {
            window.Leave();
            await motor.Stop();
            Shutdown();
        }));
        window.Held = true;
        m.Closed += (_, _) => Dispatcher.BeginInvoke(() => window.Held = false, DispatcherPriority.Background);
        m.IsOpen = true;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
}
