using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vitrine.Models;
using Vitrine.Services;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Vitrine;

// Pas de fenêtre principale : juste des widgets sur le bureau et une icône près de l'horloge.
public partial class App : Application
{
    private static Mutex? singleInstance;
    private readonly List<WidgetWindow> windows = [];
    private Forms.NotifyIcon? tray;
    private HotkeyService? hotkey;
    private bool quitting;
    private bool sessionEnding;
    private int quickLosses;

    internal WidgetBoard Board { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        // Des petits widgets presque immobiles : sans la carte graphique, Vitrine prend deux fois moins de mémoire.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        base.OnStartup(e);
        singleInstance = new Mutex(true, "Vitrine-Widgets-Soukoumi", out var isNew);
        var updated = e.Args.Contains(UpdateService.Argument);
        // Après une mise à jour, l'ancienne version finit de se fermer.
        if (!isNew && updated)
            try { isNew = singleInstance.WaitOne(TimeSpan.FromSeconds(20)); } catch (AbandonedMutexException) { isNew = true; }
        var asked = e.Args.Length >= 2 && e.Args[0] == ShellMenu.Argument ? e.Args[1] : null;
        if (!isNew && !Store.Capture)
        {
            if (asked is not null) ShellMenu.Send(asked);
            Shutdown();
            return;
        }

        StartupService.WaitForDesktop(icons: e.Args.Contains("--autostart"));
        Board = Store.Capture ? new WidgetBoard() : Store.Load();
        // Version 2 : les widgets sont devant les icônes et toujours cliquables, sans raccourci clavier.
        if (Board.Version < 2)
        {
            Board.BehindIcons = false;
            Board.Version = 2;
            Save();
        }
        // Version 4 : les icônes du bureau redeviennent celles de Windows.
        var rearrange = Board.Version < 4;
        if (rearrange)
        {
            Board.Widgets.RemoveAll(c => c.IsDesktopIcon);
            Board.Version = 4;
            DesktopIcons.Show(true);
            Save();
        }
        var resized = new HashSet<WidgetConfig>();
        // Version 5 : les groupes retrouvent leur taille normale.
        if (Board.Version < 5)
        {
            foreach (var config in Board.Widgets.Where(c => c.Type == "group" && c.Size == "XS"))
            {
                config.Size = "M";
                resized.Add(config);
            }
            Board.Version = 5;
            Save();
        }
        DesktopPin.BehindIcons = Board.BehindIcons;
        try { StartupService.MigrateOldEntry(); } catch { }
        if (!Board.FirstRunDone)
        {
            Board.Widgets.AddRange(DefaultWidgets());
            Board.FirstRunDone = true;
            Save();
            try { StartupService.SetEnabled(true); } catch { }
        }
        if (Store.Capture)
        {
            _ = CaptureAsync();
            return;
        }
        Adopt();
        foreach (var config in Board.Widgets.ToList())
            if (rearrange || resized.Contains(config)) OpenSnapped(config);
            else Open(config);
        Save(); // Masque les raccourcis déjà rangés dans un groupe.
        if (Board.HiddenByVitrine.Count > 0) DesktopIcons.Refresh();
        FollowDesktop();
        _ = UncoverAsync();
        CreateTray();
        try { ShellMenu.Register(); } catch { }
        ShellMenu.Listen(AddFromDesktop);
        if (asked is not null) AddFromDesktop(asked);
        iconDrag.Tick += (_, _) => WatchIconDrag();
        // Le suivi ne tourne que pendant un appui : le reste du temps, Vitrine dort.
        DesktopIcons.OnPress(before => Dispatcher.InvokeAsync(() =>
        {
            lastUp = before;
            if (iconDrag.IsEnabled) return;
            wasDown = false;
            iconDrag.Start();
            WatchIconDrag();
        }, System.Windows.Threading.DispatcherPriority.Input));
        StartupService.Quicken();
        UpdateService.CleanUp();
        if (updated) tray?.ShowBalloonTip(5000, "Vitrine est à jour", "Tu as les dernières nouveautés.", Forms.ToolTipIcon.None);
        else if (Board.AutoUpdate) CheckForUpdate();
        hotkey = new HotkeyService(() => Peek(!DesktopPin.Peeking));
        if (!e.Args.Contains("--autostart") && asked is null && !Board.Locked) Peek(true);
        tidy.Tick += (_, _) =>
        {
            if (grid is { IsVisible: true }) return;
            tidy.Stop();
            // Même caché, le quadrillage garde une image de tout l'écran.
            grid?.Close();
            grid = null;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        };
        tidy.Start();
    }

    // Un moment après le dernier changement, ce qui n'a servi qu'à le faire est rendu au PC.
    private readonly System.Windows.Threading.DispatcherTimer tidy = new() { Interval = TimeSpan.FromSeconds(20) };

