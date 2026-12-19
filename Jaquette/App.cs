using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Jaquette;

// Ce qu'on retient d'un jeu : son temps, et ce que la personne a changé.
internal sealed class Fiche
{
    // Le temps de départ, puis celui compté ici, en minutes.
    public double? Start { get; set; }
    public double Counted { get; set; }
    // Vrai quand le temps a été corrigé à la main : il passe avant celui du lanceur.
    public bool Fixed { get; set; }
    public DateTime? Last { get; set; }
    public string? Name { get; set; }
    public string? Cover { get; set; }
    public string? Hero { get; set; }
    public double? Focus { get; set; }
    public bool Hidden { get; set; }

    internal double? Total(double? found)
    {
        if (Fixed) return (Start ?? 0) + Counted;
        Start ??= found;
        if (Start is null && found is null && Counted < 1) return null;
        // Le lanceur compte aussi de son côté : on garde le plus grand, jamais les deux ensemble.
        return Math.Max(found ?? 0, (Start ?? 0) + Counted);
    }
}

internal sealed class Ajout
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
}

internal sealed class Config
{
    public bool AutoUpdate { get; set; } = true;
    public bool Ready { get; set; }
    public Dictionary<string, Fiche> Games { get; set; } = [];
    public List<Ajout> Added { get; set; } = [];
}

public sealed partial class App : Application
{
    private Config config = new();
    private Bandes window = null!;
    private List<Jeu> games = [];
    private Task<List<Jeu>>? search;
    private readonly DispatcherTimer clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
    private long ticked, saved;
    private bool opening;

