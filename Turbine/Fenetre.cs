using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Turbine;

// Ce qui occupe le PC, en bandes penchées. Le gros bouton les fait partir, et le chiffre grandit.
internal sealed class Fenetre : Window
{
    internal enum Step { Repos, Travail, Actif }

    private const double W = 680, H = 460, Slant = 0.14054; // tan 8°
    private static readonly Color Night = Color.FromRgb(0x0B, 0x0B, 0x0D), Grey = Color.FromRgb(0x2C, 0x2C, 0x32);
    private static readonly FontFamily Family = new("Segoe UI"), Signs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Mode[] Modes = [Mode.Jeu, Mode.Connexion, Mode.Calme];

    private sealed class Bande
    {
        internal required Coupe What;
        internal BitmapSource? Logo;
        internal string? Sign;
        internal Color Tone;
        internal bool Gone;
        internal double Left, Wide, Down, Fade = 1, ToLeft, ToWide;
        internal int Side;
    }

    private readonly View view;
    private readonly IntPtr handle;
    private readonly Moteur motor;
    private readonly Config config;
    private readonly Action save;
    private readonly DispatcherTimer live = new() { Interval = TimeSpan.FromSeconds(2) };
    private List<Bande> bands = [];
    private Color flood, from;
    private double filled, big, shown, value, textLeft = 30, toLeft = 30, press;
    private string unit = "", words = "";
    private bool running, has, reading;
    private TimeSpan last;
    private int turn;
    private (string Kind, int Item) hot = ("", -1);

    internal Action? Menu;
    internal Action? Gone;
    // Vrai quand un menu est ouvert : perdre la main ne ferme pas.
    internal bool Held;
    internal Mode Shown { get; private set; }
    internal Step Stage { get; private set; }
    internal string Words => words;
    internal IReadOnlyList<(string Id, bool Cut, bool Gone)> Seen => bands.ConvertAll(b => (b.What.Id, b.What.Cut, b.Gone));
    internal FrameworkElement Picture => view;

    internal Fenetre(Moteur motor, Config config, Action save)
    {
        (this.motor, this.config, this.save) = (motor, config, save);
        (Title, WindowStyle, ResizeMode, Background) = ("Turbine", WindowStyle.None, ResizeMode.NoResize, new SolidColorBrush(Night));
        (ShowInTaskbar, Topmost, Left, Top, Width, Height) = (false, true, -5000, -5000, W * 1.5, H * 1.5);
        Content = view = new View(this);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
        handle = new WindowInteropHelper(this).EnsureHandle();
        var round = 2;
        DwmSetWindowAttribute(handle, 33, ref round, 4);
        Deactivated += (_, _) => { if (!Held && !motor.Busy && !Soi.Capture) Leave(); };
        Closing += (_, e) => { e.Cancel = true; Leave(); };
        live.Tick += (_, _) => _ = Read();
        flood = from = Tone(Mode.Jeu);
    }

    private static Color Tone(Mode mode) => mode switch { Mode.Jeu => Color.FromRgb(0xE0, 0x2D, 0x1B), Mode.Connexion => Color.FromRgb(0x1B, 0x45, 0xD8), _ => Color.FromRgb(0x0F, 0x6B, 0x4B) };

    // ——— Ouvrir, fermer ———

    internal async Task Come()
    {
        var mode = motor.Now?.Mode ?? config.Last;
        await Fill(mode, true);
        if (!Soi.Capture)
        {
            var (x, y) = Fenetres.Cursor();
            var screen = Fenetres.ScreenOf(x, y).Work;
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var scale = Math.Min(1.5 * dpi, Math.Min(screen.Width * 0.9 / W, screen.Height * 0.9 / H));
            var (w, h) = ((int)(W * scale), (int)(H * scale));
            Fenetres.Place(handle, screen.Left + (screen.Width - w) / 2, screen.Top + (screen.Height - h) / 2, w, h);
        }
        Show();
        if (!Soi.Capture) { Fenetres.KeepOnTop(handle); Fenetres.Show(handle); Activate(); live.Start(); }
        view.Focus();
        Run();
    }

