using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Benne;

internal enum Vue { Corbeille, Ecran, Cache }

// La poubelle ouverte : tout ce qu'elle contient en sort et s'empile sur la barre.
internal sealed partial class Fenetre : Window
{
    private const int Most = 60;
    private const long Worth = 20_000_000;
    private static readonly Brush Night = Images.Frozen("#0C0C0E"), Faint = Images.Frozen("#37373D"), Soft = Images.Frozen("#B4B4B8"), Red = Images.Frozen("#E0301E"), Dash = Images.Frozen("#4A4A50");

    private readonly Config config;
    private readonly Action save;
    private readonly IntPtr handle;
    private readonly Chute fall = new();
    private readonly Pile pile = new();
    private readonly Random dice = new();

    private Vue view;
    private Sorte? filter;
    private List<Jete> thrown = [];
    private List<Icone> icons = [];
    private List<Reserve> reserves = [];
    private readonly Dictionary<Icone, Case> places = [];
    // Change à chaque nouvelle vue : ce qui était en route pour l'ancienne s'arrête.
    private int round;
    private bool read, asking, busy, running, leaving;
    private double origin, left, quiet, pace;
    private TimeSpan last;
    private Corps? picked;
    private (Corps Body, Point From, Vector Grab, List<(double At, Point P)> Trail, bool Moved)? press;

    internal bool Held;
    internal Action? Gone, Options;

