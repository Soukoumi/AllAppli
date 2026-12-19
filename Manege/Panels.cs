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
    protected static readonly Brush Dim = Solid(0xB4, 255, 255, 255), Field = Solid(0x1A, 255, 255, 255), Hover = Solid(0x24, 255, 255, 255), Edge = Solid(0x26, 255, 255, 255);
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
    internal Brush Color { get; set; } = Brushes.White;
    internal double At { get => at; set { if (!IsMouseCaptured) { at = Math.Clamp(value, 0, 1); InvalidateVisual(); } } }
    internal Slide(Action<double> moved) { this.moved = moved; Height = 34; Cursor = Cursors.Hand; }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var y = ActualHeight / 2;
        dc.DrawRoundedRectangle(Panel2.Solid(0x2E, 255, 255, 255), null, new Rect(0, y - 4, ActualWidth, 8), 4, 4);
        if (at > 0) dc.DrawRoundedRectangle(Color, null, new Rect(0, y - 4, Math.Max(8, ActualWidth * at), 8), 4, 4);
        dc.DrawEllipse(Brushes.White, null, new Point(Math.Clamp(ActualWidth * at, 8, Math.Max(8, ActualWidth - 8)), y), 8, 8);
    }

    private void To(double x) { at = Math.Clamp(x / Math.Max(1, ActualWidth), 0, 1); InvalidateVisual(); moved(at); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); To(e.GetPosition(this).X); }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) To(e.GetPosition(this).X); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnMouseWheel(MouseWheelEventArgs e) { e.Handled = true; To((at + e.Delta / 120.0 * 0.02) * ActualWidth); }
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

// ——— Réglages rapides : la musique, le volume, la lumière, le Wi-Fi et le Bluetooth. ———
internal sealed class QuickPanel : Panel2
{
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock song = Say("", 15, true), artist = Say("", 13, color: Dim), play = Glyph("\uE768", 18), speaker = Glyph("\uE995", 18), loud = Say("", 13, color: Dim), light = Say("", 13, color: Dim);
    private readonly Border music;
    private readonly Slide volume, bright;
    private readonly DockPanel brightRow;
    private readonly (Border Tile, TextBlock Name, TextBlock State) wifi, blue;
    private readonly TextBlock battery = Say("", 13, color: Dim);
    private Radio? wifiRadio, blueRadio;
    private readonly StackPanel mixer = new();
    private readonly ScrollViewer mixerScroll;
    private readonly System.Windows.Threading.DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, MixRow> rows = new(StringComparer.OrdinalIgnoreCase);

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

