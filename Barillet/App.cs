using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Barillet;

internal sealed class Config
{
    public bool AutoUpdate { get; set; } = true;
    public List<string> Hidden { get; set; } = [];
}

public sealed partial class App : Application
{
    private Config config = new();
    private Drum drum = null!;
    private readonly Molette wheel = new();
    private bool turned;
    private string? lastApp;

    [STAThread]
    public static void Main() => new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Run();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Soi.Begin(e.Args, ShowAlone)) { Shutdown(); return; }
        // Sans la carte graphique, Barillet prend beaucoup moins de mémoire. Les images des fenêtres sont dessinées par Windows.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        config = Soi.Load<Config>(out var firstTime);
        drum = new Drum { Windows2 = OpenWindows, Copies2 = KeptCopies, Menu = Menu };
        drum.Chosen = tile =>
        {
            if (tile.Window != IntPtr.Zero) Fenetres.Show(tile.Window);
            else if (tile.Copy is { } copy) _ = Copies.Paste(copy);
        };
        drum.Shown = open =>
        {
            if (open && GetArea() is { } area) (wheel.Area, wheel.PushWidth) = (area, area.Width * 28 / 100);
            wheel.Open = open;
        };
        // Le fil de la souris n'attend rien : il dépose, la fenêtre s'en occupe.
        void Later(Action action) => Dispatcher.BeginInvoke(action, DispatcherPriority.Send);
        wheel.Refuse = () => Fenetres.FullScreen() || config.Hidden.Count > 0 && Fenetres.FrontApp() is { } app && config.Hidden.Contains(app, StringComparer.OrdinalIgnoreCase);
        wheel.Held = (x, y) => Later(() => { turned = false; lastApp = Fenetres.FrontApp(); drum.Come(x, y); });
        wheel.Turned = step => Later(() => { turned = true; drum.Move(step); });
        wheel.Pushed = side => Later(() => drum.Switch(side < 0));
        // Lâchée sans avoir tourné : le rouleau reste ouvert.
        wheel.Released = () => Later(() => { if (turned) drum.Pick(); });
        wheel.Pressed = () => Later(drum.Pick);
        wheel.Away = () => Later(() => { if (menu?.IsOpen != true) drum.Leave(); });
        if (!Soi.Capture) wheel.Start();

        if (firstTime && !Soi.Capture)
        {
            Soi.Save(config);
            StartupService.SetEnabled(true);
            ShowAlone();
        }
        Soi.KeepFresh(e.Args, config.AutoUpdate);
    }

    private Zone? GetArea() => Soi.Capture || !GetWindowRect(drum.Handle, out var r) ? null : r;

    // Ouvert sans la molette : au milieu de l'écran, avec le mode d'emploi.
    private void ShowAlone()
    {
        var screen = Fenetres.ScreenOf(0, 0).Full;
        drum.Hint = "Garde la molette appuyée pour m’ouvrir";
        drum.Come((screen.Left + screen.Right) / 2, (screen.Top + screen.Bottom) / 2);
    }

    private static List<Tile> OpenWindows()
    {
        var open = Fenetres.Open();
        // Celle où on est vient en premier, même si une autre reste toujours au-dessus.
        var front = Fenetres.Front;
        if (open.Remove(front)) open.Insert(0, front);
        return open.ConvertAll(hwnd => new Tile
        {
            Window = hwnd, Title = Fenetres.TitleOf(hwnd),
            Icon = Fenetres.ExeOf(hwnd) is { } exe ? ImageService.ShellIcon(exe, 48) : null
        });
    }

    private List<Tile> KeptCopies()
    {
        var list = Copies.Sort(Copies.Load());
        drum.Empty = File.Exists(Copies.ListPath) ? "Copie quelque chose, ça arrive ici." : "Installe Poche pour retrouver tes copies ici.";
        return list.ConvertAll(c => new Tile
        {
            Copy = c,
            Title = c.Kind switch { "image" => "Image", "lien" => "Lien", "couleur" => c.Text.Trim(), "fichiers" => c.Files.Count == 1 ? "Fichier" : $"{c.Files.Count} fichiers", _ => "Texte" } + (c.Pinned ? ", épinglé" : "")
        });
    }

    private ContextMenu? menu;

    private void Menu()
    {
        var m = menu = new ContextMenu { PlacementTarget = drum };
        if (lastApp is { } app && !config.Hidden.Contains(app, StringComparer.OrdinalIgnoreCase))
            m.Items.Add(Soi.Item($"Ne pas m’ouvrir dans {app}", () => { config.Hidden.Add(app); Soi.Save(config); drum.Leave(); }));
        foreach (var hidden in config.Hidden.ToList()) m.Items.Add(Soi.Item($"Pas dans {hidden}", () => { config.Hidden.Remove(hidden); Soi.Save(config); }, true));
        if (m.Items.Count > 0) m.Items.Add(new Separator());
        m.Items.Add(Soi.Item("Ouvrir au démarrage du PC", () => StartupService.SetEnabled(!StartupService.IsEnabled()), StartupService.IsEnabled()));
        m.Items.Add(Soi.Item("Se mettre à jour tout seul", () => { config.AutoUpdate = !config.AutoUpdate; Soi.Save(config); }, config.AutoUpdate));
        m.Items.Add(new Separator());
        m.Items.Add(Soi.Item("Quitter Barillet", Shutdown));
        m.IsOpen = true;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Zone rect);
}