    private async void CheckForUpdate()
    {
        if (!await UpdateService.RunAsync() || quitting) return;
        // Les icônes rangées dans un groupe restent masquées : la nouvelle version les reprend.
        quitting = sessionEnding = true;
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        quitting = sessionEnding = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (tray is not null) { tray.Visible = false; tray.Dispose(); }
        hotkey?.Dispose();
        // Sans Vitrine, plus de groupes : les raccourcis rangés dedans reviennent sur le bureau.
        if (!sessionEnding && !Store.Capture) 
        {
            foreach (var path in Board.HiddenByVitrine) DesktopIcons.SetHidden(path, false);
            var places = PlacesOf(Board.HiddenByVitrine);
            for (var tries = 0; tries < 10 && places.Count > 0; tries++)
            {
                Thread.Sleep(200);
                places = PlacesOf(DesktopIcons.Place(places));
            }
        }
        base.OnExit(e);
    }

    internal void Save()
    {
        HideGrouped();
        Store.Save(Board);
        if (Store.Capture) return;
        tidy.Stop();
        tidy.Start();
    }

    private WidgetWindow Open(WidgetConfig config)
    {
        KeepOnScreen(config);
        var window = new WidgetWindow(config);
        windows.Add(window);
        // Si Windows détruit le widget (l'explorateur redémarre par exemple), on le remet.
        window.Closed += (_, _) =>
        {
            windows.Remove(window);
            if (window.Removing || quitting || Store.Capture) return;
            // Si Windows détruit les widgets juste après les avoir posés derrière les icônes,
            // on arrête ce mode pour cette session au lieu de les perdre.
            if (DesktopPin.BehindIcons && DateTime.Now - window.Opened < TimeSpan.FromSeconds(15) && ++quickLosses >= 3)
                DesktopPin.BehindIcons = false;
            Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(2500);
                if (!quitting && Board.Widgets.Contains(config) && windows.All(w => w.Config != config)) Open(config);
            });
        };
        window.Show();
        return window;
    }

    internal void AddWidget(string type, Point? near, string? style = null)
    {
        var area = SystemParameters.WorkArea;
        var position = near ?? new Point(area.Left + area.Width / 2 - 160 + Random.Shared.Next(60), area.Top + area.Height / 2 - 140 + Random.Shared.Next(60));
        var config = new WidgetConfig { Type = type, X = position.X, Y = position.Y };
        if (style is not null) Widgets.SetStyle(config, style);
        Board.Widgets.Add(config);
        Save();
        OpenSnapped(config);
    }

    internal void Duplicate(WidgetConfig source)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<WidgetConfig>(System.Text.Json.JsonSerializer.Serialize(source))!;
        copy.Id = Guid.NewGuid().ToString("N");
        copy.X += 40;
        copy.Y += 40;
        Board.Widgets.Add(copy);
        Save();
        OpenSnapped(copy);
    }

    // ---------- Icônes du bureau ----------

    private readonly System.Windows.Threading.DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private List<FileSystemWatcher> watchers = [];
    private Dictionary<WidgetConfig, string> present = [];

    // Les groupes suivent le bureau : une appli enlevée en sort, une appli revenue reprend sa place.
    private void FollowDesktop()
    {
        present = Present();
        // Une mise à jour efface puis recrée son raccourci : on attend que ça se calme.
        settle.Tick += (_, _) =>
        {
            if (windows.Any(w => w.IsDragging)) return;
            settle.Stop();
            Adopt();
            Save();
            var now = Present();
            foreach (var window in windows.Where(w => now.TryGetValue(w.Config, out var after) && present.TryGetValue(w.Config, out var before) && after != before).ToList()) window.Rebuild();
            present = now;
            _ = UncoverAsync();
        };
        watchers = DesktopIcons.Watch(() => Dispatcher.BeginInvoke(() => { settle.Stop(); settle.Start(); }));
    }

    private Dictionary<WidgetConfig, string> Present() => Board.Widgets.Where(c => c.Type is "group" or "shortcut")
        .ToDictionary(c => c, c => string.Join('|', (c.Target is { } one ? c.Targets.Append(one) : c.Targets).Where(t => !DesktopIcons.Gone(t))));

    private void Adopt()
    {
        foreach (var config in Board.Widgets)
        {
            for (var i = 0; i < config.Targets.Count; i++)
                if (DesktopIcons.Moved(config.Targets[i]) is { } place && !config.Targets.Contains(place, StringComparer.OrdinalIgnoreCase)) config.Targets[i] = place;
            if (config.Target is { } target && DesktopIcons.Moved(target) is { } other) config.Target = other;
        }
    }

    private readonly System.Windows.Threading.DispatcherTimer iconDrag = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private Point lastUp;
    private IconDropZone? dropZone;
    private Point? pressed;
    private DateTime released;
    private Dictionary<string, Rect> icons = [];
    private DateTime iconsRead;

    // Les icônes du bureau que Vitrine remplace : celles des groupes et celles des raccourcis.
    // Un raccourci choisi dans le menu Démarrer remplace aussi l'icône du même nom sur le bureau.
    internal static HashSet<string> Replaced(IEnumerable<WidgetConfig> widgets) => widgets
        .SelectMany(c => c.Type == "group" ? c.Targets : c is { Type: "shortcut", Target: { } one }
            ? DesktopIcons.OnDesktop(one) ? [one] : DesktopIcons.Folders.Select(f => Path.Combine(f, Path.GetFileName(one))).Where(File.Exists) : [])
        .Where(DesktopIcons.IsDesktopApp).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Comme sur téléphone, une appli rangée dans un groupe ou devenue un raccourci n'est plus sur le bureau.
    private void HideGrouped()
    {
        if (Store.Capture) return;
        var grouped = Replaced(Board.Widgets);
        var entering = grouped.Where(path => !DesktopIcons.IsHidden(path)).ToList();
        if (entering.Count > 0)
        {
            var places = DesktopIcons.Positions();
            foreach (var path in entering)
                if (places.TryGetValue(path, out var at)) Board.IconPlaces[path] = [at.X, at.Y];
        }
        var leaving = Board.HiddenByVitrine.Where(path => !grouped.Contains(path) && DesktopIcons.SetHidden(path, false)).ToList();
        Board.HiddenByVitrine.RemoveAll(leaving.Contains);
        if (leaving.Count > 0) _ = PutBackAsync(leaving);
        foreach (var path in grouped)
            if (DesktopIcons.SetHidden(path, true) && !Board.HiddenByVitrine.Contains(path, StringComparer.OrdinalIgnoreCase))
                Board.HiddenByVitrine.Add(path);
    }

    private Dictionary<string, double[]> PlacesOf(IEnumerable<string> paths) =>
        paths.Where(Board.IconPlaces.ContainsKey).ToDictionary(p => p, p => Board.IconPlaces[p], StringComparer.OrdinalIgnoreCase);

    // Windows met un instant à réafficher les icônes : on attend qu'elles soient là pour les replacer.
    private async Task PutBackAsync(List<string> paths)
    {
        var places = PlacesOf(paths);
        for (var tries = 0; tries < 20 && places.Count > 0; tries++)
        {
            await Task.Delay(250);
            foreach (var back in places.Keys.Where(p => Board.HiddenByVitrine.Contains(p)).ToList()) places.Remove(back); // Déjà regroupée.
            if (places.Count == 0) break;
            places = PlacesOf(DesktopIcons.Place(places, Cards()).Where(places.ContainsKey));
        }
        iconsRead = DateTime.MinValue;
    }

    private List<Rect> Cards() => windows.Where(w => w.IsVisible).Select(w => CardOf(w, w.Left, w.Top)).ToList();

    private bool uncovering;

    // Windows pose les nouvelles applis dans la première case libre, sans voir les widgets : on sort celles qui sont dessous.
    private async Task UncoverAsync()
    {
        if (Store.Capture || Board.BehindIcons || uncovering) return;
        uncovering = true;
        try
        {
            // Windows met parfois un moment à montrer une nouvelle icône : on regarde plusieurs fois.
            for (var tries = 0; tries < 3 && !quitting; tries++)
            {
                await Task.Delay(1200);
                if (windows.Any(w => w.IsDragging) || DesktopIcons.MouseDown) continue;
                iconsRead = DateTime.MinValue;
                var cards = Cards();
                var under = Icons().Where(i => DesktopIcons.Under(i.Value, cards)).ToDictionary(i => i.Key, i => new[] { i.Value.X, i.Value.Y }, StringComparer.OrdinalIgnoreCase);
                if (under.Count == 0) continue;
                if (!DesktopIcons.AutoArranged) DesktopIcons.Place(under, cards);
                // Windows range les icônes tout seul : c'est le widget qui se pousse.
                else foreach (var window in windows.Where(w => w.IsVisible && under.Values.Any(p => DesktopIcons.Under(new Rect(p[0], p[1], DesktopIcons.IconSize, DesktopIcons.IconSize), [CardOf(w, w.Left, w.Top)]))).ToList()) SnapToGrid(window);
                iconsRead = DateTime.MinValue;
            }
        }
        finally { uncovering = false; }
    }

    internal void ReadIcons() => Icons();

    // Le dessin de chaque icône de Windows, sans son nom.
    private Dictionary<string, Rect> Icons()
    {
        // Demander les icônes à Windows prend un instant : jamais pendant un déplacement, sinon il saccade.
        if (Store.Capture || windows.Any(w => w.IsDragging) || DateTime.Now - iconsRead < TimeSpan.FromSeconds(2)) return icons;
        var size = DesktopIcons.IconSize;
        icons = DesktopIcons.Positions().Where(i => !Board.HiddenByVitrine.Contains(i.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(i => i.Key, i => new Rect(i.Value, new Size(size, size)), StringComparer.OrdinalIgnoreCase);
        iconsRead = DateTime.Now;
        return icons;
    }

    // Clic droit sur une appli, « Mettre en widget ».
    private void AddFromDesktop(string path)
    {
        var area = SystemParameters.WorkArea;
        var near = Icons().TryGetValue(path, out var icon) ? icon.TopLeft : new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
        var config = new WidgetConfig { Type = "shortcut", Target = path, X = near.X, Y = near.Y };
        Board.Widgets.Add(config);
        Save();
        OpenSnapped(config);
    }

    // L'icône de Windows qu'on traîne. La corbeille n'est pas un fichier : on ne la reconnaît que comme ça.
    private string? draggedIcon;

    internal string[] Dropped(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files
        ? files
        : draggedIcon is { } icon && DesktopIcons.IsSpecial(icon) && data.GetDataPresent("Shell IDList Array") ? [icon] : [];

    // Repère le moment où l'on traîne une icône de Windows, pour préparer les autres à la recevoir.
    private void WatchIconDrag()
    {
        // Un clic ailleurs range les coins.
        var down = DesktopIcons.MouseDown;
        if (down && !wasDown && selected is { IsMouseOver: false }) Select(null);
        wasDown = down;
        if (!DesktopIcons.MouseDown)
        {
            if (pressed is not null) released = DateTime.Now;
            pressed = null;
            // Un court délai, le temps que Windows livre l'icône lâchée.
            if (dropZone is not null && DateTime.Now - released > TimeSpan.FromMilliseconds(400))
            {
                dropZone.Close();
                dropZone = null;
            }
            if (dropZone is null) iconDrag.Stop();
            return;
        }
        var onDesktop = DesktopIcons.CursorOnDesktop(out var cursor);
        if (pressed is null)
        {
            pressed = onDesktop && !Board.Locked ? cursor : new Point(double.NaN, double.NaN);
            if (onDesktop)
            {
                // Relues à chaque appui : l'icône a pu être déplacée juste avant.
                iconsRead = DateTime.MinValue;
                Icons();
            }
            return;
        }
        if (dropZone is not null || double.IsNaN(pressed.Value.X) || (cursor - pressed.Value).Length < 6) return;
        var all = Icons();
        var start = pressed.Value;
        // Parti du vide : c'est la sélection multiple de Windows, on n'y touche pas.
        // Un geste très rapide a pu quitter l'icône avant qu'on le voie : on regarde aussi où était la souris juste avant.
        var dragged = all.FirstOrDefault(i => IconDropZone.Cell(i.Value, all.Values).Contains(start)).Key
            ?? all.FirstOrDefault(i => IconDropZone.Cell(i.Value, all.Values).Contains(lastUp)).Key;
        pressed = new Point(double.NaN, double.NaN);
        draggedIcon = dragged;
        if (dragged is null) return;
        // Glisser une appli sur la corbeille reste la façon de la jeter : elle n'est pas une cible.
        dropZone = new IconDropZone(all.Where(i => i.Key != DesktopIcons.RecycleBin && DesktopIcons.IsApp(i.Key) && i.Key != dragged).ToDictionary(i => i.Key, i => IconDropZone.Cell(i.Value, all.Values)), Dropped, GroupIcons);
        dropZone.Show();
    }

    // Une ou plusieurs icônes lâchées sur une autre : le groupe prend la place de celle-ci.
    private void GroupIcons(string target, string[] files)
    {
        var group = new WidgetConfig { Type = "group", Theme = "Verre" };
        group.Targets.AddRange(files.Prepend(target).Distinct(StringComparer.OrdinalIgnoreCase));
        if (Icons().TryGetValue(target, out var icon))
            (group.X, group.Y) = (icon.X + icon.Width / 2 - 75 - 18, icon.Y + icon.Height / 2 - 75 - 18);
        Board.Widgets.Add(group);
        Save();
        iconsRead = DateTime.MinValue;
        OpenSnapped(group);
    }

    // ---------- Groupes d'applis ----------

    private static bool Groupable(WidgetWindow w) => w.Config.Type == "shortcut" && w.Config.Target is not null;

    private WidgetWindow? hovered;

    private WidgetWindow? GroupTarget(WidgetWindow dragged)
    {
        if (!Groupable(dragged)) return null;
        var center = new Point(dragged.Left + dragged.ActualWidth / 2, dragged.Top + dragged.ActualHeight / 2);
        return windows.FirstOrDefault(w => w != dragged
            && (w.Config.Type == "group" || Groupable(w))
            && new Rect(w.Left + 18, w.Top + 18, Math.Max(0, w.ActualWidth - 36), Math.Max(0, w.ActualHeight - 36)).Contains(center));
    }

    // ---------- Quadrillage ----------

    private GridOverlay? grid;

    private static Rect CardOf(WidgetWindow w, double left, double top) => new(left + 18, top + 18, Math.Max(1, w.ActualWidth - 36), Math.Max(1, w.ActualHeight - 36));

    internal void DragUpdate(WidgetWindow dragged)
    {
        grid ??= new GridOverlay();
        if (!grid.IsVisible) grid.Show();
        var target = GroupTarget(dragged);
        if (target != hovered)
        {
            hovered?.Highlight(false);
            hovered = target;
            hovered?.Highlight(true);
        }
        if (target is not null) grid.ShowGhost(null);
        else
        {
            var spot = FreeSpot(dragged, dragged.Left, dragged.Top, Near) ?? dragged.DragStart;
            grid.ShowGhost(CardOf(dragged, spot.X, spot.Y));
        }
    }

    // Ce qu'on déplace passe par-dessus tout le reste.
    internal void Lift(WidgetWindow dragged) => DesktopPin.Lift(dragged, windows.Where(w => w != dragged));

    // Un seul widget montre ses coins à la fois.
    private WidgetWindow? selected;
    private bool wasDown;

    internal void Select(WidgetWindow? window)
    {
        if (Board.Locked || DesktopPin.BehindIcons && !DesktopPin.Peeking) window = null;
        if (selected is not null) selected.Selected = false;
        selected = window;
        if (selected is not null) selected.Selected = true;
    }

    // « before » : la place prise avant d'agrandir. Ce qu'elle recouvrait déjà ne bloque pas.
    internal bool Fits(WidgetWindow window, Rect card, Rect before)
    {
        if (!Rect.Inflate(SystemParameters.WorkArea, 1, 1).Contains(card) && SystemParameters.WorkArea.Contains(before)) return false;
        var busy = windows.Where(w => w != window && w.IsVisible).Select(w => CardOf(w, w.Left, w.Top));
        if (!Board.BehindIcons) busy = busy.Concat(Icons().Values.Select(DesktopIcons.Area));
        var inside = card.Width > 4 && card.Height > 4 ? Rect.Inflate(card, -2, -2) : card;
        return !busy.Any(b => b.IntersectsWith(inside) && !b.IntersectsWith(Rect.Inflate(before, -2, -2)));
    }

    internal void ShowGhost(Rect card)
    {
        grid ??= new GridOverlay();
        if (!grid.IsVisible) grid.Show();
        grid.ShowGhost(card);
    }

    internal void EndDrag()
    {
        hovered?.Highlight(false);
        hovered = null;
        grid?.Hide();
    }

    // La place libre la plus proche. Le bord gauche OU droit se cale sur une ligne (pareil en hauteur),
    // ou sur le bord d'un autre widget : comme ça on peut aligner des deux côtés, quelle que soit la taille.
    // Renvoie null s'il n'y a rien à moins de « reach » : le widget ne part jamais se poser loin de la souris.
    private Point? FreeSpot(WidgetWindow window, double left, double top, double reach = double.MaxValue)
    {
        var origin = GridOverlay.Origin;
        var area = SystemParameters.WorkArea;
        var card = CardOf(window, left, top);
        var cards = windows.Where(w => w != window && w.IsVisible).Select(w => CardOf(w, w.Left, w.Top)).ToList();
        var busy = cards.ToList();
        // On ne recouvre pas non plus les icônes de Windows ni leur nom.
        if (!Board.BehindIcons) busy.AddRange(Icons().Values.Select(DesktopIcons.Area));

        static List<double> Stops(double wanted, double length, double start, double low, double high, IEnumerable<(double Near, double Far)> others)
        {
            var lines = new List<double> { high - GridOverlay.Inset };
            for (var line = start; line <= high; line += GridOverlay.Cell) lines.Add(line);
            var stops = lines.Concat(lines.Select(l => l - length));
            stops = stops.Concat(others.SelectMany(o => new[] { o.Near, o.Far - length }));
            return stops.Where(s => s >= low && s + length <= high).Distinct().OrderBy(s => Math.Abs(s - wanted)).ToList();
        }
        var xs = Stops(card.X, card.Width, origin.X, area.Left, area.Right, cards.Select(c => (c.Left, c.Right)));
        var ys = Stops(card.Y, card.Height, origin.Y, area.Top, area.Bottom, cards.Select(c => (c.Top, c.Bottom)));
        Point? best = null;
        var distance = reach < double.MaxValue ? reach * reach : reach;
        foreach (var x in xs)
        {
            var dx = Math.Pow(x - card.X, 2);
            if (dx >= distance) break;
            foreach (var y in ys)
            {
                var total = dx + Math.Pow(y - card.Y, 2);
                if (total >= distance) break;
                if (busy.Any(b => x + 2 < b.Right && x + card.Width - 2 > b.Left && y + 2 < b.Bottom && y + card.Height - 2 > b.Top)) continue;
                (best, distance) = (new Point(x - 18, y - 18), total);
                break;
            }
        }
        return best;
    }

    private const double Near = 60;

    // Lâché après un déplacement : il se pose s'il y a la place, sinon il revient d'où il vient.
    internal void Land(WidgetWindow window)
    {
        window.UpdateLayout();
        MoveTo(window, FreeSpot(window, window.Left, window.Top, Near) ?? window.DragStart);
    }

    internal void KeepInside(WidgetWindow window)
    {
        window.UpdateLayout();
        MoveTo(window, Inside(window));
    }

    private static Point Inside(WidgetWindow window)
    {
        var area = SystemParameters.WorkArea;
        var card = CardOf(window, window.Left, window.Top);
        return new Point(Math.Max(area.Left, Math.Min(card.X, area.Right - card.Width)) - 18, Math.Max(area.Top, Math.Min(card.Y, area.Bottom - card.Height)) - 18);
    }

    // Pour un widget tout neuf : la place libre la plus proche, même loin.
    internal void SnapToGrid(WidgetWindow window)
    {
        window.UpdateLayout();
        MoveTo(window, FreeSpot(window, window.Left, window.Top) ?? Inside(window));
    }

    private void MoveTo(WidgetWindow window, Point spot)
    {
        window.Config.X = spot.X;
        window.Config.Y = spot.Y;
        window.Left = spot.X;
        window.Top = spot.Y;
        window.Place();
        Save();
    }

    private WidgetWindow OpenSnapped(WidgetConfig config)
    {
        var window = Open(config);
        window.Dispatcher.InvokeAsync(() => SnapToGrid(window), System.Windows.Threading.DispatcherPriority.Loaded);
        return window;
    }

    // Fichiers ou icônes du bureau lâchés sur un widget.
    internal void DropFiles(WidgetWindow window, string[] files)
    {
        var config = window.Config;
        switch (config.Type)
        {
            case "photo":
                var image = files.FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".webp" or ".tif" or ".tiff");
                if (image is null) return;
                config.Image = image;
                config.Set("folder", (string?)null);
                break;
            case "group":
                config.Targets.AddRange(files.Where(f => !config.Targets.Contains(f)));
                break;
            case "shortcut" when config.Target is null && files.Length == 1:
                config.Target = files[0];
                break;
            case "shortcut":
                var group = new WidgetConfig { Type = "group", X = config.X, Y = config.Y, Theme = "Verre" };
                if (config.Target is not null) group.Targets.Add(config.Target);
                group.Targets.AddRange(files.Where(f => !group.Targets.Contains(f)));
                Board.Widgets.Add(group);
                RemoveWidget(window);
                Save();
                OpenSnapped(group);
                return;
            default:
                return;
        }
        Save();
        window.Rebuild();
    }

    internal bool TryGroup(WidgetWindow dropped)
    {
        var target = GroupTarget(dropped);
        if (target is null)
        {
            // Lâchée sur une icône de Windows.
            var center = new Point(dropped.Left + dropped.ActualWidth / 2, dropped.Top + dropped.ActualHeight / 2);
            var app = dropped.Config.Target!;
            if (!Groupable(dropped) || Icons().FirstOrDefault(i => i.Value.Contains(center)).Key is not { } icon
                || !DesktopIcons.IsApp(icon) || icon == DesktopIcons.RecycleBin || icon.Equals(app, StringComparison.OrdinalIgnoreCase)) return false;
            GroupIcons(icon, [app]);
            RemoveWidget(dropped);
            return true;
        }
        if (target.Config.Type == "group")
        {
            if (!target.Config.Targets.Contains(dropped.Config.Target!)) target.Config.Targets.Add(dropped.Config.Target!);
            RemoveWidget(dropped);
            target.Rebuild();
            Save();
            return true;
        }
        var group = new WidgetConfig { Type = "group", X = target.Config.X, Y = target.Config.Y, Theme = "Verre" };
        group.Targets.Add(target.Config.Target!);
        if (!group.Targets.Contains(dropped.Config.Target!)) group.Targets.Add(dropped.Config.Target!);
        Board.Widgets.Add(group);
        RemoveWidget(dropped);
        RemoveWidget(target);
        Save();
        OpenSnapped(group);
        return true;
    }

    // L'appli sortie du groupe devient un raccourci qui suit la souris jusqu'à ce qu'on la lâche.
    internal void DragOutOfGroup(WidgetWindow group, string app, Point cursor)
    {
        group.Config.Targets.Remove(app);
        var config = new WidgetConfig { Type = "shortcut", Target = app, Size = group.Config.Size };
        (config.X, config.Y) = (cursor.X - 86, cursor.Y - 86);
        Board.Widgets.Add(config);
        var window = Open(config);
        window.UpdateLayout();
        // Centrée sous la souris, quelle que soit sa taille.
        (window.Left, window.Top) = (cursor.X - window.ActualWidth / 2, cursor.Y - window.ActualHeight / 2);
        window.Drag();
        (config.X, config.Y) = (window.Left, window.Top);
        if (group.Config.Targets.Count <= 1) Ungroup(group);
        else group.Rebuild();
        if (!TryGroup(window))
        {
            // Un raccourci du bureau redevient une icône de Windows.
            if (DesktopIcons.IsSpecial(app) || DesktopIcons.IsDesktopApp(app)) RemoveWidget(window);
            else SnapToGrid(window);
        }
        Save();
    }

    internal void RemoveFromGroup(WidgetWindow group, string app)
    {
        group.Config.Targets.Remove(app);
        AddShortcut(app, group.Config.X + group.ActualWidth, group.Config.Y);
        if (group.Config.Targets.Count == 1) Ungroup(group);
        else { group.Rebuild(); Save(); }
    }

    internal void Ungroup(WidgetWindow group)
    {
        var x = group.Config.X;
        foreach (var app in group.Config.Targets)
        {
            AddShortcut(app, x, group.Config.Y);
            x += 150;
        }
        RemoveWidget(group);
    }

    private void AddShortcut(string app, double x, double y)
    {
        // Un raccourci du bureau réapparaît tout seul parmi les icônes de Windows.
        if (DesktopIcons.IsSpecial(app) || DesktopIcons.IsDesktopApp(app)) return;
        var config = new WidgetConfig { Type = "shortcut", Target = app, X = x, Y = y };
        Board.Widgets.Add(config);
        Save();
        OpenSnapped(config);
    }

    internal void RemoveWidget(WidgetWindow window)
    {
        Board.Widgets.Remove(window.Config);
        window.Removing = true;
        if (selected == window) selected = null;
        windows.Remove(window);
        window.Close();
        Save();
    }

    // Coup d'œil : les widgets passent devant tout. Ils retournent sur le bureau
    // dès qu'on clique sur une autre fenêtre, ou avec Ctrl+Alt+W.
    private readonly System.Windows.Threading.DispatcherTimer peekWatch = new() { Interval = TimeSpan.FromMilliseconds(60) };

    internal void Peek(bool show)
    {
        DesktopPin.Peeking = show;
        foreach (var window in windows.ToList()) window.Place();
        if (show)
        {
            peekWatch.Tick -= WatchPeek;
            peekWatch.Tick += WatchPeek;
            peekWatch.Start();
        }
        else peekWatch.Stop();
    }

    private void WatchPeek(object? sender, EventArgs e)
    {
        if (DesktopPin.ClickedElsewhere()) Peek(false);
    }

    internal void SetLocked(bool locked)
    {
        Board.Locked = locked;
        Save();
    }

    private static void KeepOnScreen(WidgetConfig config)
    {
        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        var right = left + SystemParameters.VirtualScreenWidth;
        var bottom = top + SystemParameters.VirtualScreenHeight;
        if (config.X < left - 100 || config.X > right - 80 || config.Y < top - 40 || config.Y > bottom - 80)
        {
            var area = SystemParameters.WorkArea;
            config.X = area.Left + 40;
            config.Y = area.Top + 40;
        }
    }

    // Première ouverture : une horloge, la musique, le calendrier, deux photos et un raccourci à remplir.
    private static IEnumerable<WidgetConfig> DefaultWidgets()
    {
        var area = SystemParameters.WorkArea;
        var right = area.Right - 16;
        var top = area.Top + 16;
        yield return new WidgetConfig { Type = "clock", X = right - 336, Y = top };
        yield return new WidgetConfig { Type = "calendar", X = right - 416 - 326 + 10, Y = top, Theme = "Clair" };
        yield return new WidgetConfig { Type = "music", X = right - 416, Y = top + 176 };
        yield return new WidgetConfig { Type = "photo", X = right - 276, Y = top + 326 };
        yield return new WidgetConfig { Type = "photo", X = right - 276 - 228 + 10, Y = top + 326, Size = "S", Theme = "Rose" };
        yield return new WidgetConfig { Type = "shortcut", X = right - 276 - 228 + 38, Y = top + 326 + 218, Theme = "Clair" };
    }

    // ---------- Icône près de l'horloge ----------

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        FillTrayMenu(menu);
        menu.Opening += (_, _) => FillTrayMenu(menu);
        tray = new Forms.NotifyIcon { Icon = TrayIcon(), Text = "Vitrine · tes widgets", Visible = true, ContextMenuStrip = menu };
        tray.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Peek(!DesktopPin.Peeking);
        };
    }

    private void FillTrayMenu(Forms.ContextMenuStrip menu)
    {
        menu.Items.Clear();
        menu.Items.Add(new Forms.ToolStripMenuItem("Afficher les widgets    Ctrl+Alt+W", null, (_, _) => Peek(true)) { Font = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold) });
        menu.Items.Add(new Forms.ToolStripSeparator());
        var add = new Forms.ToolStripMenuItem("Ajouter un widget");
        foreach (var (type, name) in Widgets.Catalog)
        {
            var item = new Forms.ToolStripMenuItem(name);
            foreach (var (key, label) in Widgets.Styles(type)) item.DropDownItems.Add(label, null, (_, _) => AddWidget(type, null, key));
            add.DropDownItems.Add(item);
        }
        menu.Items.Add(add);
        menu.Items.Add(new Forms.ToolStripMenuItem(Board.Locked ? "Déverrouiller les widgets" : "Verrouiller les widgets", null, (_, _) => SetLocked(!Board.Locked)));
        if (Board.BehindIcons) menu.Items.Add(new Forms.ToolStripMenuItem("Derrière les icônes du bureau", null, (_, _) =>
        {
            Board.BehindIcons = !Board.BehindIcons;
            DesktopPin.BehindIcons = Board.BehindIcons;
            Save();
            foreach (var window in windows.ToList()) window.Place();
        }) { Checked = Board.BehindIcons });
        var startup = false;
        try { startup = StartupService.IsEnabled(); } catch { }
        menu.Items.Add(new Forms.ToolStripMenuItem("Lancer avec Windows", null, (_, _) =>
        {
            try { StartupService.SetEnabled(!StartupService.IsEnabled()); } catch { }
        }) { Checked = startup });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quitter Vitrine", null, (_, _) => { quitting = true; Shutdown(); });
    }

    private static Drawing.Icon TrayIcon()
    {
        using var bitmap = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            using var brush = new Drawing.Drawing2D.LinearGradientBrush(new Drawing.Rectangle(0, 0, 32, 32),
                Drawing.Color.FromArgb(255, 95, 158), Drawing.Color.FromArgb(139, 124, 255), 45f);
            g.FillPath(brush, Rounded(new Drawing.RectangleF(1, 1, 30, 30), 9));
            using var white = new Drawing.SolidBrush(Drawing.Color.White);
            g.FillPath(white, Rounded(new Drawing.RectangleF(7, 7, 8, 8), 2.5f));
            g.FillPath(white, Rounded(new Drawing.RectangleF(17, 7, 8, 8), 2.5f));
            g.FillPath(white, Rounded(new Drawing.RectangleF(7, 17, 8, 8), 2.5f));
            using var faded = new Drawing.SolidBrush(Drawing.Color.FromArgb(150, 255, 255, 255));
            g.FillPath(faded, Rounded(new Drawing.RectangleF(17, 17, 8, 8), 2.5f));
        }
        return Drawing.Icon.FromHandle(bitmap.GetHicon());
    }

    private static Drawing.Drawing2D.GraphicsPath Rounded(Drawing.RectangleF r, float radius)
    {
        var path = new Drawing.Drawing2D.GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // ---------- Mode capture (développement) ----------

    private async Task CaptureAsync()
    {
        var area = SystemParameters.WorkArea;
        var wallpaper = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Web\Wallpaper\Windows\img0.jpg");
        var polaroid = new WidgetConfig { Type = "photo", X = area.Left + 360, Y = area.Top + 30, Image = File.Exists(wallpaper) ? wallpaper : null };
        polaroid.Set("frame", "Polaroid");
        polaroid.Set("caption", "Vacances 2026");
        polaroid.Set("tilt", "-6");
        Board.Widgets.Add(polaroid);
        var notes = new WidgetConfig { Type = "notes", X = area.Left + 40, Y = area.Top + 40, Text = "Acheter du pain\nAppeler Léo à 18 h", Theme = "Soleil", Font = "Fun", Corner = "Bulle" };
        notes.Set("title", "À faire");
        Board.Widgets.Add(notes);
        Board.Widgets.Add(new WidgetConfig { Type = "shortcut", X = area.Left + 40, Y = area.Top + 330, Target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe") });
        var round = new WidgetConfig { Type = "photo", X = area.Left + 200, Y = area.Top + 330, Image = File.Exists(wallpaper) ? wallpaper : null, Size = "S" };
        round.Set("shape", "Rond");
        Board.Widgets.Add(round);
        var clock = new WidgetConfig { Type = "clock", X = area.Left + 40, Y = area.Top + 560, Background = File.Exists(wallpaper) ? wallpaper : null, Font = "Compacte" };
        clock.Set("seconds", "oui");
        Board.Widgets.Add(clock);
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var group = new WidgetConfig { Type = "group", X = area.Left + 520, Y = area.Top + 220, Theme = "Verre" };
        group.Targets.AddRange([Path.Combine(system, "notepad.exe"), Path.Combine(system, "calc.exe"), Path.Combine(system, "cmd.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")]);
        group.Set("name", "Outils");
        Board.Widgets.Add(group);
        Board.Widgets.Add(new WidgetConfig { Type = "calendar", X = area.Left + 720, Y = area.Top + 420, Theme = "Perso", CustomColor = "#1FA37A", Corner = "Carré" });
        foreach (var config in Board.Widgets)
        {
            var window = new WidgetWindow(config) { Left = config.X - 40000, Top = config.Y };
            windows.Add(window);
            window.Show();
        }
        await Task.Delay(3000);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = File.Exists(wallpaper) ? (Brush)new ImageBrush(ImageService.Load(wallpaper, 1920)) { Stretch = Stretch.UniformToFill } : Brushes.SteelBlue;
            dc.DrawRectangle(background, null, new Rect(0, 0, area.Width, area.Height));
            foreach (var window in windows)
            {
                if (window.ActualWidth < 1) continue;
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window);
                dc.DrawImage(bitmap, new Rect(window.Config.X - area.Left, window.Config.Y - area.Top, window.ActualWidth, window.ActualHeight));
            }
        }
        var result = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(result));
        Directory.CreateDirectory(Store.CaptureFolder!);
        using (var file = File.Create(Path.Combine(Store.CaptureFolder!, "bureau.png"))) encoder.Save(file);
        Shutdown();
    }
}