    [STAThread]
    public static void Main() => new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Run();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Soi.Begin(e.Args, () => _ = Come())) { Shutdown(); return; }
        config = Soi.Load<Config>(out _);
        window = new Bandes { Play = Launch, Menu = Menu, Closed2 = renew.Start };
        clock.Tick += (_, _) => Count();
        renew.Tick += (_, _) => Renew();
        if (!Soi.Capture)
        {
            TellWhere();
            ticked = Environment.TickCount64;
            clock.Start();
            // La toute première fois, elle s'inscrit au démarrage du PC.
            if (!config.Ready)
            {
                config.Ready = true;
                Soi.Save(config);
                StartupService.SetEnabled(true);
            }
            // Ouverte avec le PC, elle attend sans se montrer.
            if (e.Args.Contains("--autostart") || e.Args.Contains(UpdateService.Argument)) _ = Wait();
            else _ = Come();
        }
        Soi.KeepFresh(e.Args, config.AutoUpdate);
    }

    protected override void OnExit(ExitEventArgs e) { if (!Soi.Capture && window is not null) Soi.Save(config); base.OnExit(e); }

    // Manège lit ce fichier pour savoir où me trouver. Le menu Démarrer a un raccourci normal.
    private static void TellWhere()
    {
        if (Environment.ProcessPath is not { } exe || File.Exists(System.IO.Path.ChangeExtension(exe, ".dll"))) return;
        Soi.Write(System.IO.Path.Combine(Soi.Folder, "chemin.txt"), System.Text.Encoding.UTF8.GetBytes(exe));
        try
        {
            var link = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Jaquette.lnk");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic file = shell.CreateShortcut(link);
            if (string.Equals((string)file.TargetPath, exe, StringComparison.OrdinalIgnoreCase)) return;
            (file.TargetPath, file.Description) = (exe, "Tous tes jeux installés");
            file.Save();
        }
        catch { }
    }

    // ——— Les jeux ———

    private Fiche Of(string id) => config.Games.TryGetValue(id, out var f) ? f : config.Games[id] = new Fiche();

    private async Task Wait() { await Look(); Tidy(); }

    private async Task Look()
    {
        search ??= Task.Run(Jeux.Find);
        var found = await search;
        search = null;
        foreach (var a in config.Added.Where(a => File.Exists(a.Path)))
        {
            var target = Target(a.Path);
            found.Add(new Jeu { Id = "ajout:" + a.Path, Name = a.Name, Launch = a.Path, Icon = a.Path, Folder = System.IO.Path.GetDirectoryName(target), Exe = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.GetFileName(target) : "?" });
        }
        games = found;
    }

    // Le programme derrière un raccourci.
    private static string Target(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            return shell.CreateShortcut(path).TargetPath is string { Length: > 0 } real ? real : path;
        }
        catch { return path; }
    }

    private static string Ago(DateTime when)
    {
        var days = (DateTime.Today - when.Date).Days;
        return days <= 0 ? "aujourd’hui" : days == 1 ? "hier" : days < 31 ? $"il y a {days} jours" : days < 60 ? "il y a un mois" : days < 365 ? $"il y a {(int)(days / 30.4)} mois" : days < 730 ? "il y a un an" : $"il y a {days / 365} ans";
    }

    private static string Long(double minutes) => minutes < 60 ? $"{(int)minutes} min" : $"{(int)minutes / 60:N0} h {(int)minutes % 60:00}";

    private async Task<List<Bande>> Prepare()
    {
        var shown = games.Select(g => (Game: g, Card: Of(g.Id))).Where(g => !g.Card.Hidden)
            .Select(g => (g.Game, g.Card, Last: g.Card.Last is { } mine && (g.Game.Last is not { } theirs || mine > theirs) ? mine : g.Game.Last))
            .OrderByDescending(g => g.Last ?? DateTime.MinValue).ThenBy(g => g.Card.Name ?? g.Game.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        // Les images se lisent toutes en même temps.
        return [.. await Task.WhenAll(shown.Select(g => Task.Run(() =>
        {
            var total = g.Card.Total(g.Game.Minutes);
            var focus = g.Card.Focus ?? 0.5;
            var cover = Images.Read(g.Card.Cover, 600) ?? Images.Read(g.Game.Cover, 600);
            var hero = Images.Read(g.Card.Hero, 1920) ?? Images.Read(g.Game.Hero, 1920);
            if (cover is null && hero is null) (cover, hero) = Images.Make(g.Game.Icon);
            return new Bande
            {
                Id = g.Game.Id, Name = g.Card.Name ?? g.Game.Name, Focus = focus,
                Counted = total is not null, Time = total is { } t ? Long(t) + " de jeu" : "Temps de jeu pas encore compté",
                Seen = g.Last is { } last ? "Dernière connexion " + Ago(last) : "Jamais ouvert",
                Cover = cover ?? Images.Cut(hero!, 2 / 3.0, focus), Hero = hero ?? Images.Cut(cover!, 1.6, 0.5)
            };
        })))];
    }

    private async Task Come()
    {
        if (opening) return;
        if (window.IsVisible) { Fenetres.Show(window.Handle); return; }
        opening = true;
        renew.Stop();
        try
        {
            // Les temps se relisent à chaque ouverture ; si c'est long, on montre ce qu'on sait déjà.
            var look = Look();
            if (games.Count == 0) await look; else await Task.WhenAny(look, Task.Delay(400));
            window.Fill(await Prepare());
            window.Come();
        }
        finally { opening = false; }
    }

    private async Task Again(string? keep)
    {
        Soi.Save(config);
        if (window.IsVisible) window.Fill(await Prepare(), keep);
    }

    private readonly DispatcherTimer renew = new() { Interval = TimeSpan.FromSeconds(20) };

    // La carte graphique garde beaucoup de mémoire après un dessin en plein écran. Une fois fermée, Jaquette repart à neuf,
    // cachée : elle pèse trois fois moins en attendant, et s'ouvre toujours aussi vite.
    private void Renew()
    {
        renew.Stop();
        if (Soi.Capture || window.IsVisible || opening || Environment.ProcessPath is not { } exe) return;
        Soi.Save(config);
        if (Jeux.Open(exe, null, UpdateService.Argument)) Shutdown();
    }

    // Les images de passage ne servent plus.
    private static void Tidy()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        if (!Soi.Capture) SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    private async void Launch(string id)
    {
        if (games.Find(g => g.Id == id) is not { } game) return;
        // L'image finit de s'agrandir avant que le jeu prenne la place.
        await Task.Delay(550);
        if (!Soi.Capture && !Jeux.Open(game.Launch)) { window.Back(); return; }
        await Task.Delay(1500);
        window.Leave();
        // Le jeu s'ouvre : autant rendre la place tout de suite.
        Renew();
    }

    // ——— Le temps de jeu : un jeu compte tant que sa fenêtre est ouverte ———

    private void Count()
    {
        var now = Environment.TickCount64;
        // Après une veille, le temps passé à dormir ne compte pas.
        var minutes = Math.Min(now - ticked, 30_000) / 60000.0;
        ticked = now;
        Add(Fenetres.Open().ConvertAll(w => (Fenetres.ExeOf(w) ?? "", Fenetres.TitleOf(w))), minutes);
    }

    internal void Add(List<(string Exe, string Title)> open, double minutes)
    {
        var any = false;
        foreach (var game in games)
        {
            if (!open.Exists(w => w.Exe.Length > 0 && game.Owns(w.Exe, w.Title))) continue;
            var card = Of(game.Id);
            if (!card.Fixed) card.Start ??= game.Minutes;
            card.Counted += minutes;
            card.Last = DateTime.Now;
            any = true;
        }
        if (!any || Environment.TickCount64 - saved < 60_000) return;
        saved = Environment.TickCount64;
        Soi.Save(config);
    }

    // ——— Le clic droit ———

    private void Menu(string id)
    {
        var m = new ContextMenu { PlacementTarget = window };
        if (games.Find(g => g.Id == id) is { } game)
        {
            var card = Of(id);
            m.Items.Add(Soi.Item("Changer la grande image", () => Pick(path => (card.Hero, card.Focus) = (path, null), id, "fond")));
            m.Items.Add(Soi.Item("Changer la pochette", () => Pick(path => card.Cover = path, id, "pochette")));
            if (card.Hero is not null || card.Cover is not null) m.Items.Add(Soi.Item("Remettre les images du départ", () => { (card.Hero, card.Cover, card.Focus) = (null, null, null); _ = Again(id); }));
            m.Items.Add(new Separator());
            m.Items.Add(Soi.Item("Corriger le temps de jeu", () => Ask(new Saisie("Temps de jeu total", "heures", "minutes", card.Total(game.Minutes) ?? 0), s =>
            {
                (card.Start, card.Counted, card.Fixed) = (s.Minutes, 0, true);
                _ = Again(id);
            })));
            m.Items.Add(Soi.Item("Renommer", () => Ask(new Saisie("Nom du jeu", card.Name ?? game.Name), s => { card.Name = s.Text.Length == 0 ? null : s.Text; _ = Again(id); })));
            m.Items.Add(Soi.Item("Ne plus montrer ce jeu", () =>
            {
                if (config.Added.RemoveAll(a => "ajout:" + a.Path == id) > 0) games.Remove(game); else card.Hidden = true;
                _ = Again(null);
            }));
            m.Items.Add(new Separator());
        }
        m.Items.Add(Soi.Item("Ajouter un jeu", AddGame));
        foreach (var hidden in games.Where(g => Of(g.Id).Hidden).ToList()) m.Items.Add(Soi.Item("Remontrer " + hidden.Name, () => { Of(hidden.Id).Hidden = false; _ = Again(hidden.Id); }));
        m.Items.Add(new Separator());
        m.Items.Add(Soi.Item("Ouvrir au démarrage du PC", () => StartupService.SetEnabled(!StartupService.IsEnabled()), StartupService.IsEnabled()));
        m.Items.Add(new Separator());
        m.Items.Add(Soi.Item("Quitter Jaquette", Shutdown));
        window.Held = true;
        m.Closed += (_, _) => Dispatcher.BeginInvoke(() => { if (!asking) window.Held = false; }, DispatcherPriority.Background);
        m.IsOpen = true;
    }

    private bool asking;

    private bool Hold(Func<bool?> dialog)
    {
        (asking, window.Held) = (true, true);
        try { return dialog() == true; }
        finally { (asking, window.Held) = (false, false); window.Activate(); }
    }

    private void Ask(Saisie dialog, Action<Saisie> done)
    {
        dialog.Owner = window;
        if (Hold(dialog.ShowDialog)) done(dialog);
    }

    // L'image choisie est copiée : on peut ensuite déplacer ou effacer l'originale.
    private void Pick(Action<string> done, string id, string kind)
    {
        var dialog = new OpenFileDialog { Title = "Choisis une image", Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
        if (!Hold(() => dialog.ShowDialog(window)) || Images.Read(dialog.FileName, 1920) is null) return;
        var safe = string.Concat(id.Select(c => char.IsLetterOrDigit(c) ? c : '-'));
        var copy = System.IO.Path.Combine(Soi.Folder, "images", $"{safe[..Math.Min(60, safe.Length)]}-{kind}-{DateTime.Now:yyyyMMddHHmmss}{System.IO.Path.GetExtension(dialog.FileName)}");
        if (!Soi.Write(copy, File.ReadAllBytes(dialog.FileName))) return;
        done(copy);
        _ = Again(id);
    }

    private async void AddGame()
    {
        var dialog = new OpenFileDialog { Title = "Choisis le jeu", Filter = "Jeux|*.exe;*.lnk;*.url", DereferenceLinks = false };
        if (!Hold(() => dialog.ShowDialog(window)) || config.Added.Exists(a => a.Path == dialog.FileName)) return;
        config.Added.Add(new Ajout { Name = System.IO.Path.GetFileNameWithoutExtension(dialog.FileName), Path = dialog.FileName });
        await Look();
        await Again("ajout:" + dialog.FileName);
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
}
