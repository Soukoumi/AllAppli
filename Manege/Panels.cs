using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Manege.Services;
using Windows.Devices.Radios;
using Path = System.IO.Path;

namespace Manege;

// Ce que tous les panneaux ont en commun : la même matière que la barre, posés juste au-dessus d'elle.
internal abstract class Panel2 : Window
{
    protected const double Gap = 8;
    internal static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    internal static readonly FontFamily Letters = new("Segoe UI Variable Text, Segoe UI");
    protected static readonly Brush Dim = Solid(0xB4, 255, 255, 255), Field = Solid(0x1A, 255, 255, 255), Hover = Solid(0x24, 255, 255, 255), Edge = Solid(0x26, 255, 255, 255), Alert = Solid(255, 0xE0, 0x30, 0x1E), Night = Solid(255, 0x1C, 0x17, 0x1A);
    protected readonly App Owner2;
    private readonly Border shell;
    private readonly double side;
    private bool closing;

    internal static Brush Solid(byte a, byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromArgb(a, r, g, b)); s.Freeze(); return s; }

    // side : 0 tout à gauche, 1 tout à droite.
    protected Panel2(App owner, double width, double side)
    {
        (Owner2, this.side) = (owner, side);
        (Title, WindowStyle, AllowsTransparency, Background, ResizeMode) = ("Manège", WindowStyle.None, true, null, ResizeMode.NoResize);
        (ShowInTaskbar, Topmost, Width, SizeToContent) = (false, true, width, SizeToContent.Height);
        (Foreground, FontFamily, FontSize) = (Brushes.White, Letters, 14);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = shell = new Border { CornerRadius = new CornerRadius(12), BorderBrush = Edge, BorderThickness = new Thickness(1), ClipToBounds = true, RenderTransform = new TranslateTransform() };
        Deactivated += (_, _) => Leave();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Leave(); } };
        SizeChanged += (_, _) => Put();
    }

    protected void Fill(UIElement content, double padding = 18) => shell.Child = new Border { Padding = new Thickness(padding), Child = content };

    private void Put()
    {
        var (w, h) = (SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        Left = Gap + (w - 2 * Gap - ActualWidth) * side;
        Top = h - BarView.Low - Gap - ActualHeight;
        if (ActualHeight > 0) shell.Background = Matter.At(new Rect(Left / w, Math.Max(0, Top / h), ActualWidth / w, Math.Min(1, ActualHeight / h)));
        if (Config.Capture) Top = -5000;
    }

    protected virtual void Refresh() { }

    internal void Come()
    {
        closing = false;
        Refresh();
        Show();
        if (!Config.Capture) { Activate(); Windows32.TakeFocus(new System.Windows.Interop.WindowInteropHelper(this).Handle); }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        shell.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
    }

    internal void Leave()
    {
        if (closing || !IsVisible) return;
        closing = true;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(90));
        fade.Completed += (_, _) => { if (closing) { closing = false; Hide(); } };
        BeginAnimation(OpacityProperty, fade);
    }

    internal bool Open => IsVisible && !closing;

    // ——— Les petites pièces ———

    protected static TextBlock Say(string text, double size = 14, bool strong = false, Brush? color = null) => new()
    {
        Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = color ?? Brushes.White,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    protected static TextBlock Glyph(string code, double size = 16) => new() { Text = code, FontFamily = Glyphs, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    protected static Border Key2(UIElement content, Action click, string? tip = null, double radius = 8, Brush? back = null)
    {
        var rest = back ?? Brushes.Transparent;
        var b = new Border { Child = content, Background = rest, CornerRadius = new CornerRadius(radius), Padding = new Thickness(10, 8, 10, 8), ToolTip = tip, Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => b.Background = Hover;
        b.MouseLeave += (_, _) => b.Background = rest;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    protected static DockPanel Row(params (UIElement Item, Dock Side)[] items)
    {
        var row = new DockPanel { LastChildFill = true };
        foreach (var (item, dock) in items) { DockPanel.SetDock(item, dock); row.Children.Add(item); }
        return row;
    }

    protected static Image Picture(BitmapSource? icon, double size)
    {
        var image = new Image { Source = icon, Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}

// Un curseur qu'on attrape n'importe où : volume, luminosité.
internal sealed class Slide : FrameworkElement
{
    private readonly Action<double> moved;
    private double at;
    internal Brush Color { get; init; } = Brushes.White;
    internal Action<double>? Released { get; set; }
    internal double At { get => at; set { if (!IsMouseCaptured) { at = Math.Clamp(value, 0, 1); InvalidateVisual(); } } }
    internal Slide(Action<double> moved) { this.moved = moved; Height = 34; Cursor = Cursors.Hand; }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var y = ActualHeight / 2;
        dc.PushOpacity(0.25);
        dc.DrawRoundedRectangle(Color, null, new Rect(0, y - 2, ActualWidth, 4), 2, 2);
        dc.Pop();
        if (at > 0) dc.DrawRoundedRectangle(Color, null, new Rect(0, y - 2, ActualWidth * at, 4), 2, 2);
        if (IsEnabled) dc.DrawEllipse(Color, null, new Point(Math.Clamp(ActualWidth * at, 7, Math.Max(7, ActualWidth - 7)), y), 7, 7);
    }

    private void To(double x) { at = Math.Clamp(x / Math.Max(1, ActualWidth), 0, 1); InvalidateVisual(); moved(at); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); To(e.GetPosition(this).X); }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) To(e.GetPosition(this).X); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!IsMouseCaptured) return; ReleaseMouseCapture(); Released?.Invoke(at); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { if (Released is not null) return; e.Handled = true; To((at + e.Delta / 120.0 * 0.02) * ActualWidth); }
}

// ——— Démarrer : toutes les applis, une recherche, et de quoi éteindre. ———
internal sealed class StartPanel : Panel2
{
    private const int Columns = 6;
    private readonly TextBox search = new() { Background = Brushes.Transparent, Foreground = Brushes.White, CaretBrush = Brushes.White, BorderThickness = default, FontSize = 17, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock hint = Say("Cherche une appli", 17, color: Dim), title = Say("", 13, color: Dim);
    private readonly WrapPanel grid = new();
    private readonly ScrollViewer scroll;
    private readonly Border more;
    private Action? first;
    private bool everything;

    internal StartPanel(App owner) : base(owner, 640, 0)
    {
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(3, 0, 0, 0);
        var box = new Grid();
        box.Children.Add(hint);
        box.Children.Add(search);
        var glass = Glyph("\uE721", 17);
        glass.Margin = new Thickness(2, 0, 12, 0);
        var bar = new Border { Background = Field, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 0, 12, 0), Height = 46, Child = Row((glass, Dock.Left), (box, Dock.Left)) };
        more = Key2(Say("", 13, color: Dim), () => { everything = !everything; Show2(); scroll!.ScrollToTop(); });
        (more.Padding, title.Margin) = (new Thickness(8, 4, 8, 4), new Thickness(8, 0, 0, 0));
        var top = Row((more, Dock.Right), (title, Dock.Left));
        top.Margin = new Thickness(0, 10, 0, 4);
        scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = grid, Focusable = false };
        scroll.PreviewMouseWheel += (_, e) => { e.Handled = true; scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta * 0.9); };

        var power = new StackPanel { Orientation = Orientation.Horizontal };
        power.Children.Add(Key2(Glyph("\uE72E"), () => { Leave(); if (!Config.Capture) LockWorkStation(); }, "Verrouiller"));
        power.Children.Add(Key2(Glyph("\uE708"), () => { Leave(); if (!Config.Capture) SetSuspendState(false, false, false); }, "Mettre en veille"));
        power.Children.Add(Sure("\uE777", "Redémarrer", "/r /t 0"));
        power.Children.Add(Sure("\uE7E8", "Éteindre", "/s /t 0"));
        var settings = Key2(Row((Glyph("\uE713"), Dock.Left), (new TextBlock { Text = "Paramètres", Margin = new Thickness(10, 0, 0, 0) }, Dock.Left)), () => Go("ms-settings:"));
        var files = Key2(Row((Glyph("\uE8B7"), Dock.Left), (new TextBlock { Text = "Mes fichiers", Margin = new Thickness(10, 0, 0, 0) }, Dock.Left)), () => Go("explorer.exe"));
        var foot = new Border { BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(0, 10, 0, 0), Child = Row((power, Dock.Right), (settings, Dock.Left), (files, Dock.Left), (new Border(), Dock.Left)) };

        var all = new StackPanel();
        foreach (var part in new UIElement[] { bar, top, scroll, foot }) all.Children.Add(part);
        Fill(all);
        search.TextChanged += (_, _) => { hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; Show2(); };
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) first?.Invoke(); };
    }

    // Éteindre ou redémarrer demande un deuxième clic.
    private Border Sure(string glyph, string what, string arguments)
    {
        var icon = Glyph(glyph);
        Border key = null!;
        var asked = false;
        key = Key2(icon, () =>
        {
            if (!asked) { asked = true; key.Child = Say(what + " ?", 13, true); return; }
            Leave();
            if (!Config.Capture) Process.Start(new ProcessStartInfo("shutdown.exe", arguments) { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
        }, what);
        IsVisibleChanged += (_, _) => { asked = false; key.Child = icon; };
        return key;
    }

    private void Go(string launch) { Leave(); Windows32.Launch(launch); }

    protected override void Refresh()
    {
        everything = false;
        Library.Load(() => { if (Open) Show2(); });
        if (search.Text.Length > 0) search.Text = ""; else Show2();
        scroll.ScrollToTop();
        Dispatcher.BeginInvoke(() => Keyboard.Focus(search), System.Windows.Threading.DispatcherPriority.Input);
    }

    internal void Type(string text) => search.Text = text;

    private static string Plain(string s) => new(s.Normalize(System.Text.NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    private static int Rank(string name, string wanted)
    {
        var (n, w) = (Plain(name), Plain(wanted));
        if (n.StartsWith(w, StringComparison.OrdinalIgnoreCase)) return 0;
        if (n.Contains(" " + w, StringComparison.OrdinalIgnoreCase)) return 1;
        return n.Contains(w, StringComparison.OrdinalIgnoreCase) ? 2 : 9;
    }

    private void Show2()
    {
        grid.Children.Clear();
        first = null;
        var wanted = search.Text.Trim();
        var usual = wanted.Length == 0 && !everything ? Library.Usual(Owner2.Settings) : [];
        // Sur un PC tout neuf, Windows n'a encore rien compté.
        var few = usual.Count >= 4;
        more.Visibility = wanted.Length == 0 && Library.All.Count > 0 && (few || everything) ? Visibility.Visible : Visibility.Hidden;
        ((TextBlock)more.Child).Text = everything ? "Seulement les miennes" : "Tout voir";
        scroll.Height = few || wanted.Length > 0 ? 296 : 412;
        var apps = wanted.Length == 0 ? few ? usual : Library.All : Library.All.Select(a => (App: a, Rank: Rank(a.Name, wanted))).Where(a => a.Rank < 9).OrderBy(a => a.Rank).Select(a => a.App).ToList();
        title.Text = Library.All.Count == 0 ? "Je cherche tes applis…" : wanted.Length == 0 ? few ? "Tes applis" : "Toutes les applis du PC" : apps.Count == 0 ? "Aucune appli avec ce nom" : "Entrée ouvre la première";
        foreach (var app in apps)
        {
            first ??= () => Go(app.Launch);
            var name = Say(app.Name, 12);
            (name.TextAlignment, name.Margin) = (TextAlignment.Center, new Thickness(0, 8, 0, 0));
            var stack = new StackPanel();
            stack.Children.Add(Picture(app.Icon, 38));
            stack.Children.Add(name);
            var tile = Key2(stack, () => Go(app.Launch), app.Name);
            (tile.Width, tile.Padding) = (602.0 / Columns, new Thickness(6, 12, 6, 10));
            if (wanted.Length > 0 && grid.Children.Count == 0) { tile.BorderBrush = Edge; tile.BorderThickness = new Thickness(1); }
            tile.MouseRightButtonUp += (_, e) => { e.Handled = true; Pin(tile, app); };
            grid.Children.Add(tile);
        }
        if (wanted.Length == 0 || apps.Count > 0) return;
        var ask = "https://www.google.com/search?q=" + Uri.EscapeDataString(wanted);
        first = () => Go(ask);
        grid.Children.Add(Key2(Row((Glyph("\uE774"), Dock.Left), (new TextBlock { Text = $"Chercher « {wanted} » sur Internet", Margin = new Thickness(10, 0, 0, 0) }, Dock.Left)), () => Go(ask)));
    }

    private void Pin(Border tile, Shortcut app)
    {
        var menu = new ContextMenu { PlacementTarget = tile };
        var item = new MenuItem { Header = "Garder dans la barre" };
        item.Click += (_, _) => Owner2.Pin(app.Launch);
        menu.Items.Add(item);
        if (!everything && search.Text.Length == 0)
        {
            var hide = new MenuItem { Header = "Ne plus montrer ici" };
            hide.Click += (_, _) => { Owner2.Settings.Unwanted.Add(app.Launch); Owner2.Settings.Save(); Show2(); };
            menu.Items.Add(hide);
        }
        else if (Owner2.Settings.Unwanted.Contains(app.Launch))
        {
            var back = new MenuItem { Header = "Remontrer dans mes applis" };
            back.Click += (_, _) => { Owner2.Settings.Unwanted.Remove(app.Launch); Owner2.Settings.Save(); };
            menu.Items.Add(back);
        }
        menu.IsOpen = true;
    }

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);
}

// ——— Réglages rapides : le Wi-Fi, le Bluetooth, le son, la lumière et la musique, sans passer par Windows. ———
internal sealed class QuickPanel : Panel2
{
    private readonly Border stage = new();
    private readonly StackPanel home = new();
    private readonly Player player;
    private readonly Border music;
    private readonly TextBlock speaker = Glyph("\uE995", 18), loud = Say("", 13, color: Dim), light = Say("", 13, color: Dim), battery = Say("", 13, color: Dim);
    private readonly Slide volume, bright;
    private readonly DockPanel brightRow;
    private readonly Tile2 wifi, blue, plane;
    private Radio? wifiRadio, blueRadio;
    private List<RadioKind> grounded = [];
    private readonly StackPanel mixer = new();
    private readonly ScrollViewer mixerScroll;
    private readonly System.Windows.Threading.DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, MixRow> rows = new(StringComparer.OrdinalIgnoreCase);
    // Change à chaque page ouverte : une recherche trop lente n'écrit pas sur la suivante.
    private int page;

    // Une tuile qu'on allume : blanche quand c'est allumé. State est vide sur les petites.
    private sealed record Tile2(Border Box, TextBlock Icon, TextBlock Name, TextBlock? State, TextBlock? Arrow)
    {
        internal void Light(bool on)
        {
            Box.Background = on ? Brushes.White : Field;
            foreach (var t in new[] { Icon, Name, Arrow }) if (t is not null) t.Foreground = on ? Night : Brushes.White;
            if (State is not null) State.Foreground = on ? Solid(0xB4, 0x1C, 0x17, 0x1A) : Dim;
        }
    }

    // Une appli dans la liste des sons.
    private sealed class MixRow
    {
        internal required AppSound App;
        internal required Slide Slide;
        internal required Image Icon;
        internal required TextBlock Loud;
        internal required string Name;
        internal required DockPanel Line;
    }

    internal QuickPanel(App owner) : base(owner, 380, 1)
    {
        player = new Player(Brushes.White, ShowMusic);
        music = new Border { Child = player, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 12), Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed };

        wifi = Wide("\uE701", "Wi-Fi", () => Switch(wifiRadio), "Voir les réseaux", WifiPage);
        blue = Wide("\uE702", "Bluetooth", () => Switch(blueRadio), "Voir les appareils", BluePage);
        var pair = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-4, -4, -4, 0) };
        pair.Children.Add(wifi.Box);
        pair.Children.Add(blue.Box);
        plane = Small("\uE709", "Mode avion", Fly);
        var trio = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 10) };
        trio.Children.Add(plane.Box);
        trio.Children.Add(Small("\uE722", "Capture", () => { Leave(); Windows32.Launch("ms-screenclip:"); }).Box);
        trio.Children.Add(Small("\uEBC6", "Projeter", () => { Leave(); WindowsBar.WindowsKey(WindowsBar.P); }).Box);

        volume = new Slide(v => { Status.SetVolume(v); ShowVolume(v, false); Owner2.View.Wake(); });
        bright = new Slide(v => { Status.SetBrightness((int)Math.Round(v * 100)); light.Text = $"{Math.Round(v * 100)} %"; });
        foreach (var t in new[] { loud, light }) { t.Width = 46; t.TextAlignment = TextAlignment.Right; }
        var mute = Key2(speaker, () => { if (Status.Volume is { } v) { Status.SetMute(!v.Mute); ShowVolume(v.Level, !v.Mute); Owner2.View.Wake(); } }, "Couper le son");
        (mute.Width, mute.Margin) = (40, new Thickness(-10, 0, 8, 0));
        var sun = Glyph("\uE706", 18);
        (sun.Width, sun.Margin, sun.TextAlignment) = (20, new Thickness(0, 0, 18, 0), TextAlignment.Center);
        var where = Key2(Glyph("\uE76C", 11), SoundPage, "Choisir la sortie du son");
        (where.Margin, where.Padding) = (new Thickness(4, 0, -8, 0), new Thickness(8, 9, 8, 9));
        brightRow = Row((sun, Dock.Left), (new Border { Width = 23 }, Dock.Right), (light, Dock.Right), (bright, Dock.Left));

        mixerScroll = new ScrollViewer { Content = mixer, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(0, 4, 0, 4) };
        watch.Tick += (_, _) =>
        {
            if (!Open) { watch.Stop(); return; }
            if (Status.Volume is { } v) { volume.At = v.Level; if (!volume.IsMouseCaptured) ShowVolume(v.Level, v.Mute); }
            ShowMixer();
            ShowMusic();
        };

        var more = Key2(Glyph("\uE713"), () => { Leave(); Windows32.Launch("ms-settings:"); }, "Paramètres");
        more.Margin = new Thickness(0, 0, -10, -8);
        var foot = Row((more, Dock.Right), (battery, Dock.Left));
        foot.Margin = new Thickness(0, 8, 0, 0);
        foreach (var part in new UIElement[] { music, pair, trio, Row((mute, Dock.Left), (where, Dock.Right), (loud, Dock.Right), (volume, Dock.Left)), brightRow, mixerScroll, foot }) home.Children.Add(part);
        stage.Child = home;
        Fill(stage);
    }

    private static Border Box(UIElement content, Action click, Thickness padding)
    {
        var box = new Border { Child = content, Background = Field, CornerRadius = new CornerRadius(8), Padding = padding, Margin = new Thickness(4), Cursor = Cursors.Hand };
        box.MouseLeftButtonUp += (_, _) => click();
        return box;
    }

    // Le corps de la tuile allume et éteint ; la flèche ouvre la liste.
    private static Tile2 Wide(string glyph, string name, Action click, string tip, Action list)
    {
        var (icon, title, state, arrow) = (Glyph(glyph, 18), Say(name, 14, true), Say("", 12, color: Dim), Glyph("\uE76C", 11));
        icon.Margin = new Thickness(0, 0, 10, 0);
        var words = new StackPanel { Children = { title, state } };
        var open = Key2(arrow, list, tip);
        (open.Padding, open.Margin) = (new Thickness(9, 0, 9, 0), new Thickness(2, 0, 0, 0));
        return new Tile2(Box(Row((icon, Dock.Left), (open, Dock.Right), (words, Dock.Left)), click, new Thickness(12, 10, 4, 10)), icon, title, state, arrow);
    }

    private static Tile2 Small(string glyph, string name, Action click)
    {
        var (icon, title) = (Glyph(glyph, 17), Say(name, 12));
        (title.HorizontalAlignment, title.Margin) = (HorizontalAlignment.Center, new Thickness(0, 5, 0, 0));
        return new Tile2(Box(new StackPanel { Children = { icon, title } }, click, new Thickness(4, 10, 4, 8)), icon, title, null, null);
    }

    // ——— Les listes, dans le même panneau ———

    private StackPanel NewPage(string title, string? settings)
    {
        (page, typing) = (page + 1, false);
        var list = new StackPanel();
        var back = Key2(Glyph("\uE72B", 14), Home, "Retour");
        back.Margin = new Thickness(-8, 0, 6, 0);
        var head = settings is null ? Row((back, Dock.Left), (Say(title, 15, true), Dock.Left))
            : Row((back, Dock.Left), (Key2(Glyph("\uE713", 15), () => { Leave(); Windows32.Launch(settings); }, "Plus de réglages"), Dock.Right), (Say(title, 15, true), Dock.Left));
        head.Margin = new Thickness(0, -6, -8, 6);
        var scroll = new ScrollViewer { Content = list, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(-8, 0, -8, 0) };
        scroll.PreviewMouseWheel += (_, e) => { e.Handled = true; scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta * 0.7); };
        stage.Child = new StackPanel { Children = { head, scroll } };
        return list;
    }

    private void Home() { (page, typing) = (page + 1, false); stage.Child = home; ShowRadios(); }

    private static TextBlock Hint(string text) => new() { Text = text, Foreground = Dim, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 6, 10, 8) };

    private static Border Line(string glyph, string name, string? note, Action click)
    {
        var icon = Glyph(glyph, 17);
        (icon.Width, icon.Margin, icon.TextAlignment) = (20, new Thickness(0, 0, 12, 0), TextAlignment.Center);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Say(name) } };
        if (note is not null) words.Children.Add(Say(note, 12, color: Dim));
        return Key2(Row((icon, Dock.Left), (words, Dock.Left)), click);
    }

    internal static string Waves(int bars) => bars >= 4 ? "\uE701" : bars == 3 ? "\uE874" : bars == 2 ? "\uE873" : "\uE872";

    private async void WifiPage()
    {
        var list = NewPage("Wi-Fi", "ms-settings:network-wifi");
        var mine = page;
        list.Children.Add(Hint("Je cherche les réseaux…"));
        // Ceux que Windows connaît déjà tout de suite, puis une vraie recherche.
        foreach (var scan in new[] { false, true })
        {
            var spots = await Wifi.ListAsync(scan);
            // Quelqu'un tape un mot de passe : on ne lui enlève pas la ligne sous les doigts.
            if (mine != page || typing) return;
            if (spots is null || spots.Count == 0 && scan)
            {
                list.Children.Clear();
                list.Children.Add(Hint(wifiRadio?.State != RadioState.On ? "Le Wi-Fi est coupé." : spots is null ? "Windows ne me laisse pas voir les réseaux." : "Aucun réseau autour."));
                if (wifiRadio?.State == RadioState.On) list.Children.Add(Line("\uE701", "Ouvrir la liste de Windows", null, () => { Leave(); Windows32.Launch("ms-availablenetworks:"); }));
                return;
            }
            if (spots.Count == 0) continue;
            list.Children.Clear();
            foreach (var spot in spots) list.Children.Add(SpotLine(spot));
            if (!scan) list.Children.Add(Hint("Je cherche les autres…"));
        }
    }

    private bool typing;

    private StackPanel SpotLine(Wifi.Spot spot)
    {
        var whole = new StackPanel();
        var state = spot.Here ? "Connecté" : spot.Known ? "Déjà utilisé" : spot.Locked ? "Mot de passe" : "Ouvert à tous";
        TextBlock note = null!;
        var row = Line(Waves(spot.Bars), spot.Name, state, () =>
        {
            if (whole.Children.Count > 1) { whole.Children.RemoveRange(1, 1); typing = false; return; }
            if (spot.Here) { whole.Children.Add(Button("Se déconnecter", () => { Wifi.Leave(); WifiLater(); })); return; }
            if (spot.Locked && !spot.Known && !Wifi.Simple(spot)) { Leave(); Windows32.Launch("ms-availablenetworks:"); return; }
            if (spot.Known || !spot.Locked) { whole.Children.Add(Button("Se connecter", () => Join(null))); return; }
            typing = true;
            var box = new PasswordBox { Background = Brushes.Transparent, Foreground = Brushes.White, CaretBrush = Brushes.White, BorderThickness = default, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 14 };
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
            var ok = Button("OK", Go);
            ok.Margin = new Thickness(8, 0, 0, 0);
            var line = Row((ok, Dock.Right), (new Border { Background = Field, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 10, 0), Height = 36, Child = box }, Dock.Left));
            line.Margin = new Thickness(42, 2, 10, 8);
            whole.Children.Add(line);
            Dispatcher.BeginInvoke(() => Keyboard.Focus(box), System.Windows.Threading.DispatcherPriority.Input);
            void Go() { if (box.Password.Length >= 8) Join(box.Password); else note.Text = "Au moins 8 caractères"; }
        });
        note = (TextBlock)((StackPanel)((DockPanel)row.Child).Children[1]).Children[1];
        whole.Children.Add(row);
        return whole;

        async void Join(string? password)
        {
            typing = false;
            if (whole.Children.Count > 1) whole.Children.RemoveRange(1, 1);
            note.Text = "Connexion…";
            if (await Wifi.JoinAsync(spot, password)) WifiLater();
            else note.Text = password is null ? "Ça n'a pas marché" : "Ça n'a pas marché, vérifie le mot de passe";
        }

        async void WifiLater() { var mine = page; await Task.Delay(600); if (mine == page && Open) WifiPage(); }

        static Border Button(string text, Action click)
        {
            var words = Say(text, 13, true, Night);
            var key = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 14, 9), Margin = new Thickness(42, 2, 10, 8), HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand, Child = words };
            key.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
            return key;
        }
    }

    private async void BluePage()
    {
        var list = NewPage("Bluetooth", "ms-settings:bluetooth");
        var mine = page;
        list.Children.Add(Hint("Je regarde tes appareils…"));
        var devices = await Bluetooth.ListAsync();
        if (mine != page) return;
        list.Children.Clear();
        if (devices.Count == 0) list.Children.Add(Hint(blueRadio is null ? "Ce PC n'a pas de Bluetooth." : "Aucun appareil associé."));
        // Windows ne laisse pas les applis brancher un appareil : le clic ouvre sa page.
        if (blueRadio is { State: not RadioState.On }) list.Children.Add(Hint("Le Bluetooth est coupé."));
        foreach (var (name, on) in devices) list.Children.Add(Line("\uE702", name, on ? "Connecté" : "Pas connecté", Settings));
        list.Children.Add(Line("\uE710", "Ajouter un appareil", null, Settings));
        void Settings() { Leave(); Windows32.Launch("ms-settings:bluetooth"); }
    }

    private async void SoundPage()
    {
        var list = NewPage("Sortie du son", "ms-settings:sound");
        var mine = page;
        var outputs = await Outputs.ListAsync();
        if (mine != page) return;
        if (outputs.Count == 0) list.Children.Add(Hint("Aucune sortie de son."));
        foreach (var (id, name, here) in outputs) list.Children.Add(Line(here ? "\uE73E" : "\uE995", name, here ? "Le son sort ici" : null, () => { Outputs.Choose(id); Home(); }));
    }

    // ——— Ce qu'on allume et qu'on éteint ———

    private async void Switch(Radio? radio)
    {
        if (radio is null) return;
        await Status.SwitchAsync(radio);
        await Task.Delay(300);
        ShowRadios();
    }

    // Coupe tout, puis rallume seulement ce qui l'était.
    private async void Fly()
    {
        var radios = await Status.RadiosAsync();
        var on = radios.Where(r => r.State == RadioState.On).ToList();
        if (on.Count > 0) grounded = [.. on.Select(r => r.Kind)];
        foreach (var radio in on.Count > 0 ? on : radios.Where(r => grounded.Count == 0 ? r.Kind == RadioKind.WiFi : grounded.Contains(r.Kind))) await Status.SwitchAsync(radio);
        await Task.Delay(300);
        ShowRadios();
    }

    private void ShowVolume(double level, bool mute)
    {
        speaker.Text = VolumeGlyph(level, mute);
        loud.Text = mute ? "Coupé" : $"{Math.Round(level * 100)} %";
    }

    internal static string VolumeGlyph(double level, bool mute) => mute ? "\uE74F" : level <= 0.005 ? "\uE992" : level < 0.34 ? "\uE993" : level < 0.67 ? "\uE994" : "\uE995";

    protected override void Refresh()
    {
        Home();
        if (Status.Volume is { } v) { volume.At = v.Level; ShowVolume(v.Level, v.Mute); }
        battery.Text = Status.Battery is { } p ? p.Charging ? $"Batterie {p.Percent} %, branchée" : $"Batterie {p.Percent} %" : "Branché sur secteur";
        ShowMixer();
        mixerScroll.ScrollToTop();
        watch.Start();
        ShowMusic();
        ShowLight();
    }

    // Les applis qui ont du son, rangées par nom pour que rien ne saute sous la souris. Les sons de Windows à la fin.
    private void ShowMixer()
    {
        if (rows.Values.Any(r => r.Slide.IsMouseCaptured)) return;
        var now = new Dictionary<string, AppSound>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in Mixer.Read()) now[app.Owner is { } o ? o.AppId ?? o.Exe : ""] = app;
        var changed = false;
        foreach (var gone in rows.Keys.Where(k => !now.ContainsKey(k)).ToList()) changed |= rows.Remove(gone);
        foreach (var (key, app) in now)
        {
            if (rows.TryGetValue(key, out var row)) row.App = app;
            else { rows[key] = row = NewRow(app); changed = true; }
            try { ShowLoud(row, app.Level, app.Mute); } catch { }
        }
        if (!changed) return;
        mixer.Children.Clear();
        foreach (var row in rows.OrderBy(r => r.Key.Length == 0).ThenBy(r => r.Value.Name, StringComparer.CurrentCultureIgnoreCase)) mixer.Children.Add(row.Value.Line);
        mixerScroll.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private MixRow NewRow(AppSound app)
    {
        var known = app.Owner is { } owner ? Owner2.Describe(owner) : null;
        var name = known?.Name ?? "Windows";
        var icon = Picture(known?.Icon ?? ImageService.ShellIcon(Path.Combine(Environment.SystemDirectory, "SndVol.exe"), 64), 20);
        var (label, loud) = (Say(name, 13), Say("", 13, color: Dim));
        (label.Width, label.Margin, label.ToolTip) = (92, new Thickness(0, 0, 10, 0), name);
        (loud.Width, loud.TextAlignment) = (46, TextAlignment.Right);
        MixRow row = null!;
        var slide = new Slide(v => { row.App.Set(v); ShowLoud(row, v, false); });
        var key = Key2(icon, () =>
        {
            try { var mute = !row.App.Mute; row.App.SetMute(mute); ShowLoud(row, row.App.Level, mute); } catch { }
        }, "Couper ou remettre " + name);
        (key.Width, key.Padding, key.Margin) = (40, new Thickness(0, 7, 0, 7), new Thickness(-10, 0, 6, 0));
        return row = new MixRow { App = app, Slide = slide, Icon = icon, Loud = loud, Name = name, Line = Row((key, Dock.Left), (label, Dock.Left), (loud, Dock.Right), (slide, Dock.Left)) };
    }

    private static void ShowLoud(MixRow row, double level, bool mute)
    {
        row.Slide.At = level;
        row.Icon.Opacity = row.Slide.Opacity = mute ? 0.35 : 1;
        row.Loud.Text = mute ? "Coupé" : $"{Math.Round(level * 100)} %";
    }

    private async void ShowLight()
    {
        var now = await Status.BrightnessAsync();
        brightRow.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
        if (now is { } n) { bright.At = n / 100.0; light.Text = $"{n} %"; }
    }

    private async void ShowRadios()
    {
        var net = Status.Network;
        var radios = await Status.RadiosAsync();
        (wifiRadio, blueRadio) = (radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi), radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth));
        Paint(wifi, wifiRadio, net is { Wifi: true } ? net.Name : "Activé");
        Paint(blue, blueRadio, "Activé");
        plane.Light(radios.Count > 0 && radios.All(r => r.State != RadioState.On));
        static void Paint(Tile2 tile, Radio? radio, string on)
        {
            var lit = radio?.State == RadioState.On;
            tile.State!.Text = radio is null ? "Absent" : lit ? on : "Coupé";
            tile.Light(lit);
        }
    }

    private async void ShowMusic()
    {
        var now = await Music.NowAsync();
        music.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
        if (now is not null) player.Show(now);
    }
}