    internal Fenetre(Config config, Action save)
    {
        (this.config, this.save) = (config, save);
        (Title, WindowStyle, ResizeMode, Background) = ("Benne", WindowStyle.None, ResizeMode.NoResize, Night);
        (ShowInTaskbar, Topmost, Left, Top, Width, Height) = (false, true, -5000, -5000, 1280, 720);
        (FontFamily, Foreground, AllowDrop) = (new FontFamily("Segoe UI"), Brushes.White, true);
        var root = new Grid { ClipToBounds = true, Background = Night };
        foreach (var part in new UIElement[] { total, cases, pile, top, info, row, choice, tag }) root.Children.Add(part);
        Content = root;
        RenderOptions.SetBitmapScalingMode(cases, BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(pile, BitmapScalingMode.Linear);
        handle = new WindowInteropHelper(this).EnsureHandle();
        Deactivated += (_, _) => { if (!Held && !busy && !Soi.Capture) Leave(); };
        Closing += (_, e) => { e.Cancel = true; Leave(); };
        MouseRightButtonUp += (_, _) => Options?.Invoke();
    }

    // ——— Ouvrir, fermer ———

    private double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;
    private double Wide => ActualWidth;
    private double High => ActualHeight;

    internal void Come()
    {
        origin = -1;
        if (!Soi.Capture)
        {
            var (x, y) = Fenetres.Cursor();
            var (full, work) = Fenetres.ScreenOf(x, y);
            // Le sol, c'est la barre : celle de Manège si elle est là, sinon celle de Windows.
            var floor = work.Bottom;
            if (full.Left == 0 && full.Top == 0 && FindWindow(null, "Manège") is var bar && bar != IntPtr.Zero && IsWindowVisible(bar)) floor = Math.Min(floor, full.Bottom - (int)Math.Round(48 * GetDpiForWindow(bar) / 96.0));
            Fenetres.Place(handle, full.Left, full.Top, full.Width, floor - full.Top);
            // Cliquée dans la barre : tout sort de l'endroit du clic.
            if (y > floor - 10) origin = (x - full.Left) / Scale;
        }
        (leaving, filter, note) = (false, null, null);
        Show();
        UpdateLayout();
        (fall.Width, fall.Height) = (Wide, High);
        if (origin < 0) origin = Wide / 2;
        if (!Soi.Capture) { Fenetres.KeepOnTop(handle); Fenetres.Show(handle); Activate(); }
        _ = See(Vue.Corbeille);
        _ = Measure();
    }

    // Tout retourne dans la poubelle, puis la fenêtre s'en va.
    internal async void Leave()
    {
        if (!IsVisible || leaving) return;
        leaving = true;
        round++;
        LetGo(true);
        tag.Visibility = Visibility.Collapsed;
        foreach (var b in fall.All) (b.Held, b.Hand, b.Above, b.Arrived, b.Goal) = (true, null, null, null, (origin, High + 20, b.Turn + 1, 0.12));
        Run();
        if (SystemParameters.ClientAreaAnimation && fall.All.Count > 0) await Task.Delay(230);
        Stop();
        Hide();
        leaving = false;
        Clear();
        (icons, thrown) = ([], []);
        Gone?.Invoke();
    }

    private void Clear()
    {
        fall.Clear();
        pile.Clear();
        places.Clear();
        cases.Children.Clear();
        (picked, press) = (null, null);
        choice.Visibility = Visibility.Collapsed;
    }

    // ——— Les trois vues ———

    internal async Task See(Vue to)
    {
        var now = ++round;
        (view, asking, read) = (to, false, false);
        Clear();
        Words();
        if (to == Vue.Corbeille)
        {
            var found = await Task.Run(Corbeille.Read);
            if (now != round) return;
            (thrown, read) = (found, true);
            Words();
            await Out(Shown().Take(Most).ToList(), now);
        }
        else if (to == Vue.Ecran)
        {
            var found = await Sta(() => Ecran.Find(config.Gardes));
            var pictures = await Task.WhenAll(found.Select(i => Task.Run(() => ImageService.ShellIcon(Ecran.LogoOf(i.Path), 256))));
            if (now != round) return;
            icons = found;
            for (var i = 0; i < found.Count; i++) places[found[i]] = new Case { Picture = pictures[i] };
            Arrange();
            Words();
            foreach (var i in icons.Where(i => i.Kept is not null).ToList())
            {
                Launch(Body(i));
                await Task.Delay(45);
                if (now != round) return;
            }
        }
        else
        {
            if (!config.Seen) { config.Seen = true; save(); }
            foreach (var r in reserves.Where(r => r.Size >= Worth).ToList())
            {
                if (!fall.All.Exists(b => b.Tag == r)) Launch(Ball(r));
                await Task.Delay(55);
                if (now != round) return;
            }
        }
    }

    private IEnumerable<Jete> Shown() => filter is { } f ? thrown.Where(j => j.Sort == f) : thrown;

    // Chaque image se lit en arrière-plan, et l'objet sort dès qu'il est prêt.
    private async Task Out(List<Jete> list, int now)
    {
        var area = list.Sum(j => SizeOf(j) is var s ? s.W * s.H : 0);
        var k = Math.Min(Math.Clamp(Math.Sqrt(Wide * High) / 1050, 0.6, 1.3), Math.Sqrt(0.42 * Wide * High / Math.Max(1, area)));
        var most = (int)(260 * k * Scale);
        var ready = list.ConvertAll(j => Task.Run(() => Picture(j, most)));
        for (var i = 0; i < list.Count; i++)
        {
            var image = await ready[i];
            if (now != round) return;
            Launch(Body(list[i], image, k));
            await Task.Delay(Math.Min(45, 1400 / list.Count));
            if (now != round) return;
        }
    }

    private static (double W, double H) SizeOf(Jete j) => j.Sort is Sorte.Photos or Sorte.Vidéos ? (220, 150) : j.Sort == Sorte.Applis || j.Kind == "dossier" ? (104, 104) : (96, 124);

    private static BitmapSource? Picture(Jete j, int most)
    {
        if (j.Sort == Sorte.Photos) return Images.Photo(j.Real, most) ?? ImageService.ShellIcon(j.Real, 256);
        return j.Sort == Sorte.Autres && j.Kind != "dossier" ? null : ImageService.ShellIcon(j.Real, 256);
    }

    private Corps Body(Jete j, BitmapSource? image, double k)
    {
        // Une photo garde sa forme ; une vidéo sans aperçu reste une icône.
        var photo = image is not null && (j.Sort == Sorte.Photos || j.Sort == Sorte.Vidéos && image.PixelWidth != image.PixelHeight);
        var (w, h) = photo ? (150 * k * Math.Clamp((double)image!.PixelWidth / image.PixelHeight, 0.6, 1.7), 150 * k) : image is not null ? (104 * k, 104 * k) : (96 * k, 124 * k);
        return Make(new Corps(w, h), j, dc =>
        {
            if (photo) Images.DrawPhoto(dc, image!, w, h, j.Sort == Sorte.Vidéos);
            else if (image is not null) dc.DrawImage(image, new Rect(-w / 2, -h / 2, w, h));
            else Images.DrawSheet(dc, j.Kind.Length > 0 ? j.Kind : "?", w, h);
        });
    }

    private Corps Body(Icone i)
    {
        var side = 72 * Math.Clamp(Math.Sqrt(Wide * High) / 1050, 0.8, 1.3);
        var image = places[i].Picture;
        return Make(new Corps(side, side), i, dc => { if (image is not null) dc.DrawImage(image, new Rect(-side / 2, -side / 2, side, side)); else Images.DrawSheet(dc, "?", side, side); });
    }

    private Corps Ball(Reserve r)
    {
        // La surface suit la taille : deux fois plus de fichiers, deux fois plus de place.
        var most = Math.Max(10_000_000_000, reserves.Max(x => x.Size));
        var radius = Math.Max(24, Math.Sqrt(r.Size / (double)most) * High * 0.215);
        return Make(new Corps(radius), r, dc => Images.DrawBall(dc, radius, r.Tone, Logo(r), r.Name, Large(r.Size)));
    }

    private readonly Dictionary<string, BitmapSource?> logos = [];

    // Le logo vient du raccourci de l'appli.
    private BitmapSource? Logo(Reserve r)
    {
        if (logos.TryGetValue(r.Name, out var known)) return known;
        BitmapSource? found = null;
        string[] names = r.Name switch
        {
            "Temporaire" => [], "Opera GX" => ["Navigateur Opera GX", "Opera GX Browser", "Opera GX"], "Opera" => ["Navigateur Opera", "Opera Browser", "Opera"],
            "Chrome" => ["Google Chrome"], "Edge" => ["Microsoft Edge"], "Carte graphique" => ["NVIDIA App", "NVIDIA", "AMD Software"], "Roblox" => ["Roblox Player"], _ => [r.Name]
        };
        var look = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 2 };
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            try
            {
                if (names.Length == 0 || found is not null) break;
                if (Directory.EnumerateFiles(Environment.GetFolderPath(folder), "*.lnk", look).FirstOrDefault(f => names.Contains(Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase)) is { } link) found = ImageService.ShellIcon(link, 256);
            }
            catch { }
        return logos[r.Name] = found;
    }

