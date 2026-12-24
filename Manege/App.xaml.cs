using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Manege.Services;

namespace Manege;

public partial class App : Application
{
    private static Mutex? singleInstance;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly List<AppEntry> apps = [];
    private readonly Sound sound = new();
    private Config config = new();
    private WindowsKey startKey = null!;
    private Window window = null!;
    private BarView view = null!;
    private IntPtr handle;
    private DispatcherTimer timer = null!;
    private int ticks, reserved;
    private bool updating, sessionEnding;
    private long yieldUntil, leftAt;
    private ContextMenu? menu;
    private AppEntry? expected;
    private Apercu? preview;

    internal BarView View => view;
    internal Apercu Preview => preview ??= new Apercu(this);
    // Pas d'aperçu pendant qu'on range, ni par-dessus un menu ou un panneau.
    internal bool NoPreview => Raised || view.Busy || view.Sliding || view.Away || !window.IsVisible || menu is { IsOpen: true } || panels.Values.Any(p => p.IsVisible);
    internal Config Settings => config;

    // ——— Le plein écran ———

    internal Rideau? Curtain { get; private set; }
    internal bool Raised => Curtain is not null;

    internal Rideau Raise()
    {
        if (Curtain is { } here) return here;
        preview?.Dismiss();
        foreach (var panel in panels.Values) panel.Leave();
        var curtain = new Rideau(this, handle);
        curtain.Closed += (_, _) => Curtain = null;
        return Curtain = curtain;
    }

    // Toutes les fenêtres, dans l'ordre de la barre.
    internal IEnumerable<(AppEntry App, IntPtr Window)> OpenWindows() => apps.SelectMany(a => a.Windows.Where(IsWindow).OrderBy(h => h.ToInt64()).Select(h => (a, h)));

    // Le nom et le logo d'une appli : ceux de la barre si elle y est.
    private readonly Dictionary<string, AppEntry> described = new(StringComparer.OrdinalIgnoreCase);
    internal AppEntry Describe(Windows32.Owner owner) => apps.Find(a => a.Owns(owner))
        ?? (described.TryGetValue(owner.Exe, out var known) ? known : described[owner.Exe] = Apps.FromOwner(owner));

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        singleInstance = new Mutex(true, "Manege-Barre-Soukoumi", out var isNew);
        var updated = e.Args.Contains(UpdateService.Argument);
        // Après une mise à jour, l'ancienne version finit de se fermer.
        if (!isNew && updated)
            try { isNew = singleInstance.WaitOne(TimeSpan.FromSeconds(20)); } catch (AbandonedMutexException) { isNew = true; }
        if (!isNew && !Config.Capture) { Shutdown(); return; }
        // Sans la carte graphique, Manège prend beaucoup moins de mémoire.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        StartupService.WaitForDesktop();
        config = Config.Load();
        Lyrics.Fixes = config.LyricFixes;
        var firstTime = config.Pinned is null;
        config.Pinned ??= Apps.PinnedInWindows();
        foreach (var path in config.Pinned) if (Apps.FromPath(path) is { } app) apps.Add(app);
        Apps.Refresh(apps);
        BuildWindow();
        if (firstTime) { config.Save(); StartupService.SetEnabled(true); }
        // La barre de Windows se cache déjà toute seule : rien à régler, donc rien à demander.
        if (config.Replace != true && !Config.Capture && WindowsBar.IsAutoHidden) { config.Replace = true; config.Save(); }
        if (config.Replace == true || Config.Capture) Begin();
        else Ask();

