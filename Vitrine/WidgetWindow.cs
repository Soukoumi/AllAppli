using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using Vitrine.Models;
using Vitrine.Services;

namespace Vitrine;

// Une petite fenêtre transparente, sans bordure, posée sur le bureau. Elle se déplace à la souris.
public sealed class WidgetWindow : Window
{
    private readonly List<DispatcherTimer> timers = [];
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    internal WidgetConfig Config { get; }
    internal Action? Clicked { get; set; }
    // Une appli s'ouvre au double-clic, comme sur le bureau : la déplacer ne la lance jamais.
    internal Action? DoubleClicked { get; set; }
    // Le grand panneau d'un groupe. Il pèse lourd en mémoire : il n'existe que quand la souris est dans le coin.
    internal GroupPanel? Panel { get; set; }
    private readonly DispatcherTimer rest = new() { Interval = TimeSpan.FromSeconds(20) };

    internal void RestPanel()
    {
        rest.Stop();
        rest.Start();
    }

    private long lastPress = long.MinValue / 2;

    // Vrai si cet appui est le deuxième d'un double-clic, et alors l'appli s'ouvre.
    internal bool SecondPress(long now)
    {
        if (DoubleClicked is null) return false;
        var second = now - lastPress <= System.Windows.Forms.SystemInformation.DoubleClickTime;
        lastPress = second ? long.MinValue / 2 : now;
        if (!second) return false;
        Host.Select(null);
        DoubleClicked();
        return true;
    }
    internal bool Removing { get; set; }
    private bool dragging;
    internal bool IsDragging => dragging;

    internal void Highlight(bool on)
    {
        if (Content is not FrameworkElement content) return;
        content.RenderTransformOrigin = new Point(0.5, 0.5);
        content.RenderTransform = on ? new ScaleTransform(1.12, 1.12) : Transform.Identity;
        content.Opacity = on ? 0.85 : 1;
    }
    internal DateTime Opened { get; } = DateTime.Now;
    private static App Host => (App)Application.Current;

