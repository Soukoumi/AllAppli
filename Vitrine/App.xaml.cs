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
    private int quickLosses;

    internal WidgetBoard Board { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        singleInstance = new Mutex(true, "Vitrine-Widgets-Soukoumi", out var isNew);
        if (!isNew && !Store.Capture)
        {
            Shutdown();
            return;
        }

        Board = Store.Capture ? new WidgetBoard() : Store.Load();
        // Version 2 : les widgets sont devant les icônes et toujours cliquables, sans raccourci clavier.
        if (Board.Version < 2)
        {
            Board.BehindIcons = false;
            Board.Version = 2;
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
        foreach (var config in Board.Widgets.ToList()) OpenSnapped(config);
        CreateTray();
        hotkey = new HotkeyService(() => Peek(!DesktopPin.Peeking));
        if (!e.Args.Contains("--autostart") && !Board.Locked) Peek(true);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        quitting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (tray is not null) { tray.Visible = false; tray.Dispose(); }
        hotkey?.Dispose();
        base.OnExit(e);
    }

    internal void Save() => Store.Save(Board);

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

    internal void AddWidget(string type, Point? near)
    {
        var area = SystemParameters.WorkArea;
        var position = near ?? new Point(area.Left + area.Width / 2 - 160 + Random.Shared.Next(60), area.Top + area.Height / 2 - 140 + Random.Shared.Next(60));
        var config = new WidgetConfig { Type = type, X = position.X, Y = position.Y };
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

    // ---------- Groupes d'applis ----------

    private WidgetWindow? hovered;

    private WidgetWindow? GroupTarget(WidgetWindow dragged)
    {
        var center = new Point(dragged.Left + dragged.ActualWidth / 2, dragged.Top + dragged.ActualHeight / 2);
        return windows.FirstOrDefault(w => w != dragged
            && (w.Config.Type == "group" || w.Config.Type == "shortcut" && w.Config.Target is not null)
            && new Rect(w.Left + 18, w.Top + 18, Math.Max(0, w.ActualWidth - 36), Math.Max(0, w.ActualHeight - 36)).Contains(center));
    }

    // ---------- Quadrillage ----------

    private GridOverlay? grid;

    private static Rect CardOf(WidgetWindow w, double left, double top) => new(left + 18, top + 18, Math.Max(1, w.ActualWidth - 36), Math.Max(1, w.ActualHeight - 36));

    internal void BeginDrag(WidgetWindow dragged)
    {
        grid ??= new GridOverlay();
        grid.Show();
        DragUpdate(dragged);
    }

    internal void DragUpdate(WidgetWindow dragged)
    {
        var target = dragged.Config.Type == "shortcut" && dragged.Config.Target is not null ? GroupTarget(dragged) : null;
        if (target != hovered)
        {
            hovered?.Highlight(false);
            hovered = target;
            hovered?.Highlight(true);
        }
        if (grid is null) return;
        if (target is not null) grid.ShowGhost(null);
        else
        {
            var spot = FreeSpot(dragged, dragged.Left, dragged.Top);
            grid.ShowGhost(CardOf(dragged, spot.X, spot.Y));
        }
    }

    internal void EndDrag()
    {
        hovered?.Highlight(false);
        hovered = null;
        grid?.Hide();
    }

    // La case libre du quadrillage la plus proche, pour que les widgets ne se chevauchent pas.
    private Point FreeSpot(WidgetWindow window, double left, double top)
    {
        var origin = GridOverlay.Origin;
        var cell = GridOverlay.Cell;
        var area = SystemParameters.WorkArea;
        var baseColumn = Math.Round((left + 18 - origin.X) / cell);
        var baseRow = Math.Round((top + 18 - origin.Y) / cell);
        var others = windows.Where(w => w != window && w.IsVisible).Select(w => CardOf(w, w.Left, w.Top)).ToList();
        Point? best = null;
        for (var ring = 0; ring <= 12 && best is null; ring++)
        {
            var candidates = new List<Point>();
            for (var dx = -ring; dx <= ring; dx++)
                for (var dy = -ring; dy <= ring; dy++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == ring)
                        candidates.Add(new Point(origin.X + (baseColumn + dx) * cell - 18, origin.Y + (baseRow + dy) * cell - 18));
            foreach (var spot in candidates.OrderBy(p => Math.Abs(p.X - left) + Math.Abs(p.Y - top)))
            {
                var card = CardOf(window, spot.X, spot.Y);
                if (card.Left < area.Left || card.Top < area.Top || card.Right > area.Right || card.Bottom > area.Bottom) continue;
                var padded = card;
                padded.Inflate(-2, -2);
                if (others.Any(o => o.IntersectsWith(padded))) continue;
                best = spot;
                break;
            }
        }
        return best ?? new Point(origin.X + baseColumn * cell - 18, origin.Y + baseRow * cell - 18);
    }

    internal void SnapToGrid(WidgetWindow window)
    {
        window.UpdateLayout();
        var spot = FreeSpot(window, window.Left, window.Top);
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
                config.Set("folder", null);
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
                RemoveWidget(window);
                Board.Widgets.Add(group);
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
        if (target is null) return false;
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
        RemoveWidget(dropped);
        RemoveWidget(target);
        Board.Widgets.Add(group);
        Save();
        OpenSnapped(group);
        return true;
    }

    // L'appli sortie du groupe devient un raccourci qui suit la souris jusqu'à ce qu'on la lâche.
    internal void DragOutOfGroup(WidgetWindow group, string app, Point cursor)
    {
        group.Config.Targets.Remove(app);
        var config = new WidgetConfig { Type = "shortcut", Target = app, X = cursor.X - 86, Y = cursor.Y - 86 };
        Board.Widgets.Add(config);
        var window = Open(config);
        window.UpdateLayout();
        try { window.DragMove(); } catch (InvalidOperationException) { }
        config.X = Math.Round(window.Left / 8) * 8;
        config.Y = Math.Round(window.Top / 8) * 8;
        window.Left = config.X;
        window.Top = config.Y;
        if (group.Config.Targets.Count <= 1) Ungroup(group);
        else group.Rebuild();
        Save();
        if (!TryGroup(window)) SnapToGrid(window);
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
        var config = new WidgetConfig { Type = "shortcut", Target = app, X = x, Y = y };
        Board.Widgets.Add(config);
        Save();
        OpenSnapped(config);
    }

    internal void RemoveWidget(WidgetWindow window)
    {
        Board.Widgets.Remove(window.Config);
        window.Removing = true;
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
            add.DropDownItems.Add(name, null, (_, _) => AddWidget(type, null));
        menu.Items.Add(add);
        menu.Items.Add(new Forms.ToolStripMenuItem("Verrouiller les widgets", null, (_, _) => SetLocked(!Board.Locked)) { Checked = Board.Locked });
        menu.Items.Add(new Forms.ToolStripMenuItem("Derrière les icônes du bureau", null, (_, _) =>
        {
            Board.BehindIcons = !Board.BehindIcons;
            // Version 2 : les widgets sont devant les icônes et toujours cliquables, sans raccourci clavier.
        if (Board.Version < 2)
        {
            Board.BehindIcons = false;
            Board.Version = 2;
            Save();
        }
        DesktopPin.BehindIcons = Board.BehindIcons;
        try { StartupService.MigrateOldEntry(); } catch { }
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