        if (Config.Capture) return;
        StartupService.Quicken();
        UpdateService.CleanUp();
        if (config.AutoUpdate && !updated) CheckForUpdate();
    }

    private void Begin()
    {
        if (!Config.Capture) TakePlace();
        Put();
        window.Show();
        // Même si Manège plante, la barre de Windows revient.
        AppDomain.CurrentDomain.UnhandledException += (_, _) => WindowsBar.Block(false);
        WindowsBar.Watch(Guard);
        Guard();
        view.RefreshState();
        sound.Set(true);
        startKey = new WindowsKey(() => Dispatcher.BeginInvoke(() => Toggle(BarView.Zone.Start), DispatcherPriority.Send));
        startKey.Set(true);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher);
        timer.Start();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    private void BuildWindow()
    {
        view = new BarView(this, apps, config, sound);
        window = new Window
        {
            Title = "Manège",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = null,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Content = view
        };
        window.SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(window).Handle;
            Windows32.MakeBar(handle);
            Notifs.Listen(handle);
            HwndSource.FromHwnd(handle).AddHook(OnMessage);
        };
        new WindowInteropHelper(window).EnsureHandle();
    }

    private async void CheckForUpdate()
    {
        if (!await UpdateService.RunAsync()) return;
        // La nouvelle version reprend la place tout de suite : pas la peine de faire bouger la barre de Windows.
        updating = true;
        Shutdown();
    }

    // ——— La place de la barre ———

    private static double Scale(Visual v) => VisualTreeHelper.GetDpi(v).DpiScaleX;

    private void TakePlace()
    {
        reserved = 0;
        if (config.WindowsBarChanged || !WindowsBar.IsAutoHidden)
        {
            // D'abord la place s'agrandit, puis elle revient pareille : les icônes du bureau ne bougent pas.
            var height = WindowsBar.Height;
            config.WindowsBarChanged = true;
            config.Save();
            WindowsBar.SetAutoHide(true);
            if (height > 0)
            {
                reserved = height;
                var scale = Scale(window);
                WindowsBar.Reserve(handle, (int)Math.Round(SystemParameters.PrimaryScreenWidth * scale), (int)Math.Round(SystemParameters.PrimaryScreenHeight * scale), height);
            }
        }
        // Sinon, la barre de Windows se cachait déjà : Manège fera pareil, sans rien changer.
    }

    private void GiveBack()
    {
        if (reserved > 0) WindowsBar.Release(handle);
        reserved = 0;
        if (!config.WindowsBarChanged) return;
        WindowsBar.SetAutoHide(false);
        config.WindowsBarChanged = false;
        config.Save();
    }

    private void Put()
    {
        window.Left = 0;
        window.Width = SystemParameters.PrimaryScreenWidth;
        window.Height = BarView.Low + BarView.Head;
        window.Top = SystemParameters.PrimaryScreenHeight - window.Height;
        if (Config.Capture) window.Top = -5000;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (reserved > 0) { WindowsBar.Release(handle); TakePlace(); }
        Put();
        view.Redo();
    });

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if ((uint)message == Notifs.Shell)
        {
            if ((int)w == Notifs.Flash && apps.Find(a => a.Windows.Contains(l)) is { } app)
            {
                if (app.IsDiscord)
                {
                    if (!app.Flashes.IsNew(Environment.TickCount64)) return IntPtr.Zero;
                    app.Flashed = Environment.TickCount64;
                    if (!app.Active) Count(app);
                }
                else if (!app.Active && !app.Calls) { app.Calls = true; view.Wake(); }
            }
            return IntPtr.Zero;
        }
        if (message == 0x0021) { handled = true; return 3; } // Cliquer ne prend pas la main à la fenêtre ouverte.
        // L'explorateur Windows vient de redémarrer : il a oublié notre place.
        if ((uint)message == TaskbarCreated && config.Replace == true) { reserved = 0; TakePlace(); Put(); WindowsBar.Watch(Guard); Guard(); }
        return IntPtr.Zero;
    }

    // ——— Nos panneaux, à la place de ceux de Windows ———

    private readonly Dictionary<BarView.Zone, Panel2> panels = [];

    internal Panel2 PanelOf(BarView.Zone zone) => panels.TryGetValue(zone, out var known) ? known : panels[zone] = zone switch
    {
        BarView.Zone.Start => new StartPanel(this),
        BarView.Zone.Quick => new QuickPanel(this),
        BarView.Zone.Tray => new HiddenPanel(this),
        _ => new MonthPanel(this)
    };

    internal void Toggle(BarView.Zone zone)
    {
        var panel = PanelOf(zone);
        var open = panel.Open;
        foreach (var other in panels.Values) other.Leave();
        if (!open) panel.Come();
    }

    internal void ShowHidden(Hidden app)
    {
        if (apps.Find(a => string.Equals(a.Exe, app.Exe, StringComparison.OrdinalIgnoreCase)) is { Windows.Count: > 0 } open) Windows32.Show(open.Windows[0]);
        else Windows32.Launch(app.Exe);
    }

    internal void Pin(string launch)
    {
        if (Apps.FromPath(launch) is not { } app) return;
        // Déjà ouverte : elle est dans la barre, on la garde simplement.
        if (apps.Find(a => a.Launch.Equals(launch, StringComparison.OrdinalIgnoreCase) || a.AppId is null && a.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)) is { } here) here.Pinned = true;
        else apps.Add(app);
        SavePinned();
    }

    // Laisse passer la vraie barre, pour ses petites icônes.
    internal async void ShowWindowsBar()
    {
        yieldUntil = Environment.TickCount64 + 1500;
        view.Slide(true);
        WindowsBar.Block(false);
        // Le temps qu'elle se montre, sinon elle n'entend pas le raccourci.
        await Task.Delay(150);
        WindowsBar.WindowsKey(WindowsBar.B);
    }

    private void Tick()
    {
        ticks++;
        if (ticks % 2 == 0 && !view.Sliding)
        {
            var before = apps.Count;
            if (Apps.Refresh(apps)) view.Wake();
            if (expected is { Windows.Count: > 0 } || apps.Count > before)
            {
                if (apps.Find(a => a.Active) is { } app) view.Reveal(app);
                expected = null;
            }
        }
        if (ticks % 8 == 0 && view.RefreshState() || ticks % 20 == 0) view.Wake();   // L'heure, le Wi-Fi, le volume.
        if (ticks == 16) Library.Load(() => { });
        if (ticks % 4 == 1) ReadSong();
        view.Sing();
        if (ticks % 12 == 3) ReadNotifs();
        Hide();
        if (ticks % 4 == 0) Guard();
    }

    // On laisse passer la barre de Windows seulement quand on a demandé ses petites icônes, tant qu'on s'en sert.
    private bool Yielding => Environment.TickCount64 < yieldUntil
        || Windows32.ClassOf(Windows32.Foreground) is "Shell_TrayWnd" or "TopLevelWindowForOverflowXamlIsland" && Environment.TickCount64 - yieldUntil < 60000;

    private void Guard()
    {
        if (!Yielding) WindowsBar.Block(true);
        StayInFront();
    }

    private void StayInFront()
    {
        if (window.IsVisible && menu is not { IsOpen: true } && Environment.TickCount64 > yieldUntil && !(view.Away && WindowsBar.IsOut)) Windows32.KeepOnTop(handle);
    }

    private async void ReadNotifs()
    {
        foreach (var (id, name) in await Notifs.Fresh()) Notify(id, name);
        if (ticks % 24 == 3 && await Pastille.Read() is { } buttons) Spot(buttons);
    }

    // Les pastilles que Windows montre sur ses boutons : elles disent aussi ce qui attendait avant l'ouverture de Manège.
    internal void Spot(Dictionary<string, bool> buttons)
    {
        foreach (var group in buttons.GroupBy(b => Notifs.AppOf(apps, b.Key, "")))
        {
            if (group.Key is not { } app) continue;
            var on = group.Any(b => b.Value);
            if (on == app.Badged) continue;
            app.Badged = on;
            if (on) app.Calls |= !app.Active && app.Unread == 0;
            // Lu ailleurs, sur le téléphone par exemple : l'appli enlève sa pastille, on enlève la nôtre.
            else (app.Unread, app.Calls) = (0, false);
            view.Wake();
        }
    }

    // Ce qu'ont reçu les applis qui ne sont pas dans la barre, jusqu'à ce qu'on ouvre la flèche.
    internal Dictionary<string, (string Name, int Count)> Missed { get; } = [];

    private void Count(AppEntry app)
    {
        if (app.Unread++ == 0) app.Badged = false;
        view.Wake();
    }

    internal void Notify(string id, string name)
    {
        if (Notifs.AppOf(apps, id, name) is not { } app)
        {
            Missed[id] = (name, Missed.TryGetValue(id, out var known) ? known.Count + 1 : 1);
            view.Wake();
            return;
        }
        if (app.Active) return;
        // Déjà comptée par son clignotement.
        if (Environment.TickCount64 - app.Flashed < 10000) return;
        Count(app);
    }

    // Le lecteur que tient cette appli, s'il y en a un : Spotify, ou la vidéo d'un navigateur.
    internal string? PlayerOf(AppEntry app) => Music.Sources.FirstOrDefault(s => Notifs.AppOf(apps, s, "") == app);

    private bool reading;

    private async void ReadSong()
    {
        if (reading) return;
        reading = true;
        var song = await Music.NowAsync();
        view.SetSong(song);
        view.SetLyrics(config.Lyrics ? Lyrics.Of(song) : null);
        reading = false;
        if (config.Lyrics) await Lyrics.FindAsync(song);
    }

    // Recale les paroles du morceau en cours.
    internal void Retime(Action<Music.Song> how)
    {
        if (view.Song is not { } song) return;
        how(song);
        config.Save();
        view.SetLyrics(Lyrics.Of(song));
    }

    // La pochette ramène le lecteur devant ; les boutons commandent la musique.
    internal async void Play(int button, Music.Song? song)
    {
        if (button == 0)
        {
            if (song is not null && Notifs.AppOf(apps, song.Source, "") is { Windows.Count: > 0 } player) Windows32.Show(player.Windows[0]);
            else Toggle(BarView.Zone.Quick);
            return;
        }
        await (button == 1 ? Music.Previous() : button == 2 ? Music.Toggle() : Music.Next());
        await Task.Delay(250);
        ReadSong();
    }

    // Quand une fenêtre prend toute la place, la barre s'efface ; la souris en bas de l'écran la rappelle.
    private void Hide()
    {
        if (Config.Capture) return;
        var scale = Scale(window);
        var (width, height) = (SystemParameters.PrimaryScreenWidth * scale, SystemParameters.PrimaryScreenHeight * scale);
        var front = Windows32.Front();
        var full = front is { } f && !f.Maximized && f.Area.Left <= 0 && f.Area.Top <= 0 && f.Area.Right >= width - 1 && f.Area.Bottom >= height - 1;
        // Jeu ou vidéo en plein écran : plus rien du tout, même au bord.
        if (full && !view.Busy && window.IsVisible) window.Hide();
        else if (!full && !window.IsVisible) window.Show();

        var now = Environment.TickCount64;
        var mouse = Windows32.Cursor();
        var here = mouse.X >= 0 && mouse.X < width;
        var shown = !view.Away;
        var near = here && mouse.Y >= height - (shown ? (BarView.Low + 14) * scale : view.Singing ? BarView.EdgeHigh * scale : 2);
        if (near || Raised || view.Busy || preview?.Shown is not null || panels.Values.Any(p => p.IsVisible) || picker is not null || menu is { IsOpen: true }) leftAt = now;
        var yielding = Yielding;
        var covered = reserved == 0 && front is { } w && w.Area.Bottom > height - BarView.Low * scale && w.Area.Right > 0 && w.Area.Left < width;
        view.Slide(yielding || covered && now - leftAt > 500);
    }

    // ——— Les applis ———

    internal void Activate(AppEntry app)
    {
        preview?.Dismiss();
        app.Windows.RemoveAll(h => !IsWindow(h));
        if (app.Windows.Count == 0) { Open(app); return; }
        if (Curtain is { } curtain) { curtain.Go(app); return; }
        var front = Windows32.Foreground;
        var at = app.Windows.IndexOf(front);
        if (at >= 0 && app.Windows.Count == 1) Windows32.Minimize(front);
        // Plusieurs fenêtres : chaque clic passe à la suivante.
        else Windows32.Show(app.Windows[at < 0 ? 0 : app.Windows.Count - 1]);
    }

    internal void Open(AppEntry app)
    {
        app.Jump = 1;
        expected = app;
        view.Wake();
        if (!Windows32.Launch(app.Launch) && !Config.Capture) expected = null;
    }

    internal void SavePinned()
    {
        config.Pinned = apps.Where(a => a.Pinned).Select(a => a.Launch).ToList();
        config.Save();
        view.Wake();
    }

    // ——— Les menus ———

    private static MenuItem Item(string text, Action action, bool? check = null)
    {
        var item = new MenuItem { Header = new TextBlock { Text = text, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = check == true };
        item.Click += (_, _) => action();
        return item;
    }

    private void Open(ContextMenu m)
    {
        preview?.Dismiss();
        menu = m;
        m.PlacementTarget = view;
        m.Placement = PlacementMode.MousePoint;
        // Sans ça, le menu resterait ouvert quand on clique ailleurs.
        Windows32.SetForegroundWindow(handle);
        m.IsOpen = true;
    }

    internal void Menu(AppEntry? app, bool music = false)
    {
        var m = new ContextMenu();
        if (app is not null)
        {
            foreach (var hwnd in app.Windows) m.Items.Add(Item(Windows32.TitleOf(hwnd), () => Windows32.Show(hwnd)));
            if (app.Windows.Count > 0) m.Items.Add(new Separator());
            m.Items.Add(Item(app.Windows.Count > 0 ? "Ouvrir une autre fenêtre" : "Ouvrir", () => Open(app)));
            m.Items.Add(Item(app.Pinned ? "Enlever de la barre" : "Garder dans la barre", () => { app.Pinned = !app.Pinned; SavePinned(); }));
            if (app.Windows.Count > 0) m.Items.Add(Item(app.Windows.Count > 1 ? "Fermer toutes ses fenêtres" : "Fermer", () => app.Windows.ToList().ForEach(Windows32.Close)));
        }
        else
        {
            if (music) m.Items.Add(Item(config.Lyrics ? "Cacher les paroles" : "Montrer les paroles", () => { config.Lyrics = !config.Lyrics; config.Save(); ReadSong(); }));
            if (music && view.Song is { } now && Lyrics.IsFixed(now)) m.Items.Add(Item("Oublier mon recalage des paroles", () => Retime(Lyrics.Forget)));
            m.Items.Add(Item("Choisir les couleurs…", PickColors));
            m.Items.Add(Item("Ouvrir au démarrage du PC", () => StartupService.SetEnabled(!StartupService.IsEnabled()), StartupService.IsEnabled()));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Gestionnaire des tâches", () => Windows32.Launch("taskmgr.exe")));
            m.Items.Add(Item("Quitter et remettre la barre de Windows", Shutdown));
        }
        Open(m);
    }

    private ColorPicker? picker;

    internal void PickColors()
    {
        if (picker is not null) { picker.Activate(); return; }
        picker = new ColorPicker("Couleurs de la barre",
        [
            new("Barre", config.BarColor, c => { config.BarColor = c; view.Recolor(); }, () => view.BarTone),
            new("Vague", config.WaveColor, c => { config.WaveColor = c; view.Recolor(); }, () => view.Tones.Item1),
            new("Fin de vague", config.WaveEnd, c => { config.WaveEnd = c; view.Recolor(); }, () => view.Tones.Item2)
        ], () => { }, () => { picker = null; config.Save(); });
        picker.ShowAbove(BarView.Low);
    }

    // La seule question, une seule fois : ni barre, ni changement dans Windows avant la réponse.
    private void Ask()
    {
        var box = new Window
        {
            Title = "Manège", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = new SolidColorBrush(Color.FromRgb(0x20, 0x1C, 0x1F)),
            Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 14
        };
        var text = new StackPanel { Margin = new Thickness(26, 22, 26, 24) };
        text.Children.Add(new TextBlock { Text = "Manège remplace la barre des tâches ?", FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock
        {
            Text = "La barre de Windows se cachera toute seule. Elle revient comme avant dès que tu quittes Manège, par un clic droit sur la barre.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 20), Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xD0, 0xD2)), LineHeight = 21
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Button("Prendre la place", Color.FromRgb(0xF2, 0x8C, 0x5A), Color.FromRgb(0x2A, 0x12, 0x08), true));
        buttons.Children.Add(Button("Pas maintenant", Color.FromRgb(0x3B, 0x34, 0x38), Colors.White, false));
        text.Children.Add(buttons);
        box.Content = text;
        // Fermer sans répondre, ou « Pas maintenant » : Manège s'en va, et la question reviendra la prochaine fois.
        var yes = false;
        box.Closed += (_, _) => { if (yes) { config.Replace = true; config.Save(); Begin(); } else Shutdown(); };
        box.Show();

        Border Button(string label, Color back, Color front, bool answer)
        {
            var b = new Border
            {
                Background = new SolidColorBrush(back), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 10, 18, 11), Margin = new Thickness(0, 0, 10, 0), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = label, Foreground = new SolidColorBrush(front), FontWeight = FontWeights.SemiBold }
            };
            b.MouseLeftButtonUp += (_, _) => { yes = answer; box.Close(); };
            return b;
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Au prochain démarrage du PC, Manège reprend sa place : on laisse tout en l'état, sauf s'il ne se relance pas.
        sessionEnding = StartupService.IsEnabled();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (window is not null)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            timer?.Stop();
            WindowsBar.Unwatch();
            WindowsBar.Block(false);
            if (updating || sessionEnding) { if (reserved > 0) WindowsBar.Release(handle); }
            else GiveBack();
        }
        base.OnExit(e);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
}