// ——— La flèche : les applis qui tournent en fond. ———
internal sealed class HiddenPanel : Panel2
{
    private readonly StackPanel list = new();

    internal HiddenPanel(App owner) : base(owner, 300, 0.9)
    {
        var title = Say("En arrière-plan", 13, color: Dim);
        title.Margin = new Thickness(10, 4, 0, 8);
        var all = new StackPanel();
        all.Children.Add(title);
        var scroll = new ScrollViewer { Content = list, MaxHeight = 500, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        scroll.PreviewMouseWheel += (_, e) => { e.Handled = true; scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta * 0.7); };
        all.Children.Add(scroll);
        var windows = Key2(Say("Afficher les icônes de Windows", 13, color: Dim), () => { Leave(); Owner2.ShowWindowsBar(); });
        all.Children.Add(new Border { BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(0, 6, 0, 0), Child = windows });
        Fill(all, 10);
    }

    protected override void Refresh()
    {
        list.Children.Clear();
        foreach (var (id, (name, count)) in Owner2.Missed)
        {
            var place = "shell:AppsFolder\\" + id;
            var logo = Picture(ImageService.ShellIcon(place, 64), 24);
            logo.Margin = new Thickness(0, 0, 12, 0);
            var number = new Border { Background = Alert, CornerRadius = new CornerRadius(9), MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, Child = Say(count.ToString(), 11, true) };
            ((TextBlock)number.Child).HorizontalAlignment = HorizontalAlignment.Center;
            list.Children.Add(Key2(Row((logo, Dock.Left), (number, Dock.Right), (Say(name), Dock.Left)), () => { Leave(); Windows32.Launch(place); }, "Cette appli t'a envoyé quelque chose"));
        }
        // Montrées, donc vues.
        Owner2.Missed.Clear();
        Owner2.View.Wake();
        var apps = Library.InBackground();
        if (apps.Count == 0 && list.Children.Count == 0) list.Children.Add(new TextBlock { Text = "Aucune appli en fond.", Margin = new Thickness(10, 4, 0, 8) });
        foreach (var app in apps)
        {
            var name = Say(app.Name, 14);
            var icon = Picture(app.Icon, 24);
            icon.Margin = new Thickness(0, 0, 12, 0);
            var row = Key2(Row((icon, Dock.Left), (name, Dock.Left)), () => { Leave(); Owner2.ShowHidden(app); }, "Clic pour l'ouvrir, clic droit pour la fermer");
            row.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                var menu = new ContextMenu { PlacementTarget = row };
                var item = new MenuItem { Header = $"Forcer {app.Name} à se fermer" };
                item.Click += (_, _) => { foreach (var id in app.Processes) try { using var p = Process.GetProcessById(id); p.Kill(); } catch { } Refresh(); };
                menu.Items.Add(item);
                menu.IsOpen = true;
            };
            list.Children.Add(row);
        }
    }
}