    internal QuickPanel(App owner) : base(owner, 372, 1)
    {
        var art = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(8), Background = Field, Margin = new Thickness(0, 0, 14, 0), Child = cover };
        cover.Clip = new RectangleGeometry(new Rect(0, 0, 64, 64), 8, 8);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-10, 2, 0, 0) };
        buttons.Children.Add(Key2(Glyph("\uE892"), () => Press(Music.Previous), "Morceau d'avant"));
        buttons.Children.Add(Key2(play, () => Press(Music.Toggle), "Lecture ou pause"));
        buttons.Children.Add(Key2(Glyph("\uE893"), () => Press(Music.Next), "Morceau suivant"));
        var words = new StackPanel();
        words.Children.Add(song);
        words.Children.Add(artist);
        words.Children.Add(buttons);
        music = new Border { Child = Row((art, Dock.Left), (words, Dock.Left)), Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };

        volume = new Slide(v => { Status.SetVolume(v); ShowVolume(v, false); Owner2.View.Wake(); });
        bright = new Slide(v => { Status.SetBrightness((int)Math.Round(v * 100)); light.Text = $"{Math.Round(v * 100)} %"; });
        var sun = Glyph("\uE706", 18);
        foreach (var t in new[] { loud, light }) { t.Width = 46; t.TextAlignment = TextAlignment.Right; }
        var mute = Key2(speaker, () => { if (Status.Volume is { } v) { Status.SetMute(!v.Mute); ShowVolume(v.Level, !v.Mute); Owner2.View.Wake(); } }, "Couper le son");
        foreach (var b in new[] { mute }) { b.Width = 40; b.Margin = new Thickness(-10, 0, 8, 0); }
        sun.Width = 20; sun.Margin = new Thickness(0, 0, 18, 0);
        sun.TextAlignment = TextAlignment.Center;
        brightRow = Row((sun, Dock.Left), (light, Dock.Right), (bright, Dock.Left));
        brightRow.Margin = new Thickness(0, 10, 0, 0);

        mixerScroll = new ScrollViewer { Content = mixer, MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(0, 6, 0, 0) };
        watch.Tick += (_, _) =>
        {
            if (!Open) { watch.Stop(); return; }
            if (Status.Volume is { } v) { volume.At = v.Level; if (!volume.IsMouseCaptured) ShowVolume(v.Level, v.Mute); }
            ShowMixer();
        };

        wifi = Tile("\uE701", "Wi-Fi", () => Switch(wifiRadio), "ms-settings:network-wifi");
        blue = Tile("\uE702", "Bluetooth", () => Switch(blueRadio), "ms-settings:bluetooth");
        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-4, 14, -4, 0) };
        tiles.Children.Add(wifi.Tile);
        tiles.Children.Add(blue.Tile);

        var more = Key2(Glyph("\uE713"), () => { Leave(); Windows32.Launch("ms-settings:"); }, "Paramètres");
        more.Margin = new Thickness(0, 0, -10, -8);
        var foot = Row((more, Dock.Right), (battery, Dock.Left));
        foot.Margin = new Thickness(0, 10, 0, 0);
        var all = new StackPanel();
        foreach (var part in new UIElement[] { music, Row((mute, Dock.Left), (loud, Dock.Right), (volume, Dock.Left)), mixerScroll, brightRow, tiles, foot }) all.Children.Add(part);
        Fill(all);
    }

    private (Border, TextBlock, TextBlock) Tile(string glyph, string name, Action click, string settings)
    {
        var icon = Glyph(glyph, 18);
        icon.Margin = new Thickness(2, 0, 12, 0);
        var (title, state) = (Say(name, 14, true), Say("", 12, color: Dim));
        var words = new StackPanel();
        words.Children.Add(title);
        words.Children.Add(state);
        var tile = new Border { Child = Row((icon, Dock.Left), (words, Dock.Left)), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 11, 10, 11), Margin = new Thickness(4), Cursor = Cursors.Hand, ToolTip = "Clic droit : choisir " + (name == "Wi-Fi" ? "un réseau" : "un appareil") };
        tile.MouseLeftButtonUp += (_, _) => click();
        tile.MouseRightButtonUp += (_, _) => { Leave(); Windows32.Launch(settings); };
        return (tile, title, state);
    }

    private async void Press(Func<Task> what) { await what(); await Task.Delay(350); ShowMusic(); }

    private async void Switch(Radio? radio)
    {
        if (radio is null) return;
        await Status.SwitchAsync(radio);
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
        var (a, b) = Owner2.View.Tones;
        var brush = new LinearGradientBrush(a, b, 0);
        brush.Freeze();
        (volume.Color, bright.Color) = (brush, brush);
        if (Status.Volume is { } v) { volume.At = v.Level; ShowVolume(v.Level, v.Mute); }
        battery.Text = Status.Battery is { } p ? p.Charging ? $"Batterie {p.Percent} %, branchée" : $"Batterie {p.Percent} %" : "Branché sur secteur";
        foreach (var row in rows.Values) row.Slide.Color = brush;
        ShowMixer();
        mixerScroll.ScrollToTop();
        watch.Start();
        ShowRadios();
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
        var slide = new Slide(v => { row.App.Set(v); ShowLoud(row, v, false); }) { Color = volume.Color };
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
        Paint(wifi, wifiRadio = await Status.RadioAsync(RadioKind.WiFi), net is { Wifi: true } ? net.Name : "Activé");
        Paint(blue, blueRadio = await Status.RadioAsync(RadioKind.Bluetooth), "Activé");
        void Paint((Border Tile, TextBlock Name, TextBlock State) t, Radio? radio, string on)
        {
            var lit = radio?.State == RadioState.On;
            t.State.Text = radio is null ? "Absent" : lit ? on : "Coupé";
            t.Tile.Background = lit ? Tint(Owner2.View.Tones.Item1, 0x70) : Field;
        }
    }

    private static Brush Tint(Color c, byte alpha) => Solid(alpha, c.R, c.G, c.B);

    private async void ShowMusic()
    {
        var now = await Music.NowAsync();
        music.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
        if (now is null) return;
        (song.Text, artist.Text, cover.Source) = (now.Title, now.Artist, now.Cover);
        play.Text = now.Playing ? "\uE769" : "\uE768";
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
        var apps = Library.InBackground();
        if (apps.Count == 0) list.Children.Add(new TextBlock { Text = "Aucune appli en fond.", Margin = new Thickness(10, 4, 0, 8) });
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
        var (a, _) = Owner2.View.Tones;
        for (var i = 0; i < 42; i++, day = day.AddDays(1))
            days.Children.Add(Cell(day.Day.ToString(), day.Month == shown.Month ? Brushes.White : Solid(0x58, 255, 255, 255), day == DateTime.Today ? Solid(0xA0, a.R, a.G, a.B) : null));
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