    internal void Leave()
    {
        if (!IsVisible) return;
        live.Stop();
        Stop();
        Hide();
        bands = [];
        Gone?.Invoke();
    }

    // Prépare un mode : ce qu'il peut couper, et la mesure du moment.
    internal async Task Fill(Mode mode, bool enter)
    {
        var ticket = ++turn;
        var other = mode != Shown;
        Shown = mode;
        if (other || enter) has = false;
        Stage = motor.Now?.Mode == mode ? Step.Actif : Step.Repos;
        if (other) bands = [];
        Tell();
        Run();
        var wanted = new Dictionary<string, bool>(config.Choices);
        var found = await Task.Run(() =>
        {
            var list = Moteur.Choices(mode, id => wanted.TryGetValue($"{mode}:{id}", out var cut) ? cut : null);
            return list.ConvertAll(Dress);
        });
        if (ticket != turn) return;
        // Pendant un mode, les bandes montrent ce qui a été gardé.
        if (Stage == Step.Actif) found.RemoveAll(b => b.What.App is null);
        for (var i = 0; i < found.Count; i++) (found[i].Side, found[i].Down) = (i % 2 == 0 ? -1 : 1, i % 2 == 0 ? -1 : 1);
        bands = found;
        Lay(true);
        Tell();
        Run();
        await Read();
    }

