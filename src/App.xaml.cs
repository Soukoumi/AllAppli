using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AllAppli.Models;
using AllAppli.Services;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace AllAppli;

// Pas de fenêtre principale : juste des widgets sur le bureau et une icône près de l'horloge.
public partial class App : Application
{
    private static Mutex? singleInstance;
    private readonly List<WidgetWindow> windows = [];
    private Forms.NotifyIcon? tray;
    private HotkeyService? hotkey;

    internal WidgetBoard Board { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        singleInstance = new Mutex(true, "AllAppli-Widgets-Soukoumi", out var isNew);
        if (!isNew && !Store.Capture)
        {
            Shutdown();
            return;
        }

        Board = Store.Capture ? new WidgetBoard() : Store.Load();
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
        foreach (var config in Board.Widgets) Open(config);
        CreateTray();
        hotkey = new HotkeyService(() => Peek(!DesktopPin.Peeking));
        if (!e.Args.Contains("--autostart") && !Board.Locked) Peek(true);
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
        Open(config);
    }

    internal void RemoveWidget(WidgetWindow window)
    {
        Board.Widgets.Remove(window.Config);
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
        foreach (var window in windows) DesktopPin.SetPeek(window, show);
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
        tray = new Forms.NotifyIcon { Icon = TrayIcon(), Text = "AllAppli · tes widgets", Visible = true, ContextMenuStrip = menu };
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
        var startup = false;
        try { startup = StartupService.IsEnabled(); } catch { }
        menu.Items.Add(new Forms.ToolStripMenuItem("Lancer avec Windows", null, (_, _) =>
        {
            try { StartupService.SetEnabled(!StartupService.IsEnabled()); } catch { }
        }) { Checked = startup });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quitter AllAppli", null, (_, _) => Shutdown());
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
        Board.Widgets.Add(new WidgetConfig { Type = "notes", X = area.Left + 40, Y = area.Top + 40, Text = "Acheter du pain\nAppeler Léo à 18 h" });
        Board.Widgets.Add(new WidgetConfig { Type = "photo", X = area.Left + 360, Y = area.Top + 40, Image = File.Exists(wallpaper) ? wallpaper : null, Theme = "Clair" });
        Board.Widgets.Add(new WidgetConfig { Type = "shortcut", X = area.Left + 40, Y = area.Top + 320, Target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), Theme = "Océan" });
        Board.Widgets.Add(new WidgetConfig { Type = "clock", X = area.Left + 220, Y = area.Top + 320, Theme = "Rose", Size = "S" });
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