    private static Corps Make(Corps b, object what, Action<DrawingContext> draw)
    {
        (b.Tag, b.Picture) = (what, new DrawingVisual { Transform = new MatrixTransform() });
        using (var dc = b.Picture.RenderOpen()) draw(dc);
        return b;
    }

    private void Enter(Corps b) { Put(b); fall.Add(b); pile.Add(b.Picture); Run(); }

    // Il jaillit de la poubelle.
    private void Launch(Corps b)
    {
        (b.X, b.Y, b.Ghost) = (Math.Clamp(origin, b.Reach, Math.Max(b.Reach, Wide - b.Reach)), High + b.Reach * 0.7, true);
        b.SpeedY = -Math.Sqrt(2 * Chute.Gravity * High * (0.45 + dice.NextDouble() * 0.35));
        // Vers le milieu de l'écran, où qu'elle soit dans la barre.
        var to = Wide * (0.08 + dice.NextDouble() * 0.84);
        (b.SpeedX, b.Spin) = ((to - b.X) / 1.05, (dice.NextDouble() - 0.5) * 2.4);
        if (!SystemParameters.ClientAreaAnimation) (b.X, b.Y, b.Ghost, b.SpeedX, b.SpeedY, b.Spin) = (to, High * 0.4, false, 0, 0, 0);
        Enter(b);
    }

    // ——— Le mouvement ———