// ——— L'heure : le mois. ———
internal sealed class MonthPanel : Panel2
{
    private readonly TextBlock month = Say("", 15, true), today = Say("", 20, true);
    private readonly System.Windows.Controls.Primitives.UniformGrid days = new() { Columns = 7 };
    private DateTime shown;

    internal MonthPanel(App owner) : base(owner, 330, 1)
    {
        var back = Key2(Glyph("\uE76B", 12), () => Show2(shown.AddMonths(-1)), "Mois d'avant");
        var next = Key2(Glyph("\uE76C", 12), () => Show2(shown.AddMonths(1)), "Mois suivant");
        var head = Row((next, Dock.Right), (back, Dock.Right), (month, Dock.Left));
        head.Margin = new Thickness(8, 14, 0, 6);
        today.Margin = new Thickness(8, 0, 0, 0);
        var news = Key2(Say("Notifications de Windows", 13, color: Dim), () => { Leave(); WindowsBar.WindowsKey(WindowsBar.N); });
        var all = new StackPanel();
        foreach (var part in new UIElement[] { today, head, days, new Border { BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 10, 0, -6), Padding = new Thickness(0, 6, 0, 0), Child = news } }) all.Children.Add(part);
        Fill(all, 16);
        MouseWheel += (_, e) => Show2(shown.AddMonths(e.Delta > 0 ? -1 : 1));
    }

    protected override void Refresh() => Show2(DateTime.Today);

    private static string Upper(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];

    private void Show2(DateTime date)
    {
        shown = new DateTime(date.Year, date.Month, 1);
        var culture = CultureInfo.CurrentCulture;
        today.Text = Upper(DateTime.Today.ToString("dddd d MMMM", culture));
        month.Text = Upper(shown.ToString("MMMM yyyy", culture));
        days.Children.Clear();
        var start = (int)culture.DateTimeFormat.FirstDayOfWeek;
        for (var i = 0; i < 7; i++) days.Children.Add(Cell(culture.DateTimeFormat.ShortestDayNames[(start + i) % 7], Dim, null));
        var day = shown.AddDays(-(((int)shown.DayOfWeek - start + 7) % 7));
        for (var i = 0; i < 42; i++, day = day.AddDays(1))
            days.Children.Add(Cell(day.Day.ToString(), day == DateTime.Today ? Night : day.Month == shown.Month ? Brushes.White : Solid(0x58, 255, 255, 255), day == DateTime.Today ? Brushes.White : null));
    }

    private static Grid Cell(string text, Brush color, Brush? back)
    {
        var cell = new Grid { Height = 36 };
        if (back is not null) cell.Children.Add(new Rectangle { Fill = back, Width = 34, Height = 34, RadiusX = 8, RadiusY = 8 });
        var t = Say(text, 13, back is not null, color);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        cell.Children.Add(t);
        return cell;
    }
}
