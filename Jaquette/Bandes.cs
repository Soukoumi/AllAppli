using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Jaquette;

// Un jeu prêt à dessiner.
internal sealed class Bande
{
    internal required string Id, Name, Time, Seen;
    internal bool Counted;
    internal double Focus = 0.5;
    internal BitmapSource? Cover, Hero;
}

// Tes jeux en grandes bandes penchées, sur tout l'écran. Celle du milieu s'ouvre.
internal sealed class Bandes : Window
{
    private const double Open = 900, Foot = 220, Slant = 0.14054; // tan 8°
    private static readonly Brush Ink = Brushes.Black, Paper = Brushes.White, Over = Frozen(Color.FromRgb(0x44, 0x44, 0x44));
    private static readonly FontFamily Family = new("Segoe UI");

    private readonly View view;
    private readonly IntPtr handle;
    private List<Bande> games = [];
    private double at, goal, speed, play, playSpeed, entry = 1, wheel;
    private bool playing, running, hot, dragged;
    private TimeSpan last;
    private int wheelTime;
    private (double X, double Goal, int Hit)? press;

    internal Action<string>? Play;
    internal Action<string>? Menu;
    internal Action? Closed2;
    // Vrai quand un menu ou un choix de fichier est ouvert : perdre la main ne ferme pas.
    internal bool Held;

    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static double Mod(double a, double b) => (a % b + b) % b;
    private int Index(double k) => (int)Mod(Math.Round(k), games.Count);
    internal string? Current => games.Count == 0 ? null : games[Index(goal)].Id;
    internal bool Moving => running;
    internal double At => at;
    internal IntPtr Handle => handle;

    internal Bandes()
    {
        (Title, WindowStyle, ResizeMode, Background) = ("Jaquette", WindowStyle.None, ResizeMode.NoResize, Brushes.Black);
        (ShowInTaskbar, Topmost, Left, Top, Width, Height) = (false, true, -5000, -5000, 1280, 720);
        Content = view = new View(this);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
        handle = new WindowInteropHelper(this).EnsureHandle();
        Deactivated += (_, _) => { if (!Held && !Soi.Capture) Leave(); };
        Closing += (_, e) => { e.Cancel = true; Leave(); };
    }

    // ——— Ouvrir, fermer ———

    internal void Fill(List<Bande> list, string? keep = null)
    {
        games = [];
        // Avec peu de jeux, la ronde recommence pour remplir l'écran.
        while (list.Count > 0 && games.Count < 9) games.AddRange(list);
        var i = keep is null ? -1 : games.FindIndex(g => g.Id == keep);
        (at, speed) = (goal = Math.Max(0, i), 0);
        words.Clear();
        view.InvalidateVisual();
    }

    internal void Come()
    {
        (entry, play, playSpeed, playing, wheel, press) = (0, 0, 0, false, 0, null);
        if (!Soi.Capture)
        {
            var (x, y) = Fenetres.Cursor();
            var screen = Fenetres.ScreenOf(x, y).Full;
            Fenetres.Place(handle, screen.Left, screen.Top, screen.Width, screen.Height);
        }
        Show();
        if (!Soi.Capture) { Fenetres.KeepOnTop(handle); Fenetres.Show(handle); Activate(); }
        view.Focus();
        Run();
    }

    internal void Leave()
    {
        if (!IsVisible) return;
        Stop();
        Hide();
        games = [];
        words.Clear();
        view.InvalidateVisual();
        Closed2?.Invoke();
    }

    // ——— Le mouvement ———

    private void Run()
    {
        view.InvalidateVisual();
        if (running) return;
        running = true;
        last = default;
        CompositionTarget.Rendering += Frame;
    }

    private void Stop()
    {
        if (running) CompositionTarget.Rendering -= Frame;
        running = false;
    }