    private void Run()
    {
        (quiet, pace) = (0, 100);
        if (running) return;
        (running, last) = (true, default);
        CompositionTarget.Rendering += Frame;
    }

    private void Stop()
    {
        if (running) CompositionTarget.Rendering -= Frame;
        running = false;
    }

    internal bool Moving => running;

    private void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == last) return;
        var dt = last == default ? 0.008 : Math.Min(0.034, (now - last).TotalSeconds);
        last = now;
        if (!Advance(dt)) Stop();
    }

    private bool Advance(double dt)
    {
        left += dt;
        // Une image peut tomber entre deux pas : la vitesse reste alors celle du pas d'avant.
        while (left >= 1 / 120.0) { pace = fall.Step(1 / 120.0); left -= 1 / 120.0; }
        var speed = pace;
        foreach (var b in fall.All.ToList())
        {
            if (b.Goal is { } g)
            {
                var k = 1 - Math.Pow(0.0005, dt);
                (b.X, b.Y, b.Turn, b.Scale) = (b.X + (g.X - b.X) * k, b.Y + (g.Y - b.Y) * k, b.Turn + (g.Turn - b.Turn) * k, b.Scale + (g.Scale - b.Scale) * k);
                var far = Math.Sqrt((g.X - b.X) * (g.X - b.X) + (g.Y - b.Y) * (g.Y - b.Y));
                speed = Math.Max(speed, far * 3 + Math.Abs(g.Scale - b.Scale) * 200);
                if (far < 10 && b.Arrived is { } done) { (b.Arrived, b.Goal) = (null, null); done(); continue; }
            }
            if (b.Going)
            {
                (b.Fade, b.Scale) = (b.Fade - dt / 0.15, b.Scale + dt * 1.6);
                speed = 100;
                if (b.Fade <= 0) { Away(b); continue; }
            }
            // Parti par le haut, ou tombé par le sol ouvert.
            if (b.Above is not null && b.Y < -b.Reach || b.Y > High + 500 && !b.Ghost && !b.Held) { Away(b); continue; }
            Put(b);
        }
        quiet = speed < 9 ? quiet + dt : 0;
        if (quiet < 0.4) return true;
        foreach (var b in fall.All) (b.SpeedX, b.SpeedY, b.Spin) = (0, 0, 0);
        return false;
    }

    private void Away(Corps b) { fall.All.Remove(b); pile.Remove(b.Picture); if (picked == b) picked = null; }

    private void Put(Corps b)
    {
        var m = Matrix.Identity;
        m.Scale(b.Scale, b.Scale);
        // Le texte d'une balle reste droit.
        if (b.Round == 0) m.Rotate(b.Turn * 180 / Math.PI);
        m.Translate(b.X, b.Y);
        ((MatrixTransform)b.Picture.Transform).Matrix = m;
        var shown = Math.Max(0, b.Fade) * (picked is not null && b != picked ? 0.13 : 1);
        if (b.Picture.Opacity != shown) b.Picture.Opacity = shown;
    }

    // ——— La corbeille ———

    private void Pick(Corps b)
    {
        LetGo();
        if (b.Tag is not Jete j) return;
        (picked, b.Held, b.Hand) = (b, true, null);
        pile.Front(b.Picture);
        var k = Math.Min(2.1, Math.Min(High * 0.42 / (2 * b.HalfH), Wide * 0.5 / (2 * b.HalfW)));
        b.Goal = (Wide / 2, High * 0.36, 0, k);
        Choose(j, b, false);
        choice.Margin = new(0, High * 0.36 + b.HalfH * k + 16, 0, 0);
        choice.Visibility = Visibility.Visible;
        tag.Visibility = Visibility.Collapsed;
        // En grand, on relit la photo plus nette.
        if (j.Sort == Sorte.Photos) _ = Sharpen();
        Run();

        async Task Sharpen()
        {
            var most = (int)(2 * Math.Max(b.HalfW, b.HalfH) * k * Scale);
            if (await Task.Run(() => Images.Photo(j.Real, most)) is not { } image || picked != b) return;
            using var dc = b.Picture.RenderOpen();
            Images.DrawPhoto(dc, image, 2 * b.HalfW, 2 * b.HalfH, false);
        }
    }

    private void LetGo(bool quietly = false)
    {
        choice.Visibility = Visibility.Collapsed;
        if (picked is not { } b) return;
        picked = null;
        if (quietly) return;
        (b.Held, b.Goal, b.Scale, b.SpeedX, b.SpeedY, b.Spin, b.Ghost) = (false, null, 1, 0, 0, 0, false);
        Run();
    }

    // Lancé vers le haut : il repart là où il était. Le fichier bouge tout de suite, l'image suit.
    private async Task Return(Corps b)
    {
        if (b.Tag is not Jete j || b.Above is not null) return;
        choice.Visibility = Visibility.Collapsed;
        if (picked == b) picked = null;
        (b.Held, b.Goal, b.Above) = (false, null, () => { });
        b.SpeedY = -Math.Max(2100, Math.Sqrt(2 * Chute.Gravity * (b.Y + b.Reach * 2)) * 1.1);
        thrown.Remove(j);
        Words();
        Run();
        var now = round;
        if (await Task.Run(() => Corbeille.Restore(j)) is not null) { Corbeille.Told(); return; }
        if (now != round) return;
        // Impossible : il retombe dans le tas.
        thrown.Add(j);
        b.Above = null;
        if (!fall.All.Contains(b)) { (b.Y, b.SpeedX, b.SpeedY, b.Scale) = (-b.Reach, 0, 0, 1); Enter(b); }
        Say($"{j.Name} n’a pas pu être remis à sa place. Il est toujours dans la corbeille.");
    }

    private async Task Destroy(Corps b)
    {
        if (b.Tag is not Jete j) return;
        choice.Visibility = Visibility.Collapsed;
        (picked, b.Held, b.Goal, b.Going) = (null, true, null, true);
        thrown.Remove(j);
        Words();
        Run();
        var now = round;
        var gone = await Task.Run(() => Corbeille.Destroy(j));
        Corbeille.Told();
        if (gone || now != round) return;
        thrown.Add(j);
        Say($"{j.Name} est encore utilisé par une appli : il reste dans la corbeille.");
    }

    // Le sol s'ouvre et tout tombe.
    private async Task EmptyBin()
    {
        var all = Shown().ToList();
        var now = round;
        (asking, fall.Floor) = (false, false);
        LetGo();
        thrown = [.. thrown.Except(all)];
        foreach (var b in fall.All) (b.Hand, b.SpeedY, b.Ghost) = (null, b.SpeedY - 200 - dice.Next(250), false);
        Words();
        Run();
        var stuck = await Task.Run(() => all.Count(j => !Corbeille.Destroy(j)));
        Corbeille.Told();
        if (SystemParameters.ClientAreaAnimation) await Task.Delay(900);
        if (now != round || !IsVisible || leaving) return;
        filter = null;
        if (stuck > 0) note = stuck > 1 ? $"{stuck} fichiers sont encore utilisés : ils restent dans la corbeille." : "Un fichier est encore utilisé : il reste dans la corbeille.";
        await See(Vue.Corbeille);
    }

    protected override async void OnDrop(DragEventArgs e)
    {
        e.Handled = true;
        if (busy || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        busy = true;
        try { await Sta(() => Jeter.ToBin(files, handle)); }
        finally { busy = false; }
        (filter, note) = (null, null);
        Activate();
        await See(Vue.Corbeille);
    }

    // Jamais « déplacer » : l'explorateur croirait devoir effacer le fichier lui-même.
    protected override void OnDragOver(DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
    }

    // ——— L'écran ———

    private async Task TakeOff(List<Icone> list)
    {
        if (busy) return;
        busy = true;
        var now = round;
        try
        {
            // D'abord celles de la personne ; celles de tous les comptes demandent l'accord de Windows, une seule fois pour toutes.
            foreach (var part in new[] { list.Where(i => !i.Shared).ToList(), list.Where(i => i.Shared).ToList() })
            {
                if (part.Count == 0) continue;
                var gone = await Sta(() => Ecran.Remove(part, config.Gardes, save, handle));
                if (now != round) return;
                var stayed = part.Except(gone).ToList();
                if (stayed.Count > 0) Say(stayed.Count > 1 ? $"{stayed.Count} applis sont restées : Windows n’a pas donné son accord." : $"{stayed[0].Name} est restée : Windows n’a pas donné son accord.");
                foreach (var i in gone)
                {
                    var c = places[i];
                    c.Set(false);
                    var b = Body(i);
                    (b.X, b.Y, b.Spin, b.SpeedX) = (c.X, c.Y, (dice.NextDouble() - 0.5) * 5, (dice.NextDouble() - 0.5) * 160);
                    Enter(b);
                    Words();
                    if (gone.Count > 1) await Task.Delay(60);
                    if (now != round) return;
                }
            }
        }
        finally { busy = false; if (IsVisible && !leaving && !Soi.Capture) Activate(); }
    }

    private void PutBack(Corps b)
    {
        if (b.Tag is not Icone i || b.Held || busy) return;
        if (!Ecran.PutBack(i, config.Gardes, save)) { Say($"{i.Name} n’a pas pu revenir sur l’écran. Elle est toujours gardée ici."); return; }
        var c = places[i];
        (b.Held, b.Hand, b.Goal) = (true, null, (c.X, c.Y, 0, c.Side / (2 * b.HalfW)));
        b.Arrived = () => { Away(b); c.Set(true); };
        Words();
        Run();
    }

    // ——— Le cache ———

    private async Task Measure()
    {
        var fresh = await Task.Run(Cache.All);
        reserves = fresh;
        await Task.WhenAll(fresh.Select(async r =>
        {
            await Task.Run(() => Cache.Measure(r));
            if (reserves != fresh || view != Vue.Cache || !IsVisible || leaving) return;
            Words();
            if (r.Size >= Worth && !fall.All.Exists(b => b.Tag == r)) Launch(Ball(r));
        }));
    }

    private async Task Burst(Corps b)
    {
        if (b.Tag is not Reserve r || b.Going) return;
        if (r.Busy) { b.SpeedY -= 420; Run(); Say($"{r.Name} est ouvert. Ferme-le, puis reclique sur sa balle."); return; }
        var now = round;
        (b.Held, b.Going) = (true, true);
        Run();
        r.Size = 0;
        Words();
        var won = await Task.Run(() => Cache.Empty(r));
        if (now != round) return;
        // Ce qui sert en ce moment ne peut pas partir : il en reste une plus petite balle.
        if (r.Size >= Worth) Launch(Ball(r));
        Say(r.Size >= Worth ? $"{Large(won)} de gagnés. Le reste sert en ce moment." : $"{Large(won)} de gagnés.");
    }

    private async Task BurstAll()
    {
        var all = fall.All.Where(b => b.Tag is Reserve && !b.Going).ToList();
        var open = all.Where(b => ((Reserve)b.Tag).Busy).ToList();
        var names = open.ConvertAll(b => ((Reserve)b.Tag).Name);
        var (now, before, jobs) = (round, reserves.Sum(r => r.Size), new List<Task>());
        foreach (var b in all.Except(open)) { jobs.Add(Burst(b)); await Task.Delay(90); }
        await Task.WhenAll(jobs);
        if (now != round) return;
        var won = Large(Math.Max(0, before - reserves.Sum(r => r.Size)));
        Say($"{won} de gagnés. " + names.Count switch { 0 => "", 1 => $"{names[0]} est ouvert : sa balle est restée.", _ => $"{string.Join(", ", names[..^1])} et {names[^1]} sont ouverts : leurs balles sont restées." });
    }

    // ——— La souris ———

    private static bool OnWord(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d is Button) return true;
        return false;
    }

    private Corps? Under(Point p) => fall.All.FindLast(b => b is { Held: false, Going: false, Above: null } && b.Contains(p));

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (leaving || OnWord(e.OriginalSource) || !Down(e.GetPosition(this))) return;
        e.Handled = true;
        if (press is not null) CaptureMouse();
    }

    internal bool Down(Point p)
    {
        if (picked is not null) { LetGo(); return true; }
        if (Under(p) is not { } b) return false;
        press = (b, p, new Vector(b.X - p.X, b.Y - p.Y), [], false);
        return true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (press is null && picked is null && !leaving && !OnWord(e.OriginalSource) && Under(p) is { } b)
        {
            tag.Text = b.Tag switch { Jete j => $"{j.Name}, {Large(j.Size)}", Icone i => $"{i.Name}, {(i.Last is { } l ? Ago(l) : "date inconnue")}", Reserve r => $"{r.Name}, {Large(r.Size)}", _ => "" };
            tag.Visibility = Visibility.Visible;
            tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            tag.Margin = new(Math.Max(0, Math.Min(Wide - tag.DesiredSize.Width - 6, p.X + 14)), Math.Max(0, p.Y - 40), 0, 0);
            Cursor = Cursors.Hand;
        }
        else { tag.Visibility = Visibility.Collapsed; Cursor = null; }
        Move(p, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    }

    internal void Move(Point p, double at)
    {
        if (press is not { } now || !now.Moved && (p - now.From).Length < 6) return;
        press = now with { Moved = true };
        (now.Body.Ghost, now.Body.Hand) = (false, p + now.Grab);
        now.Trail.Add((at, p));
        if (now.Trail.Count > 6) now.Trail.RemoveAt(0);
        Run();
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (press is null) return;
        e.Handled = true;
        Up(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        ReleaseMouseCapture();
    }

    internal void Up(double at)
    {
        if (press is not { } now) return;
        press = null;
        var b = now.Body;
        b.Hand = null;
        if (!now.Moved) { Click(b); return; }
        (b.SpeedX, b.SpeedY) = (0, 0);
        // Tenu immobile avant d'être lâché, il tombe tout droit. Sinon, il garde l'élan de la main.
        if (now.Trail.Count > 1 && at - now.Trail[^1].At < 0.09)
        {
            var (a, z) = (now.Trail[0], now.Trail[^1]);
            var t = Math.Max(0.016, z.At - a.At);
            (b.SpeedX, b.SpeedY) = (Math.Clamp((z.P.X - a.P.X) / t, -3000, 3000), Math.Clamp((z.P.Y - a.P.Y) / t, -3400, 3000));
        }
        var peak = b.Y - (b.SpeedY < 0 ? b.SpeedY * b.SpeedY / (2 * Chute.Gravity) : 0);
        if (view == Vue.Corbeille && peak < -b.Reach * 0.4) _ = Return(b);
        else if (view == Vue.Ecran && peak < High * 0.42) PutBack(b);
        Run();
    }

    private void Click(Corps b)
    {
        note = null;
        if (view == Vue.Corbeille) Pick(b);
        else if (view == Vue.Ecran) PutBack(b);
        else _ = Burst(b);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (press is not { } now) return;
        now.Body.Hand = null;
        press = null;
        Run();
    }

    protected override void OnMouseLeave(MouseEventArgs e) => tag.Visibility = Visibility.Collapsed;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (picked is not null) LetGo();
        else if (asking) { asking = false; Words(); }
        else Leave();
    }

    // Les raccourcis et la corbeille de Windows se lisent dans un fil à part, fait pour eux.
    private static Task<T> Sta<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>();
        var thread = new Thread(() => { try { done.SetResult(work()); } catch (Exception x) { done.SetException(x); } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? kind, string title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
}

// Les objets, chacun déjà dessiné : les bouger ne redessine rien.
internal sealed class Pile : FrameworkElement
{
    private readonly VisualCollection children;
    internal Pile() { children = new VisualCollection(this); IsHitTestVisible = false; }
    internal void Add(Visual v) => children.Add(v);
    internal void Remove(Visual v) => children.Remove(v);
    internal void Front(Visual v) { children.Remove(v); children.Add(v); }
    internal void Clear() => children.Clear();
    protected override int VisualChildrenCount => children.Count;
    protected override Visual GetVisualChild(int index) => children[index];
}
