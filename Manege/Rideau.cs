using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Manege.Services;

namespace Manege;

// La barre tirée jusqu'en haut de l'écran : la musique avec ses paroles, et les fenêtres ouvertes, une à une.
// La fenêtre glisse derrière la barre, qui reste à sa place : rien n'est redessiné pendant qu'elle monte.
internal sealed class Rideau : Window
{
    private const double Grip = 28, Gap = 26;

    private sealed class Page(AppEntry app, IntPtr window)
    {
        internal readonly AppEntry App = app;
        internal readonly IntPtr Window = window;
        internal IntPtr Thumb;
        internal (int X, int Y) Size;
        internal string Title = "";
        internal Rect Now = Rect.Empty, Goal;
    }

    private readonly App owner;
    private readonly BarView bar;
    private readonly IntPtr handle, above;
    private readonly double wide = SystemParameters.PrimaryScreenWidth, high = SystemParameters.PrimaryScreenHeight, unit;
    private readonly Brush ink = BarView.Ink, pale = BarView.Shade;
    private readonly Layer swell, scene;
    private readonly Canvas music = new();
    private readonly Border art;
    private readonly TextBlock note;
    private readonly Player player;
    private readonly Canvas words = new() { ClipToBounds = true };
    private readonly StackPanel rows = new();
    private readonly TextBlock hint = new() { Text = "Paroles décalées ? Clique sur la ligne chantée.", FontSize = 13 };
    private readonly TranslateTransform scroll = new();
    private readonly List<Page> pages = [];
    private int at, drawn = -1, said = -1;
    private double up, grow;
    private double? goal;
    private bool landed, closed;
    private IntPtr behind;
    private const int Ready = 3;
    private int frames;
    private TimeSpan last;
    private long songAt, wordsAt, windowsAt, wheelAt;
    private Music.Song? song;
    private Lyrics.Line[]? lines;
    private Rect cross;
    private bool onCross;
    private Page? pressed;
    private (double Y, double Up, double Moved, double Last, long Time, double Speed)? hand;

    internal bool Landed => landed;

    private sealed class Layer(Action<DrawingContext> draw) : FrameworkElement { protected override void OnRender(DrawingContext dc) => draw(dc); }