    private void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == last) return;
        var ms = last == default ? 8 : Math.Min(50, (now - last).TotalMilliseconds);
        last = now;
        if (!Advance(ms)) Stop();
        view.InvalidateVisual();
    }

    // Le temps avance par petits pas égaux : le geste est le même sur un écran à 60 ou à 144 images par seconde.
    internal bool Advance(double ms)
    {
        if (!SystemParameters.ClientAreaAnimation) (at, speed, entry, play, playSpeed) = (goal, 0, 1, playing ? 1 : 0, 0);
        entry = Math.Min(1, entry + ms / 900);
        var steps = Math.Max(1, (int)Math.Ceiling(ms / 4));
        var f = ms / 16.667 / steps;
        for (var i = 0; i < steps; i++)
        {
            speed = (speed + (goal - at) * 0.101 * f) * Math.Exp(-0.478 * f);
            at += speed * f;
            playSpeed = (playSpeed + ((playing ? 1 : 0) - play) * 0.056 * f) * Math.Exp(-0.415 * f);
            play = Math.Clamp(play + playSpeed * f, 0, 1);
        }
        if (Math.Abs(goal - at) > 0.0005 || Math.Abs(speed) > 0.0005 || Math.Abs((playing ? 1 : 0) - play) > 0.0006 || entry < 1) return true;
        (at, speed, play, playSpeed) = (goal, 0, playing ? 1 : 0, 0);
        return false;
    }

    internal void Go(double to)
    {
        if (playing || games.Count == 0) return;
        goal = to;
        Run();
    }

    internal void Step(int by) => Go(Math.Round(goal) + by);

    internal void Start()
    {
        if (playing || games.Count == 0) return;
        playing = true;
        goal = Math.Round(goal);
        Run();
        Play?.Invoke(games[Index(goal)].Id);
    }

    internal void Back() { playing = false; Run(); }

    // ——— Les gestes ———

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // Un pavé tactile envoie plein de petits mouvements : on les additionne.
        if (e.Timestamp - wheelTime > 250) wheel = 0;
        wheelTime = e.Timestamp;
        wheel -= e.Delta;
        while (Math.Abs(wheel) >= 110) { Step(Math.Sign(wheel)); wheel -= Math.Sign(wheel) * 120; }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => Down(e.GetPosition(view));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); Up(e.GetPosition(view)); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (press is not null) { press = null; Go(Math.Round(goal)); } }
    protected override void OnMouseMove(MouseEventArgs e) => Move(e.GetPosition(view));
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (!playing) Menu?.Invoke(Current ?? ""); }

    internal void Down(Point p)
    {
        dragged = false;
        press = (p.X, goal, view.Hit(p));
        if (!Soi.Capture) CaptureMouse();
    }

    internal void Move(Point p)
    {
        if (press is { } now)
        {
            if (!dragged && Math.Abs(p.X - now.X) < 6) return;
            dragged = true;
            Go(now.Goal - (p.X - now.X) / view.Scale / 240);
            return;
        }
        var button = view.Button.Contains(p);
        Cursor = button || view.Hit(p) != 0 ? Cursors.Hand : null;
        if (button != hot) { hot = button; view.InvalidateVisual(); }
    }

    internal void Up(Point p)
    {
        if (press is not { } now) return;
        press = null;
        if (dragged) { Go(Math.Round(goal)); return; }
        if (games.Count == 0) { Leave(); return; }
        if (view.Button.Contains(p) || view.CoverZone.Contains(p)) Start();
        else if (now.Hit != 0) Go(Math.Round(at) + now.Hit);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Leave(); break;
            case Key.Right: Step(1); break;
            case Key.Left: Step(-1); break;
            case Key.Enter or Key.Space: Start(); break;
            case Key.Apps: if (!playing) Menu?.Invoke(Current ?? ""); break;
            default: return;
        }
        e.Handled = true;
    }

    // ——— Le dessin ———

    private readonly Dictionary<(string, double, bool), FormattedText> words = [];

    private FormattedText Text(string text, double size, Brush brush, int weight, double room)
    {
        if (words.TryGetValue((text, size, brush == Paper), out var known)) return known;
        var face = new Typeface(Family, FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
        FormattedText made;
        // Un nom trop long rapetisse un peu, puis se coupe.
        for (var s = size; ; s -= 1)
        {
            made = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, s, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (made.WidthIncludingTrailingWhitespace <= room) break;
            if (s > size * 0.72) continue;
            (made.MaxTextWidth, made.MaxLineCount, made.Trimming) = (room, 1, TextTrimming.CharacterEllipsis);
            break;
        }
        return words[(text, size, brush == Paper)] = made;
    }

    internal FrameworkElement Picture => view;

    private sealed class View : FrameworkElement
    {
        private readonly Bandes owner;
        internal double Scale = 1;
        internal Rect Button, CoverZone;
        // De gauche à droite : l'écart avec le milieu, et les bords de chaque bande à mi-hauteur.
        private readonly List<(int Offset, double Left, double Right)> spots = [];

        internal View(Bandes owner) { this.owner = owner; Focusable = true; FocusVisualStyle = null; }

        private static double Ease(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

        // Combien de jeux plus loin se trouve la bande sous la souris ; zéro : celle du milieu.
        internal int Hit(Point p)
        {
            var x = p.X / Scale + (p.Y / Scale - ActualHeight / Scale / 2) * Slant;
            foreach (var (offset, left, right) in spots) if (x >= left && x < right) return offset;
            return 0;
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(RenderSize));
            spots.Clear();
            (Button, CoverZone) = (default, default);
            Scale = Math.Min(ActualWidth / 1180, ActualHeight / 810);
            if (Scale <= 0) return;
            var (w, h, n) = (ActualWidth / Scale, ActualHeight / Scale, owner.games.Count);
            dc.PushTransform(new ScaleTransform(Scale, Scale));
            if (n == 0) DrawNothing(dc, w, h);
            else DrawGames(dc, w, h, n);
            dc.Pop();
        }

        private void DrawNothing(DrawingContext dc, double w, double h)
        {
            var text = owner.Text("Je n’ai trouvé aucun jeu. Clic droit pour en ajouter un.", 26, Paper, 400, w - 80);
            dc.DrawText(text, new Point((w - text.Width) / 2, h / 2 - 20));
        }

        private void DrawGames(DrawingContext dc, double w, double h, int n)
        {
            var (at, play) = (owner.at, owner.play);
            var thin = Math.Max(96, (w + h * 0.15 - Open) / 6);
            var list = new List<(int I, double D, double O, double X, double W)>();
            for (var i = 0; i < n; i++)
            {
                var d = Mod(i - at + n / 2.0, n) - n / 2.0;
                var u = Math.Max(0, 1 - Math.Abs(d));
                list.Add((i, d, u * u * (3 - 2 * u), 0, 0));
            }
            list.Sort((a, b) => a.D.CompareTo(b.D));
            var (x, middle) = (0.0, 0.0);
            for (var k = 0; k < n; k++)
            {
                var q = list[k];
                var wide = thin + (Open - thin) * q.O + (w + h * 0.3 - Open) * play * q.O;
                list[k] = q with { X = x, W = wide };
                middle += q.O * (x + wide / 2);
                x += wide;
            }
            var shift = w / 2 - middle;
            foreach (var q in list)
            {
                var (left, right) = (q.X + shift, q.X + shift + q.W);
                if (right < -h * 0.08 || left > w + h * 0.08) continue;
                spots.Add(((int)Math.Round(q.D), left, right));
                var game = owner.games[q.I];
                var enter = Ease((owner.entry * 900 - Math.Abs(q.D) * 70) / 480);
                var down = (1 - enter) * ((int)Math.Round(Math.Abs(q.D)) % 2 == 1 ? -1 : 1) * h * 1.02;
                var info = Math.Clamp((q.O - 0.5) / 0.5, 0, 1) * Ease((owner.entry * 900 - 420) / 480) * (1 - play);

                if (game.Hero is { } hero)
                {
                    // L'image couvre toujours toute sa bande, même en plein écran.
                    var shape = (double)hero.PixelWidth / hero.PixelHeight;
                    var high = Math.Max(h, (Open + h * 0.16) / shape);
                    high = Math.Max(high, (w + h * 0.16) / shape * q.O * play);
                    var wide = high * shape;
                    var from = Math.Clamp(q.W / 2 - game.Focus * wide, q.W - wide + h * 0.08, Math.Max(q.W - wide + h * 0.08, -h * 0.08));
                    var brush = new ImageBrush(hero) { ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, Viewport = new Rect(left + from, down - (high - h) * 0.4 - 105 * info, wide, high) };
                    brush.Freeze();
                    dc.DrawGeometry(brush, null, Slice(left, right + 1, 0, h, h, down));
                }
                if (info <= 0) continue;
                dc.DrawGeometry(Paper, null, Slice(left, right + 1, h - Foot * info, h, h, down));
                DrawInfo(dc, game, w / 2 - Open / 2 + 36 + q.D * Open * 0.5, h, info);
            }
        }

        // Un morceau de bande penchée, entre deux hauteurs.
        private static StreamGeometry Slice(double left, double right, double top, double bottom, double h, double down)
        {
            var shape = new StreamGeometry();
            double At(double y) => -(y - h / 2) * Slant;
            using (var c = shape.Open())
            {
                c.BeginFigure(new Point(left + At(top), top + down), true, true);
                c.LineTo(new Point(right + At(top), top + down), false, false);
                c.LineTo(new Point(right + At(bottom), bottom + down), false, false);
                c.LineTo(new Point(left + At(bottom), bottom + down), false, false);
            }
            shape.Freeze();
            return shape;
        }

        private void DrawInfo(DrawingContext dc, Bande game, double x, double h, double info)
        {
            var cover = new Rect(x, h - 480 + (1 - info) * 490, 300, 450);
            if (game.Cover is { } image) dc.DrawImage(image, cover);
            var (left, top) = (x + 334, h - Foot * info);
            dc.DrawText(owner.Text(game.Name, 30, Ink, 600, 470), new Point(left, top + 16));
            if (game.Counted) dc.DrawText(owner.Text(game.Time, 58, Ink, 700, 455), new Point(left - 2, top + 47));
            else dc.DrawText(owner.Text(game.Time, 29, Ink, 400, 455), new Point(left, top + 66));
            var word = owner.Text("Jouer", 20, Paper, 600, 200);
            var button = new Rect(left, top + Foot - 74, word.Width + 60, 44);
            dc.DrawRectangle(owner.hot ? Over : Ink, null, button);
            dc.DrawText(word, new Point(left + 30, button.Top + (button.Height - word.Height) / 2 - 1));
            var seen = owner.Text(game.Seen, 18, Ink, 400, 300);
            dc.DrawText(seen, new Point(button.Right + 24, button.Top + (button.Height - seen.Height) / 2));
            if (info < 0.9) return;
            Button = Rect.Transform(button, new ScaleTransform(Scale, Scale).Value);
            CoverZone = Rect.Transform(cover, new ScaleTransform(Scale, Scale).Value);
        }
    }
}