    // Le logo, et une couleur qui va avec.
    private static Bande Dress(Coupe c)
    {
        if (c.App is not { } app)
        {
            var (sign, tone) = c.Id switch { "windows" => ("\uE895", "#35B6FF"), "puissance" => ("\uE945", "#FF5A36"), "images" => ("\uE7F4", "#C9B6FF"), _ => ("\uE706", "#FFE169") };
            return new Bande { What = c, Sign = sign, Tone = (Color)ColorConverter.ConvertFromString(tone) };
        }
        var logo = ImageService.ShellIcon(app.StoreId is { } id ? @"shell:AppsFolder\" + id : app.Exe, 256) ?? ImageService.ShellIcon(app.Exe, 256);
        return new Bande { What = c, Logo = logo, Tone = Pick(logo) };
    }

    // La couleur la plus vive du logo. Un logo sans fond se perdrait dessus : sa bande est alors plus sombre.
    internal static Color Pick(BitmapSource? logo)
    {
        if (logo is null) return Color.FromRgb(0xF1, 0xF1, 0xF4);
        var small = new FormatConvertedBitmap(new TransformedBitmap(logo, new ScaleTransform(40.0 / logo.PixelWidth, 40.0 / logo.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(pixels, small.PixelWidth * 4, 0);
        var heap = new Dictionary<int, (double Weight, double R, double G, double B)>();
        var solid = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128) continue;
            solid++;
            var (b, g, r) = (pixels[i], pixels[i + 1], pixels[i + 2]);
            var vivid = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            if (vivid < 50) continue;
            var key = r >> 5 << 6 | g >> 5 << 3 | b >> 5;
            var (w, sr, sg, sb) = heap.GetValueOrDefault(key);
            heap[key] = (w + vivid, sr + r * vivid, sg + g * vivid, sb + b * vivid);
        }
        // Un logo noir, blanc ou gris : une bande claire ou foncée, selon ce qui le montre le mieux.
        if (heap.Count == 0 || heap.Values.Sum(h => h.Weight) < solid * 12)
        {
            double light = 0;
            for (var i = 0; i < pixels.Length; i += 4) if (pixels[i + 3] >= 128) light += (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3.0;
            return light / Math.Max(1, solid) > 140 ? Color.FromRgb(0x3A, 0x3A, 0x42) : Color.FromRgb(0xF1, 0xF1, 0xF4);
        }
        var best = heap.Values.MaxBy(h => h.Weight);
        var k = solid > pixels.Length / 4 * 0.72 ? 1 : 0.42;
        return Color.FromRgb((byte)(best.R / best.Weight * k), (byte)(best.G / best.Weight * k), (byte)(best.B / best.Weight * k));
    }

    private async Task Read()
    {
        if (reading || motor.Busy) return;
        reading = true;
        var mode = Shown;
        try
        {
            if (await Moteur.Measure(mode) is not { } now || mode != Shown || motor.Busy) return;
            (value, unit) = now;
            if (!has) (shown, has) = (value, true);
            Run();
        }
        finally { reading = false; }
    }

    // ——— Les gestes ———

    private void Tell(string? special = null)
    {
        words = special ?? (Stage == Step.Actif && motor.Now is { } s ? Moteur.Gain(s)
            : Stage == Step.Travail ? "Un instant" : Shown switch { Mode.Jeu => "de mémoire libre", Mode.Connexion => "de ping", _ => unit == "GHz" ? "de vitesse du processeur" : "consommés par le PC" });
        if (special is null && Stage == Step.Actif && Shown == Mode.Jeu && motor.Now?.Power is not null) words += "\nPuissance à fond";
        if (special is null && Stage == Step.Repos && bands.Count == 0 && Shown == Mode.Calme && Pc.Power == Pc.Soft && has) words += "\nTon PC est déjà au plus calme";
        if (special is null && Stage == Step.Repos && bands.Count > 0) words += "\n" + Promise();
        view.InvalidateVisual();
    }

    // Ce que le bouton va faire, en une phrase.
    private string Promise()
    {
        var apps = bands.FindAll(b => b.What is { Cut: true, App: not null }).ConvertAll(b => b.What.Name);
        var own = bands.FindAll(b => b.What is { Cut: true, App: null }).ConvertAll(b => b.What.Id switch { "windows" => "met les mises à jour en pause", "puissance" => "baisse la puissance", "images" => "baisse les images/s", _ => "baisse la lumière" });
        if (apps.Count > 0) own.Insert(0, "ferme " + (apps.Count > 2 ? $"{apps.Count} applis" : string.Join(" et ", apps)));
        if (own.Count == 0) return Shown == Mode.Calme ? "Clique sur une bande pour la baisser" : "Clique sur une appli pour la fermer";
        return "Booster " + (own.Count == 1 ? own[0] : string.Join(", ", own.Take(own.Count - 1)) + " et " + own[^1]);
    }

    internal void Toggle(int i)
    {
        if (Stage != Step.Repos || i < 0 || i >= bands.Count) return;
        var c = bands[i].What;
        config.Choices[$"{Shown}:{c.Id}"] = c.Cut = !c.Cut;
        save();
        Tell();
        Run();
    }

    internal async Task Press()
    {
        if (Stage == Step.Travail || motor.Busy) return;
        press = 1;
        if (Stage == Step.Actif)
        {
            Stage = Step.Travail;
            Tell("Je remets tout");
            Run();
            var failed = await motor.Stop();
            await Fill(Shown, false);
            if (failed.Count > 0) Tell("Pas pu rouvrir " + string.Join(", ", failed));
            // Le temps que les applis rouvertes reviennent dans les bandes.
            var ticket = turn;
            await Task.Delay(4000);
            if (ticket == turn && IsVisible && Stage == Step.Repos && failed.Count == 0) await Fill(Shown, false);
            return;
        }
        config.Last = Shown;
        save();
        Stage = Step.Travail;
        (from, flood) = (Tone(Shown), Tone(Shown));
        Tell();
        Run();
        var all = bands;
        var refused = await motor.Start(Shown, all.ConvertAll(b => b.What), null, text => Dispatcher.BeginInvoke(() => Tell(text)), (c, ok) => Dispatcher.BeginInvoke(() =>
        {
            if (all.Find(b => b.What == c) is { } band) band.Gone = ok;
            Lay(false);
            Run();
        }));
        Stage = Step.Actif;
        if (motor.Now is { After: { } after } s) (value, unit) = (after, s.Unit);
        Tell();
        if (refused.Count > 0) Tell(words + "\n" + string.Join(", ", refused) + (refused.Count > 1 ? " n’ont pas voulu se fermer" : " n’a pas voulu se fermer"));
        Lay(false);
        Run();
    }

    private (string Kind, int Item) At(Point p)
    {
        var (x, y) = (p.X / view.Scale, p.Y / view.Scale);
        if (view.Button.Contains(x, y)) return ("bouton", 0);
        for (var i = 0; i < 3; i++) if (view.Names[i].Contains(x, y)) return ("mode", i);
        var at = x + (y - H / 2) * Slant;
        var band = bands.FindIndex(b => !b.Gone && at >= b.Left && at < b.Left + b.Wide);
        return band >= 0 ? ("bande", band) : ("", -1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var now = At(e.GetPosition(view));
        Cursor = now.Kind switch { "bouton" when Stage != Step.Travail => Cursors.Hand, "mode" when Stage != Step.Travail => Cursors.Hand, "bande" when Stage == Step.Repos => Cursors.Hand, _ => null };
        if (now != hot) { hot = now; view.InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e) { hot = ("", -1); view.InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => Click(e.GetPosition(view));
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => Menu?.Invoke();

    internal void Click(Point p)
    {
        var (kind, item) = At(p);
        if (kind == "bouton") _ = Press();
        else if (kind == "mode" && Stage != Step.Travail && Modes[item] != Shown) _ = Fill(Modes[item], false);
        else if (kind == "bande") Toggle(item);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Leave(); break;
            case Key.Enter or Key.Space: _ = Press(); break;
            case Key.Left or Key.Right when Stage != Step.Travail: _ = Fill(Modes[(Array.IndexOf(Modes, Shown) + (e.Key == Key.Right ? 1 : 2)) % 3], false); break;
            case Key.Apps: Menu?.Invoke(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ——— Le mouvement ———

    // Les plus gourmandes sont plus larges, sans écraser les petites.
    private void Lay(bool jump)
    {
        var rest = bands.FindAll(b => !b.Gone);
        var total = bands.Sum(b => Math.Sqrt(b.What.Weight));
        var x = -44.0;
        foreach (var b in rest)
        {
            var wide = Math.Max(bands.Count > 5 ? 44 : 52, (Stage == Step.Repos ? W * 0.5 : Math.Min(W * 0.5, bands.Count * 62)) * Math.Sqrt(b.What.Weight) / total) + (x < 0 ? 72 : 0);
            (b.ToLeft, b.ToWide) = (x, wide);
            if (jump) (b.Left, b.Wide) = (x, wide);
            x += wide;
        }
        toLeft = Math.Max(30, x + (Stage == Step.Repos ? 26 : 34));
        if (jump && filled == 0 && !IsVisible) textLeft = toLeft;
    }

    private void Run()
    {
        view.InvalidateVisual();
        if (running || Soi.Capture) return;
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

    internal bool Advance(double ms)
    {
        var calm = !SystemParameters.ClientAreaAnimation;
        var moving = false;
        double To(double at, double goal, double pace, double near)
        {
            if (calm || Math.Abs(goal - at) < near) return goal;
            moving = true;
            return goal + (at - goal) * Math.Exp(-ms / pace);
        }
        var on = Stage != Step.Repos;
        // La couleur du mode suivant prend la place en glissant.
        var tone = Tone(Shown);
        if (flood != tone && filled == 0) (flood, from) = (tone, tone);
        filled = To(filled, on ? 1 : 0, 110, 0.002);
        big = To(big, on ? 1 : 0, 120, 0.002);
        shown = To(shown, value, 130, 0.02);
        textLeft = To(textLeft, toLeft, 110, 0.3);
        press = To(press, 0, 70, 0.01);
        foreach (var b in bands)
        {
            b.Left = To(b.Left, b.Gone ? b.Left : b.ToLeft, 110, 0.3);
            b.Wide = To(b.Wide, b.Gone ? b.Wide : b.ToWide, 110, 0.3);
            b.Down = To(b.Down, b.Gone ? b.Side * 1.15 : 0, 120, 0.001);
            b.Fade = To(b.Fade, b.What.Cut || on ? 1 : 0, 70, 0.01);
        }
        return moving;
    }

    // ——— Le dessin ———

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    private static bool Bright(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 150;

    private sealed class View : FrameworkElement
    {
        private readonly Fenetre owner;
        internal double Scale = 1;
        internal Rect Button;
        internal readonly Rect[] Names = new Rect[3];

        internal View(Fenetre owner) { this.owner = owner; Focusable = true; FocusVisualStyle = null; }

        private FormattedText Text(string text, double size, Brush brush, int weight, FontFamily? family = null) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(family ?? Family, FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private static StreamGeometry Slice(double left, double right, double top, double bottom)
        {
            var shape = new StreamGeometry();
            double At(double y) => -(y - H / 2) * Slant;
            using (var c = shape.Open())
            {
                c.BeginFigure(new Point(left + At(top), top), true, true);
                c.LineTo(new Point(right + At(top), top), false, false);
                c.LineTo(new Point(right + At(bottom), bottom), false, false);
                c.LineTo(new Point(left + At(bottom), bottom), false, false);
            }
            shape.Freeze();
            return shape;
        }

        protected override void OnRender(DrawingContext dc)
        {
            Scale = Math.Min(ActualWidth / W, ActualHeight / H);
            if (Scale <= 0) return;
            var o = owner;
            dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
            dc.DrawRectangle(new SolidColorBrush(Mix(Night, o.flood, o.filled)), null, new Rect(RenderSize));
            dc.PushTransform(new ScaleTransform(Scale, Scale));
            DrawNumber(dc);
            DrawModes(dc);
            DrawButton(dc);
            for (var i = 0; i < o.bands.Count; i++) DrawBand(dc, o.bands[i], o.hot == ("bande", i) && o.Stage == Step.Repos);
            dc.Pop();
            dc.Pop();
        }

        private void DrawBand(DrawingContext dc, Bande b, bool hot)
        {
            if (Math.Abs(b.Down) > 1.1) return;
            var tone = Mix(Grey, b.Tone, b.Fade);
            if (hot) tone = Mix(tone, Colors.White, 0.1);
            var ink = Bright(tone) ? Brushes.Black : Brushes.White;
            dc.PushTransform(new TranslateTransform(0, b.Down * H));
            var shape = Slice(b.Left, b.Left + b.Wide - 4, -4, H + 4);
            dc.DrawGeometry(new SolidColorBrush(tone), null, shape);
            dc.PushClip(shape);
            // Le milieu de la partie visible.
            var middle = (Math.Max(b.Left, 0) + b.Left + b.Wide - 4) / 2;
            double At(double y) => middle - (y - H / 2) * Slant;
            var side = Math.Min(44, b.Wide * 0.62);
            if (b.Logo is { } logo)
            {
                if (b.Fade < 1) dc.PushOpacity(0.45 + 0.55 * b.Fade);
                dc.DrawImage(logo, new Rect(At(50) - side / 2, 50 - side / 2, side, side));
                if (b.Fade < 1) dc.Pop();
            }
            else if (b.Sign is { } sign) { var t = Text(sign, side * 0.8, ink, 400, Signs); dc.DrawText(t, new Point(At(50) - t.Width / 2, 50 - t.Height / 2)); }
            var name = Text(b.What.Name, 21, ink, 600);
            (name.MaxTextWidth, name.MaxLineCount, name.Trimming) = (200, 1, TextTrimming.CharacterEllipsis);
            var value = Text(o2(b) ? b.What.App is null ? b.What.Cut ? b.What.Value : "inchangé" : "gardé" : !b.What.Cut ? b.What.App is null ? "inchangé" : "gardé" : b.What.App is null ? b.What.Value : "à fermer, " + b.What.Value, 14, ink, 400);
            // Les mots montent le long de la bande.
            dc.PushTransform(new TranslateTransform(Math.Max(15, At(H - 26)), H - 26));
            dc.PushTransform(new RotateTransform(-90 + 8));
            dc.DrawText(name, new Point(0, -name.Height / 2));
            dc.DrawText(value, new Point(name.WidthIncludingTrailingWhitespace + 12, -value.Height / 2 + 2));
            dc.Pop();
            dc.Pop();
            dc.Pop();
            dc.Pop();
            bool o2(Bande _) => owner.Stage != Step.Repos;
        }

        private void DrawNumber(DrawingContext dc)
        {
            var o = owner;
            var left = o.textLeft;
            var room = W - 22 - left;
            var size = 143 + (238 - 143) * o.big;
            var number = Text(o.has ? Moteur.Amount(o.shown, o.unit) : "…", size, Brushes.White, 700);
            var sign = Text(o.has ? o.unit : "", size * 0.3, Brushes.White, 600);
            var wide = number.WidthIncludingTrailingWhitespace + size * 0.05 + sign.Width;
            var fit = Math.Min(1, room / wide);
            var top = 108.0;
            // Le haut des chiffres reste au même endroit quand ils grandissent.
            dc.PushTransform(new TranslateTransform(left, top));
            dc.PushTransform(new ScaleTransform(fit, fit));
            var blank = number.Baseline - size * 0.7;
            dc.DrawText(number, new Point(-size * 0.05, -blank));
            dc.DrawText(sign, new Point(number.WidthIncludingTrailingWhitespace - size * 0.02, size * 0.7 - sign.Baseline));
            dc.Pop();
            dc.Pop();
            var y = top + size * 0.7 * fit + (o.unit is "Go" or "GHz" ? size * 0.17 * fit : 0) + 14;
            foreach (var (line, i) in o.words.Split('\n').Select((l, i) => (l, i)))
            {
                var text = Text(line, 17, Brushes.White, i == 0 ? 600 : 400);
                (text.MaxTextWidth, text.MaxLineCount, text.Trimming) = (Math.Max(60, room), 3, TextTrimming.CharacterEllipsis);
                dc.DrawText(text, new Point(left, y));
                y += text.Height + 2;
            }
        }

        private void DrawModes(DrawingContext dc)
        {
            var x = W - 26;
            for (var i = 2; i >= 0; i--)
            {
                var (mine, over) = (Modes[i] == owner.Shown, owner.hot == ("mode", i));
                var text = Text(Modes[i].ToString(), 18, new SolidColorBrush(Color.FromArgb((byte)(mine ? 255 : over ? 215 : 140), 255, 255, 255)), 600);
                x -= text.Width;
                dc.DrawText(text, new Point(x, 20));
                if (mine) dc.DrawRectangle(Brushes.White, null, new Rect(x, 47, text.Width, 3));
                Names[i] = new Rect(x - 10, 8, text.Width + 20, 48);
                x -= 20;
            }
        }

        private void DrawButton(DrawingContext dc)
        {
            var busy = owner.Stage == Step.Travail;
            var text = Text(busy ? "Un instant…" : owner.Stage == Step.Actif ? "Arrêter" : "Booster", 26, Brushes.Black, 600);
            var top = H - 84 + 8 * owner.press;
            var left = W - text.Width - 62;
            dc.DrawGeometry(busy ? new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)) : owner.hot.Kind == "bouton" ? new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE8)) : Brushes.White, null, Slice(left, W + 60, top, H + 2));
            dc.DrawText(text, new Point(left + (W - left) / 2 - text.Width / 2 - 8, top + (H - top - text.Height) / 2 - 1));
            Button = new Rect(left - 24, H - 84, W - left + 24, 84);
        }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