    internal Rideau(App owner, IntPtr above)
    {
        (this.owner, this.above, bar) = (owner, above, owner.View);
        unit = high / 864;
        (Title, WindowStyle, ResizeMode, ShowInTaskbar, ShowActivated, Topmost) = ("Manège", WindowStyle.None, ResizeMode.NoResize, false, false, true);
        (FontFamily, Foreground, Width, Height, Left) = (Panel2.Letters, ink, wide, high, 0);
        Background = bar.Cloth;

        swell = new Layer(dc => { if (landed) bar.DrawSound(dc, new Rect(0, high - Swell, wide, Swell)); }) { Width = wide, Height = high, IsHitTestVisible = false };
        scene = new Layer(DrawPages) { Width = wide, Height = high, IsHitTestVisible = false };
        note = new TextBlock { Text = "\uE8D6", FontFamily = Panel2.Glyphs, FontSize = 64 * unit, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        art = new Border { Width = 250 * unit, Height = 250 * unit, CornerRadius = new CornerRadius(12), Child = note };
        player = new Player(ink, () => songAt = 0, true) { Width = 300 * unit };
        rows.RenderTransform = scroll;
        words.Children.Add(rows);
        hint.Foreground = pale;
        foreach (var part in new UIElement[] { art, player, words, hint }) music.Children.Add(part);
        var root = new Canvas();
        root.Children.Add(swell);
        root.Children.Add(scene);
        root.Children.Add(music);
        var tab = new Border { Width = 64, Height = 5, CornerRadius = new CornerRadius(2.5), Background = ink, IsHitTestVisible = false };
        Canvas.SetLeft(tab, wide / 2 - 32);
        Canvas.SetTop(tab, 10);
        root.Children.Add(tab);
        Content = root;

        handle = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(handle).AddHook(OnMessage);
        HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = bar.BarTone;
        ReadSong();
        ReadWindows();
        at = Math.Max(0, pages.FindIndex(p => p.Window == Windows32.Foreground));
        Aim();
        // WPF ne dessine que ce qui est à l'écran : elle se prépare donc à sa place du haut, invisible, sinon le bas monterait tout noir.
        Top = Config.Capture ? -5000 : 0;
        Veil(1);
        Show();
        CompositionTarget.Rendering += OnFrame;
        Closed += (_, _) =>
        {
            closed = true;
            CompositionTarget.Rendering -= OnFrame;
            foreach (var page in pages) Apercu.Unhook(page.Thumb);
            bar.Clear = false;
        };
    }

    private void Veil(int on) { if (!closed) Apercu.Veil(handle, on); }

    // Toujours juste derrière la barre, même quand on lui donne la main.
    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x0046) Windows32.StayUnder(l, above);
        return IntPtr.Zero;
    }

    // ——— Monter et redescendre ———

    private void Put() { if (frames < Ready) return; Top = (Config.Capture ? -5000 : 0) + (high - BarView.High) * (1 - up); }

    private double MouseY => Windows32.Cursor().Y / VisualTreeHelper.GetDpi(this).DpiScaleX;

    internal void Take() => TakeAt(MouseY);
    internal void Drag() => DragTo(MouseY);

    internal void TakeAt(double y)
    {
        hand = (y, up, 0, y, Stopwatch.GetTimestamp(), 0);
        goal = null;
        Lift();
    }

    internal void DragTo(double y)
    {
        if (hand is not { } h) return;
        var now = Stopwatch.GetTimestamp();
        var ms = Math.Max(4, Stopwatch.GetElapsedTime(h.Time, now).TotalMilliseconds);
        hand = h with { Moved = Math.Max(h.Moved, Math.Abs(y - h.Y)), Last = y, Time = now, Speed = h.Speed * 0.6 + (y - h.Last) / ms * 0.4 };
        up = Math.Clamp(h.Up + (h.Y - y) / (high - BarView.High), 0, 1);
        Put();
    }

    // Un petit coup suffit ; sinon, c'est la moitié du chemin qui décide. Un simple clic fait tout le trajet.
    internal void Release()
    {
        if (hand is not { } h) return;
        hand = null;
        var speed = Stopwatch.GetElapsedTime(h.Time).TotalMilliseconds > 90 ? 0 : h.Speed;
        Settle(h.Moved < 5 ? h.Up < 0.5 : Math.Abs(speed) > 0.5 ? speed < 0 : up > 0.5);
    }

    internal void Settle(bool open) { hand = null; goal = open ? 1 : 0; if (!open) Lift(); }

    // Dès que le rideau bouge, la barre reprend son propre fond.
    private void Lift() => bar.Clear = landed = false;

    private void Land()
    {
        landed = bar.Clear = true;
        if (Config.Capture) return;
        Activate();
        Windows32.TakeFocus(handle);
        behind = Windows32.Foreground;
    }

    private double Swell => BarView.High + (high - BarView.High) * 0.45 * grow;

    private void OnFrame(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == last) return;
        var f = last == default ? 1 : Math.Min(4, (time - last).TotalMilliseconds / 16.67);
        last = time;
        if (frames < Ready && ++frames == Ready) { Put(); Veil(0); }
        Step(f, Environment.TickCount64);
    }

    internal void Step(double f, long now)
    {
        if (goal is { } to)
        {
            up += (to - up) * (1 - Math.Pow(0.8, f));
            if (Math.Abs(to - up) < 0.0008) (up, goal) = (to, null);
            Put();
            if (goal is null && to == 0) { Close(); return; }
            if (goal is null) Land();
        }
        if (grow != (landed ? 1 : 0))
        {
            grow = landed ? grow + (1 - grow) * (1 - Math.Pow(0.88, f)) : 0;
            if (grow > 0.998) grow = 1;
            drawn = -1;
        }
        if (drawn != bar.Frames) { drawn = bar.Frames; swell.InvalidateVisual(); }
        Move(f);
        if (now - songAt > 250) { songAt = now; ReadSong(); }
        if (now - wordsAt > 80) { wordsAt = now; Sing(); }
        if (now - windowsAt < 400) return;
        windowsAt = now;
        ReadWindows();
        // Une fenêtre vient de passer devant : on la laisse voir.
        if (landed && !Config.Capture && Windows32.Foreground != behind && Windows32.Front() is not null) Settle(false);
    }

    // ——— La musique et ses paroles ———

    private void ReadSong()
    {
        var now = bar.Song;
        if (now is not null) player.Show(now);
        if (now?.Large != song?.Large || now?.Cover != song?.Cover || song is null)
        {
            var image = now?.Large ?? now?.Cover;
            art.Background = image is null ? BarView.Tile : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            note.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        }
        var turned = now is null != song is null;
        song = now;
        if (turned || songAt == 0) { music.Visibility = song is null ? Visibility.Collapsed : Visibility.Visible; Aim(); }
        if (!ReferenceEquals(bar.Words, lines) || rows.Tag is null) { lines = bar.Words; Write(); }
    }

    private void Write()
    {
        rows.Tag = this;
        rows.Children.Clear();
        said = -1;
        var (top, tall, side) = (56 * unit, 330 * unit, 96 * unit);
        var (cover, text) = (art.Width, player.Width);
        // Sans paroles, la pochette et ses boutons se mettent au milieu.
        var left = lines is null ? (wide - cover - text - 64 * unit) / 2 : side;
        Canvas.SetLeft(art, left);
        Canvas.SetTop(art, top + (tall - cover) / 2);
        player.Measure(new Size(text, double.PositiveInfinity));
        Canvas.SetLeft(player, left + cover + 64 * unit);
        Canvas.SetTop(player, top + (tall - player.DesiredSize.Height) / 2);
        words.Visibility = lines is null ? Visibility.Collapsed : Visibility.Visible;
        hint.Visibility = lines is [{ Next: not null }, ..] && song is not null && !Lyrics.IsFixed(song) ? Visibility.Visible : Visibility.Collapsed;
        if (lines is null) return;
        var from = left + cover + text + 128 * unit;
        (words.Width, words.Height) = (Math.Max(100, wide - side - from), tall);
        rows.Width = words.Width;
        Canvas.SetLeft(words, from);
        Canvas.SetTop(words, top);
        Canvas.SetLeft(hint, from);
        Canvas.SetTop(hint, top - 24);
        for (var i = 0; i < lines.Length; i++)
        {
            var (index, line) = (i, lines[i]);
            var row = new TextBlock { Cursor = Cursors.Hand, Text = line.Text, FontSize = 27 * unit, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Opacity = 0, Padding = new Thickness(0, 7 * unit, 0, 7 * unit), Visibility = line.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
            row.MouseLeftButtonUp += (_, e) => { if (hand is not null) return; e.Handled = true; Tune(index); };
            rows.Children.Add(row);
        }
        rows.Measure(new Size(rows.Width, double.PositiveInfinity));
        rows.Arrange(new Rect(rows.DesiredSize));
        Sing();
    }

    internal void Tune(int line) { owner.Retime(s => Lyrics.Tune(s, line)); ReadSong(); }

    private void Sing()
    {
        if (lines is null || song is null) return;
        if (rows.Children.Count == 0) return;
        var now = Lyrics.At(lines, song.Position) is { } line ? Array.IndexOf(lines, line) : -1;
        var fresh = ((TextBlock)rows.Children[0]).Tag is null;
        if (now == said && !fresh) return;
        said = now;
        // La ligne chantée au milieu. Celles qui dépasseraient en haut ou en bas ne se montrent pas à moitié.
        var spots = rows.Children.Cast<TextBlock>().Select(LayoutInformation.GetLayoutSlot).ToArray();
        var middle = now < 0 ? words.Height / 2 : spots[now].Top + spots[now].Height / 2;
        var y = words.Height / 2 - middle;
        if (fresh) { scroll.BeginAnimation(TranslateTransform.YProperty, null); scroll.Y = y; }
        else scroll.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        for (var i = 0; i < spots.Length; i++)
        {
            var row = (TextBlock)rows.Children[i];
            var wanted = spots[i].Top + y < -1 || spots[i].Bottom + y > words.Height + 1 ? 0 : i == now ? 1 : 0.36;
            if (row.Tag is double known && known == wanted) continue;
            row.Tag = wanted;
            if (fresh) row.Opacity = wanted;
            else row.BeginAnimation(OpacityProperty, new DoubleAnimation(wanted, TimeSpan.FromMilliseconds(260)));
        }
    }

    // ——— Les fenêtres ———

    private void ReadWindows()
    {
        var open = owner.OpenWindows().ToList();
        var here = at < pages.Count ? pages[at].Window : IntPtr.Zero;
        var changed = false;
        foreach (var gone in pages.Where(p => !open.Exists(o => o.Window == p.Window)).ToList()) { Apercu.Unhook(gone.Thumb); pages.Remove(gone); changed = true; }
        foreach (var (app, window) in open.Where(o => !pages.Exists(p => p.Window == o.Window))) { pages.Add(new Page(app, window) { Thumb = Apercu.Hook(handle, window) }); changed = true; }
        // Dans le même ordre que sur la barre.
        pages.Sort((a, b) => open.FindIndex(o => o.Window == a.Window) - open.FindIndex(o => o.Window == b.Window));
        foreach (var page in pages)
        {
            var (title, size) = (Windows32.TitleOf(page.Window), Apercu.SizeOf(page.Thumb));
            if (title == page.Title && size == page.Size) continue;
            (page.Title, page.Size, changed) = (title, size, true);
        }
        if (!changed) return;
        var same = pages.FindIndex(p => p.Window == here);
        at = same >= 0 ? same : Math.Clamp(at, 0, Math.Max(0, pages.Count - 1));
        Aim();
    }

    // Où va chaque fenêtre : celle du milieu en grand, les autres de plus en plus petites, posées sur la même ligne.
    private void Aim()
    {
        var (w, h) = song is null ? (1080 * unit, 608 * unit) : (604 * unit, 340 * unit);
        w = Math.Min(w, wide * 0.73);
        var floor = high - BarView.High - 84;   // La place du nom, au-dessus de la bulle de la barre.
        for (var side = -1; side <= 1; side += 2)
        {
            var edge = 0.0;
            for (var i = at; i >= 0 && i < pages.Count; i += side)
            {
                var page = pages[i];
                var far = Math.Abs(i - at);
                var part = far == 0 ? 1 : Math.Max(0.42, 0.72 - 0.06 * far);
                var shape = page.Size.Y == 0 ? 1.6 : (double)page.Size.X / page.Size.Y;
                var width = Math.Min(w, h * shape) * part;
                var x = far == 0 ? (wide - width) / 2 : side > 0 ? edge + Gap : edge - Gap - width;
                page.Goal = new Rect(x, floor - width / shape, width, width / shape);
                edge = side > 0 ? x + width : x;
            }
        }
        scene.InvalidateVisual();
    }

    private void Move(double f)
    {
        var part = 1 - Math.Pow(0.76, f);
        var moved = false;
        foreach (var page in pages)
        {
            var (now, to) = (page.Now, page.Goal);
            if (now == to) continue;
            moved = true;
            if (now.IsEmpty || Math.Abs(now.X - to.X) + Math.Abs(now.Width - to.Width) + Math.Abs(now.Height - to.Height) < 0.4) page.Now = to;
            else
            {
                var tall = now.Height + (to.Height - now.Height) * part;
                page.Now = new Rect(now.X + (to.X - now.X) * part, to.Bottom - tall, now.Width + (to.Width - now.Width) * part, tall);
            }
            Apercu.Place(page.Thumb, page.Now, VisualTreeHelper.GetDpi(this).DpiScaleX, page.Size.Y > 0 && page.Now.Right > 0 && page.Now.Left < wide);
        }
        if (moved) scene.InvalidateVisual();
    }

    private void DrawPages(DrawingContext dc)
    {
        cross = Rect.Empty;
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var spot = page.Now;
            if (spot.IsEmpty || spot.Right < 0 || spot.Left > wide) continue;
            if (page.Size.Y == 0)
            {
                // Une fenêtre réduite dont Windows n'a plus l'image : le logo de l'appli.
                dc.DrawRoundedRectangle(BarView.Tile, null, spot, 9, 9);
                Logo(new Rect(spot.X + spot.Width / 2 - 32, spot.Y + spot.Height / 2 - 32, 64, 64));
            }
            var center = i == at;
            var name = new FormattedText(center && page.Title.Length > 0 ? page.Title : page.App.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, BarView.Face, 14, center ? ink : pale, VisualTreeHelper.GetDpi(this).PixelsPerDip)
                { MaxTextWidth = Math.Max(90, spot.Width - (center ? 64 : 26)), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            var whole = 26 + name.Width + (center ? 38 : 0);
            var (x, y) = (spot.X + (spot.Width - whole) / 2, spot.Bottom + 25);
            Logo(new Rect(x, y - 9, 18, 18));
            dc.DrawText(name, new Point(x + 26, y - name.Height / 2));
            if (!center) continue;
            cross = new Rect(x + whole - 28, y - 14, 28, 28);
            if (onCross) dc.DrawRoundedRectangle(BarView.Alert, null, cross, 6, 6);
            var pen = new Pen(onCross ? Brushes.White : ink, 1.3);
            var (c, r) = (new Point(cross.X + 14, cross.Y + 14), 4.5);
            dc.DrawLine(pen, new Point(c.X - r, c.Y - r), new Point(c.X + r, c.Y + r));
            dc.DrawLine(pen, new Point(c.X - r, c.Y + r), new Point(c.X + r, c.Y - r));

            void Logo(Rect box) { if (page.App.Icon is { } icon) dc.DrawImage(icon, BarView.Fit(icon, box)); }
        }
    }

    private void Turn(int by) { var to = Math.Clamp(at + by, 0, Math.Max(0, pages.Count - 1)); if (to != at) { at = to; Aim(); } }

    private void Open(Page page) { Windows32.Show(page.Window); Settle(false); }

    // Une appli cliquée sur la barre vient au milieu ; si elle y est déjà, elle s'ouvre.
    internal void Go(AppEntry app)
    {
        if (at < pages.Count && pages[at].App == app) { Open(pages[at]); return; }
        if (pages.FindIndex(p => p.App == app) is >= 0 and var i) Turn(i - at);
    }

    // ——— La souris et le clavier ———

    private Page? PageAt(Point p) => pages.Find(x => !x.Now.IsEmpty && x.Now.Contains(p));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (p.Y < Grip) { CaptureMouse(); Take(); return; }
        pressed = PageAt(p);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (hand is not null) { Drag(); return; }
        var p = e.GetPosition(this);
        var over = cross.Contains(p);
        if (over != onCross) { onCross = over; scene.InvalidateVisual(); }
        Cursor = p.Y < Grip ? Cursors.SizeNS : over || PageAt(p) is not null ? Cursors.Hand : null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (hand is not null) { Release(); ReleaseMouseCapture(); return; }
        Click(e.GetPosition(this));
        pressed = null;
    }

    internal void Click(Point p)
    {
        if (cross.Contains(p)) { if (pressed is null && at < pages.Count) Windows32.Close(pages[at].Window); return; }
        if (PageAt(p) is not { } page || page != pressed) return;
        if (pages.IndexOf(page) == at) Open(page); else Turn(pages.IndexOf(page) - at);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => Release();

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.Middle && PageAt(e.GetPosition(this)) is { } page) Windows32.Close(page.Window);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // Un pavé tactile envoie plein de petits crans : une fenêtre à la fois.
        if (Environment.TickCount64 - wheelAt < 110) return;
        wheelAt = Environment.TickCount64;
        Turn(-Math.Sign(e.Delta));
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == Key.Escape) Settle(false);
        else if (e.Key is Key.Right or Key.Down) Turn(1);
        else if (e.Key is Key.Left or Key.Up) Turn(-1);
        else if (e.Key == Key.Enter && at < pages.Count) Open(pages[at]);
        else e.Handled = false;
    }
}