    internal WidgetWindow(WidgetConfig config)
    {
        Config = config;
        Title = "Vitrine";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = config.X;
        Top = config.Y;
        UseLayoutRounding = true;
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Host.Save(); };
        ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, _) => BuildMenu();
        if (!Store.Capture)
        {
            SourceInitialized += (_, _) => DesktopPin.Pin(this, noActivate: config.Type != "notes");
            Loaded += (_, _) => Place();
        }
        if (config.Type == "group")
        {
            MouseEnter += (_, _) => { if (Panel is null && Widgets.StyleOf(Config) == "Dossier") Widgets.PreparePanel(this); };
            MouseLeave += (_, _) => RestPanel();
            rest.Tick += (_, _) =>
            {
                if (IsMouseOver || Panel is { IsOpen: true }) return;
                rest.Stop();
                Widgets.DropPanel(this);
            };
        }
        MouseLeftButtonDown += OnMouseDown;
        // On peut aussi lâcher une icône du bureau ou un fichier de l'explorateur sur un widget.
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            var link = (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
            e.Effects = Host.Dropped(e.Data).Length > 0 ? link : DragDropEffects.None;
            e.Handled = true;
        };
        DragEnter += (_, e) => { if (Config.Type is "group" or "shortcut" && Host.Dropped(e.Data).Length > 0) Highlight(true); };
        DragLeave += (_, _) => Highlight(false);
        Drop += (_, e) =>
        {
            Highlight(false);
            if (Host.Dropped(e.Data) is { Length: > 0 } files) Host.DropFiles(this, files);
            e.Handled = true;
        };
        PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 && !DesktopPin.CtrlDown || Host.Board.Locked) return;
            e.Handled = true;
            SetScale(Widgets.Scale(Config.Size) + (e.Delta > 0 ? 0.05 : -0.05));
            Changed();
        };
        // Pendant qu'on traîne une appli, celle qu'on survole grossit : c'est là que le groupe se créera.
        // Le quadrillage n'apparaît qu'au premier vrai mouvement, pas à chaque clic.
        LocationChanged += (_, _) => { if (dragging) Host.DragUpdate(this); };
        Closed += (_, _) => { StopTimers(); rest.Stop(); Panel?.Dispose(); };
        BuildFrame();
        Rebuild();
    }

    internal void Place() => DesktopPin.Place(this, Config.X, Config.Y);

    internal void Rebuild()
    {
        StopTimers();
        body = Widgets.Build(this);
        (frame.Parent as Panel)?.Children.Remove(frame);
        var grid = new Grid();
        grid.Children.Add(body);
        grid.Children.Add(frame);
        Content = grid;
    }

    internal void Every(TimeSpan interval, Action action)
    {
        var timer = new DispatcherTimer { Interval = interval };
        // Caché par un jeu ou une fenêtre : inutile de redessiner toutes les secondes.
        timer.Tick += (_, _) => { if (interval.TotalSeconds > 2 || Store.Capture || !DesktopPin.Covered(this)) action(); };
        timer.Start();
        timers.Add(timer);
    }

    internal void SaveSoon()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void StopTimers()
    {
        foreach (var timer in timers) timer.Stop();
        timers.Clear();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SecondPress(Environment.TickCount64)) return;
        if (Host.Board.Locked || !DesktopPin.Peeking && DesktopPin.BehindIcons)
        {
            Clicked?.Invoke();
            return;
        }
        var (x, y) = (Left, Top);
        var held = Drag();
        if (Math.Abs(Left - x) + Math.Abs(Top - y) < 4)
        {
            Left = x;
            Top = y;
            // Un clic sort les coins. Si le clic sert déjà à ouvrir (groupe, diaporama), c'est l'appui long, comme sur téléphone.
            if (!held && Clicked is { } action) action();
            else if (!held) Host.Select(this);
            return;
        }
        lastPress = long.MinValue / 2; // Un déplacement ne compte pas comme un premier clic.
        // Une appli lâchée sur une autre appli (ou sur un groupe) crée un groupe, comme sur téléphone.
        if (Config.Type == "shortcut" && Config.Target is not null && Host.TryGroup(this)) return;
        Host.Land(this);
    }

    private void SetScale(double scale) => Config.Size = Math.Clamp(scale, Widgets.MinScale, Widgets.MaxScale).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    private void AskCrop() => SliderDialog.Show("Recadrer l’image",
    [
        ("Zoom", 100, 400, Config.Number("zoom", 100), " %", v => Config.Set("zoom", v)),
        ("Gauche / droite", 0, 100, Config.Number("panx", 50), " %", v => Config.Set("panx", v)),
        ("Haut / bas", 0, 100, Config.Number("pany", 50), " %", v => Config.Set("pany", v))
    ], Rebuild, Changed);

    private void AskButtonColors()
    {
        ColorPicker.Part Of(string name, string option) =>
            new(name, Config.Get(option, "") is { Length: > 0 } color ? color : null, c => Config.Set(option, c));
        new ColorPicker(Config.Type == "music" ? "Couleur des boutons" : "Couleur du jour",
            Config.Type == "music" ? [Of("Lecture", "accent"), Of("Flèches", "arrows")] : [Of("Jour", "accent")], Rebuild, Changed).ShowNear(this);
    }

    // D'où part le widget : il y revient s'il n'y a pas la place où on le lâche.
    internal Point DragStart { get; private set; }

    // Vrai si on a appuyé longtemps sans bouger.
    internal bool Drag()
    {
        DragStart = new Point(Left, Top);
        Host.ReadIcons();
        var held = false;
        var (x, y) = (Left, Top);
        var press = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        press.Tick += (_, _) =>
        {
            press.Stop();
            if (Math.Abs(Left - x) + Math.Abs(Top - y) >= 4) return;
            held = true;
            Host.Select(this);
        };
        press.Start();
        var handle = new WindowInteropHelper(this).Handle;
        GetWindowRect(handle, out var rect);
        GetCursorPos(out var cursor);
        grab = (cursor.X - rect.Left, cursor.Y - rect.Top);
        var source = HwndSource.FromHwnd(handle);
        source?.AddHook(OnMoving);
        dragging = true;
        Host.Lift(this);
        try { DragMove(); } catch (InvalidOperationException) { }
        dragging = false;
        DesktopPin.Drop();
        press.Stop();
        source?.RemoveHook(OnMoving);
        Host.EndDrag();
        return held;
    }

    // ---------- Agrandir par les coins et par les bords ----------

    private FrameworkElement body = null!;
    private readonly Grid frame = new() { Margin = new Thickness(18), Visibility = Visibility.Collapsed };

    internal bool Selected
    {
        get => frame.Visibility == Visibility.Visible;
        set
        {
            frame.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            foreach (var side in sides) side.Visibility = Widgets.CanStretch(Config) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void BuildFrame()
    {
        frame.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Stroke = Brushes.White, StrokeThickness = 2, RadiusX = 14, RadiusY = 14, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.6 }
        });
        // Tout le bord s'attrape, pas seulement le trait du milieu. Les coins passent par-dessus.
        foreach (var (across, far) in new[] { (true, false), (true, true), (false, false), (false, true) })
        {
            var side = new Border
            {
                Margin = across ? new Thickness(-10, 0, -10, 0) : new Thickness(0, -10, 0, -10), Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Width = across ? 20 : double.NaN, Height = across ? double.NaN : 20,
                HorizontalAlignment = !across ? HorizontalAlignment.Stretch : far ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = across ? VerticalAlignment.Stretch : far ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                Cursor = across ? Cursors.SizeWE : Cursors.SizeNS,
                Child = new Border
                {
                    Width = across ? 10 : 26, Height = across ? 26 : 10, CornerRadius = new CornerRadius(5), Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0x59, 0x8F)), BorderThickness = new Thickness(2.5),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            Grip(side, () => StartStretch(across, far), Stretch, EndStretch);
            sides.Add(side);
            frame.Children.Add(side);
        }
        foreach (var (right, down) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            // Zone à attraper plus large que le rond qu'on voit.
            var corner = new Border
            {
                Width = 30, Height = 30, Margin = new Thickness(-15), Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), CornerRadius = new CornerRadius(15),
                HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = down ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                Cursor = right == down ? Cursors.SizeNWSE : Cursors.SizeNESW,
                Child = new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromRgb(0xE8, 0x59, 0x8F)), StrokeThickness = 3 }
            };
            Grip(corner, () => StartResize(right, down), Resize, EndResize);
            frame.Children.Add(corner);
        }
    }

    private readonly List<Border> sides = [];

    // Une poignée : on appuie, on tire, on lâche.
    private void Grip(Border handle, Action start, Action<Point> move, Action end)
    {
        handle.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (SecondPress(Environment.TickCount64)) return;
            start();
            handle.CaptureMouse();
        };
        handle.MouseMove += (_, _) =>
        {
            if (!handle.IsMouseCaptured) return;
            GetCursorPos(out var cursor);
            var dpi = VisualTreeHelper.GetDpi(this);
            move(new Point(cursor.X / dpi.DpiScaleX, cursor.Y / dpi.DpiScaleY));
        };
        handle.MouseLeftButtonUp += (_, e) => { e.Handled = true; handle.ReleaseMouseCapture(); };
        handle.LostMouseCapture += (_, _) => end();
    }

    // Un bord qu'on tire : celui d'en face ne bouge pas, et l'autre dimension non plus.
    private (bool Across, bool Far, Rect Card, double Main, double From, double Now)? stretch;

    internal void StartStretch(bool across, bool far)
    {
        var card = new Rect(Left + 18, Top + 18, ActualWidth - 36, ActualHeight - 36);
        var main = Widgets.Part(Config, card.Size);
        var from = Widgets.Stretched(Config, across ? "wide" : "high");
        stretch = (across, far, card, across ? main.Width : main.Height, from, from);
    }

    internal void Stretch(Point cursor)
    {
        if (stretch is not { } s) return;
        var (near, length) = s.Across ? (s.Card.X, s.Card.Width) : (s.Card.Y, s.Card.Height);
        var anchor = s.Far ? near : near + length;
        // Ce qui ne s'étire pas : le nom d'un groupe, le bord d'un polaroid.
        var rest = length - s.Main;
        Rect At(double k)
        {
            var size = rest + s.Main * k / s.From;
            var start = s.Far ? anchor : anchor - size;
            return s.Across ? new(start, s.Card.Y, size, s.Card.Height) : new(s.Card.X, start, s.Card.Width, size);
        }
        double For(double line) => ((line - anchor) * (s.Far ? 1 : -1) - rest) * s.From / s.Main;
        var wanted = For(s.Across ? cursor.X : cursor.Y);
        // Comme par les coins : case par case, et on s'arrête contre ce qui est déjà là.
        var now = (s.Across ? GridOverlay.Lines() : GridOverlay.Rows()).Select(For)
            .Where(k => k is >= Widgets.MinStretch and <= Widgets.MaxStretch)
            .Append(s.From).Where(k => k <= s.From || Host.Fits(this, At(k), s.Card)).MinBy(k => Math.Abs(k - wanted));
        Host.ShowGhost(At(now));
        if (Math.Abs(now - s.Now) < 0.001) return;
        stretch = s with { Now = now };
        Config.Set(s.Across ? "wide" : "high", Math.Abs(now - 1) < 0.005 ? 1 : now);
        Redraw();
        UpdateLayout();
        if (s.Across) Left = s.Far ? anchor - 18 : anchor - ActualWidth + 18;
        else Top = s.Far ? anchor - 18 : anchor - ActualHeight + 18;
    }

    internal void EndStretch()
    {
        if (stretch is not { } s) return;
        stretch = null;
        Host.EndDrag();
        if (Math.Abs(s.Now - s.From) < 0.001) return;
        lastPress = long.MinValue / 2;
        Host.KeepInside(this);
    }

    // Redessine le widget sans lâcher la poignée qu'on tient.
    private void Redraw()
    {
        StopTimers();
        var grid = (Grid)Content;
        grid.Children.Remove(body);
        body = Widgets.Build(this);
        grid.Children.Insert(0, body);
    }

    // Le coin opposé ne bouge pas.
    private (bool Right, bool Down, Point Anchor, Size Card, double Scale, double Ratio)? resize;

    private bool marginInside;

    internal void StartResize(bool right, bool down)
    {
        marginInside = body.Margin == new Thickness(0);
        var card = new Size(ActualWidth - 36, ActualHeight - 36);
        resize = (right, down, new Point(right ? Left + 18 : Left + ActualWidth - 18, down ? Top + 18 : Top + ActualHeight - 18), card, Widgets.Scale(Config.Size), 1);
    }

    internal void Resize(Point cursor)
    {
        if (resize is not { } r) return;
        // La distance le long de la diagonale : le widget garde ses proportions.
        var dx = (cursor.X - r.Anchor.X) * (r.Right ? 1 : -1);
        var dy = (cursor.Y - r.Anchor.Y) * (r.Down ? 1 : -1);
        var ratio = (dx * r.Card.Width + dy * r.Card.Height) / (r.Card.Width * r.Card.Width + r.Card.Height * r.Card.Height);
        Rect At(double k) => new(r.Right ? r.Anchor.X : r.Anchor.X - r.Card.Width * k, r.Down ? r.Anchor.Y : r.Anchor.Y - r.Card.Height * k, r.Card.Width * k, r.Card.Height * k);
        var before = At(1);
        // Case par case : le bord qu'on tire se cale toujours sur une ligne du quadrillage.
        // Il s'arrête contre les autres widgets, les icônes et le bord de l'écran.
        var wanted = ratio;
        ratio = GridOverlay.Lines().Select(x => (x - r.Anchor.X) * (r.Right ? 1 : -1) / r.Card.Width)
            .Where(k => k >= Widgets.MinScale / r.Scale && k <= Widgets.MaxScale / r.Scale)
            .Append(1).Where(k => k <= 1 || Host.Fits(this, At(k), before)).MinBy(k => Math.Abs(k - wanted));
        resize = r with { Ratio = ratio };
        // Pendant le geste on étire l'image du widget ; il est redessiné net quand on lâche.
        body.LayoutTransform = new ScaleTransform(ratio, ratio);
        // Un groupe a sa marge invisible à l'intérieur : elle s'étire avec lui, on la ramène à sa taille.
        if (marginInside) body.Margin = new Thickness(18 * (1 - ratio));
        UpdateLayout();
        Anchor(r.Right, r.Down, r.Anchor);
        Host.ShowGhost(At(ratio));
    }

    private void Anchor(bool right, bool down, Point anchor)
    {
        Left = right ? anchor.X - 18 : anchor.X - ActualWidth + 18;
        Top = down ? anchor.Y - 18 : anchor.Y - ActualHeight + 18;
    }

    internal void EndResize()
    {
        if (resize is not { } r) return;
        resize = null;
        Host.EndDrag();
        if (Math.Abs(r.Ratio - 1) < 0.005)
        {
            body.LayoutTransform = Transform.Identity;
            if (marginInside) body.Margin = new Thickness(0);
            return;
        }
        lastPress = long.MinValue / 2;
        SetScale(r.Scale * r.Ratio);
        Rebuild();
        UpdateLayout();
        Anchor(r.Right, r.Down, r.Anchor);
        Host.KeepInside(this);
    }

    // Windows annonce chaque déplacement avant de le faire : on le garde exactement sous la souris.
    // On repart toujours de la souris, sinon les corrections s'additionnent et l'appli se décale.
    private IntPtr OnMoving(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x0216) return IntPtr.Zero;
        GetCursorPos(out var cursor);
        var rect = Marshal.PtrToStructure<NativeRect>(lParam);
        var (width, height) = (rect.Right - rect.Left, rect.Bottom - rect.Top);
        rect.Left = cursor.X - grab.X;
        rect.Top = cursor.Y - grab.Y;
        rect.Right = rect.Left + width;
        rect.Bottom = rect.Top + height;
        Marshal.StructureToPtr(rect, lParam, false);
        handled = true;
        return new IntPtr(1);
    }

    private (int X, int Y) grab;
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);

    private void Changed()
    {
        Host.Save();
        Rebuild();
        // Changer une couleur ou la taille ne déplace pas le widget ; on le garde juste dans l'écran.
        Dispatcher.InvokeAsync(() => Host.KeepInside(this), DispatcherPriority.Loaded);
    }

    // Un autre style n'a pas la même forme : il lui faut une place libre.
    private void ChangeStyle(string style)
    {
        if (Widgets.StyleOf(Config) == style) return;
        Widgets.SetStyle(Config, style);
        Host.Save();
        Rebuild();
        Dispatcher.InvokeAsync(() => Host.SnapToGrid(this), DispatcherPriority.Loaded);
    }

    private void Option(string key, string value)
    {
        Config.Set(key, value);
        Changed();
    }

    // Le clic droit ne montre que ce qui sert. Un réglage rare n'apparaît que s'il a déjà été changé, pour pouvoir revenir en arrière.
    private void BuildMenu()
    {
        var menu = ContextMenu!;
        menu.Items.Clear();
        if (Config.Type != "photo")
        {
            var styles = new MenuItem { Header = "Style" };
            foreach (var (key, label) in Widgets.Styles(Config.Type))
                styles.Items.Add(Item(label, () => ChangeStyle(key), Widgets.StyleOf(Config) == key));
            menu.Items.Add(styles);
        }
        switch (Config.Type)
        {
            case "photo":
                menu.Items.Add(Item("Choisir une image ou un GIF…", () => Widgets.ChoosePhoto(this)));
                menu.Items.Add(Item("Diaporama d’un dossier…", () => Widgets.ChooseSlideshow(this)));
                if (Config.Get("folder", "").Length > 0)
                {
                    menu.Items.Add(Choices("Changer d’image toutes les", [("1", "1 minute"), ("5", "5 minutes"), ("15", "15 minutes"), ("60", "1 heure")], "interval", "5"));
                    menu.Items.Add(Item("Arrêter le diaporama", () => { Config.Set("folder", (string?)null); Changed(); }));
                }
                if ((Config.Image is not null || Config.Get("folder", "").Length > 0) && Config.Get("fit", "Remplir") != "Entière")
                    menu.Items.Add(Item("Recadrer l’image…", AskCrop));
                if (Config.Image is not null) menu.Items.Add(Item("Enlever l’image", () => { Config.Image = null; Changed(); }));
                menu.Items.Add(new Separator());
                menu.Items.Add(Choices("Forme", [("Carré", "Carrée"), ("Rond", "Ronde"), ("Portrait", "Portrait"), ("Paysage", "Paysage")], "shape", "Carré"));
                menu.Items.Add(Choices("Cadre", [("Aucun", "Aucun"), ("Fin", "Fin"), ("Polaroid", "Polaroid"), ("Tableau", "Tableau")], "frame", "Fin"));
                if (Config.Get("frame", "Fin") == "Polaroid")
                {
                    menu.Items.Add(Item("Écrire une légende…", () => Ask("Légende de l’image", "caption", "")));
                    if (Config.Options.ContainsKey("tilt")) menu.Items.Add(Choices("Inclinaison", [("-6", "Penchée à gauche"), ("0", "Droite"), ("6", "Penchée à droite")], "tilt", "0"));
                }
                if (Config.Options.ContainsKey("fit")) menu.Items.Add(Choices("Ajustement", [("Remplir", "Remplir le cadre"), ("Entière", "Image entière")], "fit", "Remplir"));
                break;
            case "shortcut":
                menu.Items.Add(Item("Choisir une appli ou un fichier…", () => Widgets.ChooseTarget(this)));
                menu.Items.Add(Item("Renommer…", () => Ask("Nom du raccourci", "name", "")));
                if (Config.Options.ContainsKey("showname")) menu.Items.Add(Toggle("Afficher le nom", "showname", Config.Get("style", "Logo") == "Logo" ? "non" : "oui"));
                if (Config.Target is not null) menu.Items.Add(Item("Enlever l’appli", () => { Config.Target = null; Changed(); }));
                break;
            case "group":
                menu.Items.Add(Item("Ouvrir", () => Widgets.OpenGroup(this)));
                menu.Items.Add(Item("Renommer…", () => Ask("Nom du groupe", "name", "Groupe")));
                menu.Items.Add(Item("Ajouter des applis…", () => Widgets.AddToGroup(this)));
                if (!Config.Targets.Contains(DesktopIcons.RecycleBin))
                    menu.Items.Add(Item("Ajouter la corbeille", () => { Config.Targets.Add(DesktopIcons.RecycleBin); Changed(); }));
                if (Config.Targets.Count > 0)
                {
                    var remove = new MenuItem { Header = "Retirer du groupe" };
                    foreach (var target in Config.Targets.ToList())
                        remove.Items.Add(Item(Widgets.NameOf(target), () => Host.RemoveFromGroup(this, target)));
                    menu.Items.Add(remove);
                }
                menu.Items.Add(Item("Dégrouper", () => Host.Ungroup(this)));
                break;
            case "clock":
                if (Config.Options.ContainsKey("format")) menu.Items.Add(Choices("Format", [("24", "24 h"), ("12", "12 h (AM/PM)")], "format", "24"));
                if (Config.Options.ContainsKey("seconds")) menu.Items.Add(Toggle("Secondes", "seconds", "non"));
                if (Config.Options.ContainsKey("date")) menu.Items.Add(Toggle("Date", "date", "oui"));
                if (Config.Options.ContainsKey("align")) menu.Items.Add(Choices("Alignement", [("Gauche", "À gauche"), ("Centre", "Au centre"), ("Droite", "À droite")], "align", "Gauche"));
                if (Config.Options.ContainsKey("weight")) menu.Items.Add(Choices("Chiffres", [("Gras", "Gras"), ("Fins", "Fins")], "weight", "Gras"));
                break;
            case "notes":
                if (Widgets.StyleOf(Config) != "Postit") menu.Items.Add(Item("Renommer…", () => Ask("Titre des notes", "title", "Notes")));
                if (Widgets.StyleOf(Config) == "Liste" && Config.Text.Contains(Widgets.Done))
                    menu.Items.Add(Item("Enlever ce qui est coché", () => { Config.Text = string.Join('\n', Widgets.LinesOf(Config).Where(l => !l.StartsWith(Widgets.Done))); Changed(); }));
                menu.Items.Add(Choices("Taille du texte", [("Petit", "Petit"), ("Normal", "Normal"), ("Grand", "Grand")], "textsize", "Normal"));
                break;
            case "calendar":
                if (Config.Options.ContainsKey("weekstart")) menu.Items.Add(Choices("La semaine commence le", [("Lundi", "Lundi"), ("Dimanche", "Dimanche")], "weekstart", "Lundi"));
                break;
            case "music":
                if (Config.Options.ContainsKey("cover")) menu.Items.Add(Toggle("Pochette", "cover", "oui"));
                if (Config.Options.ContainsKey("controls")) menu.Items.Add(Toggle("Boutons", "controls", "oui"));
                if (Config.Options.ContainsKey("time")) menu.Items.Add(Toggle("Durée du morceau", "time", "oui"));
                break;
        }
        menu.Items.Add(new Separator());


        var look = new MenuItem { Header = "Apparence" };
        var colors = new MenuItem { Header = "Couleur" };
        foreach (var theme in Widgets.Themes)
            colors.Items.Add(Item(theme, () => { Config.Theme = theme; Changed(); }, Config.Theme == theme));
        colors.Items.Add(new Separator());
        colors.Items.Add(Item("Ma couleur…", PickColor, Config.Theme == "Perso"));
        look.Items.Add(colors);
        if (Config.Type is "music" or "calendar")
        {
            look.Items.Add(Item(Config.Type == "music" ? "Couleur des boutons…" : "Couleur du jour…", AskButtonColors));
        }
        var opacity = new MenuItem { Header = "Transparence" };
        foreach (var (value, label) in Widgets.Opacities)
            opacity.Items.Add(Item(label, () => { Config.Opacity = value; Changed(); }, Math.Abs(Config.Opacity - value) < 0.01));
        look.Items.Add(opacity);
        var corners = new MenuItem { Header = "Coins" };
        foreach (var (key, label) in Widgets.Corners)
            corners.Items.Add(Item(label, () => { Config.Corner = key; Changed(); }, Config.Corner == key));
        look.Items.Add(corners);
        var fonts = new MenuItem { Header = "Police" };
        foreach (var (key, label) in Widgets.Fonts)
            fonts.Items.Add(Item(label, () => { Config.Font = key; Changed(); }, Config.Font == key));
        look.Items.Add(fonts);
        if (Widgets.Stretched(Config, "wide") != 1 || Widgets.Stretched(Config, "high") != 1)
            look.Items.Add(Item("Remettre sa forme normale", () => { Config.Set("wide", (string?)null); Config.Set("high", (string?)null); Changed(); }));
        if (!Config.Shadow) look.Items.Add(Item("Ombre", () => { Config.Shadow = !Config.Shadow; Changed(); }, Config.Shadow));
        if (Config.Type != "photo")
        {
            look.Items.Add(new Separator());
            look.Items.Add(Item("Image ou GIF de fond…", () => Widgets.ChooseBackground(this)));
            if (Config.Background is not null) look.Items.Add(Item("Recadrer l’image de fond…", AskCrop));
            if (Config.Background is not null) look.Items.Add(Item("Enlever l’image de fond", () => { Config.Background = null; Changed(); }));
        }
        menu.Items.Add(look);
        menu.Items.Add(new Separator());

        var add = new MenuItem { Header = "Ajouter un widget" };
        foreach (var (type, name) in Widgets.Catalog)
        {
            var item = new MenuItem { Header = name };
            foreach (var (key, label) in Widgets.Styles(type)) item.Items.Add(Item(label, () => Host.AddWidget(type, new Point(Left + 40, Top + 40), key)));
            add.Items.Add(item);
        }
        menu.Items.Add(add);
        menu.Items.Add(Item("Dupliquer ce widget", () => Host.Duplicate(Config)));
        menu.Items.Add(Item(Host.Board.Locked ? "Déverrouiller les widgets" : "Verrouiller les widgets", () => Host.SetLocked(!Host.Board.Locked)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Retirer ce widget", () => Host.RemoveWidget(this)));
    }

    private MenuItem Choices(string header, (string Key, string Label)[] options, string option, string fallback)
    {
        var item = new MenuItem { Header = header };
        var current = Config.Get(option, fallback);
        foreach (var (key, label) in options)
            item.Items.Add(Item(label, () => Option(option, key), current == key));
        return item;
    }

    private MenuItem Toggle(string header, string option, string fallback)
    {
        var on = Config.Get(option, fallback) == "oui";
        return Item(header, () => Option(option, on ? "non" : "oui"), on);
    }

    private void Ask(string title, string option, string fallback)
    {
        var answer = Prompt(title, Config.Get(option, fallback));
        if (answer is null) return;
        Option(option, answer.Trim());
    }

    private void PickColor()
    {
        var before = (Config.Theme, Config.CustomColor);
        new ColorPicker("Ma couleur", [new("Widget", before.Theme == "Perso" ? before.CustomColor : null, color =>
            (Config.Theme, Config.CustomColor) = color is null ? (before.Theme == "Perso" ? "Nuit" : before.Theme, before.CustomColor) : ("Perso", color))],
            Rebuild, Changed).ShowNear(this);
    }

    // Petite fenêtre pour taper un texte (nom, titre, légende).
    private static string? Prompt(string title, string current)
    {
        var box = new TextBox { Text = current, FontSize = 15, Padding = new Thickness(8, 6, 8, 6), MinWidth = 300 };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Annuler", IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 5, 10, 5) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = false
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return window.ShowDialog() == true ? box.Text : null;
    }

    private static MenuItem Item(string header, Action action, bool isChecked = false)
    {
        var item = new MenuItem { Header = header, IsChecked = isChecked };
        item.Click += (_, _) => action();
        return item;
    }
}
