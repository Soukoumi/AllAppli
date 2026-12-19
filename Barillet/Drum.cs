using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Barillet;

// Une case du rouleau : une fenêtre ouverte, ou une copie de Poche.
internal sealed class Tile
{
    internal string Title = "";
    internal IntPtr Window;
    internal Copy? Copy;
    internal BitmapSource? Icon;
    internal DrawingGroup? Face;
}

// Le rouleau : il tourne vers l'avant, la case du milieu est celle qu'on choisit.
internal sealed class Drum : Window
{
    internal const double Wide = 320, Tall = 480, Foot = 40;
    private const double CardWide = 288, Head = 28, Body = 162, CardTall = Head + Body, Turn = 0.77, Round = (CardTall + 8) / Turn;
    private const int Bands = 18, Around = 2;

    private static readonly Brush Back = Solid(0x14, 0x14, 0x15), Card = Solid(0x2A, 0x2A, 0x2D), Inside = Solid(0x20, 0x20, 0x22), Ink = Solid(0xF2, 0xF2, 0xF2), Soft = Solid(0x96, 0x96, 0x9B), Rule = Solid(0x2E, 0x2E, 0x31);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly View view;
    private readonly Vignette[] windows = new Vignette[2 * Around + 1];
    private readonly DispatcherTimer watch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    private IntPtr handle;
    private List<Tile> tiles = [];
    private double at, speed;
    private int goal;
    private bool running, over;
    private TimeSpan last;

    internal Action<Tile>? Chosen;
    internal Action<bool>? Shown;
    internal Action? Menu;
    internal Func<List<Tile>> Windows2 = () => [], Copies2 = () => [];
    internal bool OnCopies { get; private set; }
    internal string? Hint;
    internal string Empty = "";
    internal IntPtr Handle => handle;
    internal List<Tile> Tiles => tiles;
    internal Tile? Current => tiles.Count == 0 ? null : tiles[Mod(goal)];

    private static Brush Solid(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }
    private int Mod(int k) => (k % tiles.Count + tiles.Count) % tiles.Count;
    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    internal Drum()
    {
        (Title, WindowStyle, Background, ResizeMode) = ("Barillet", WindowStyle.None, Back, ResizeMode.NoResize);
        (ShowInTaskbar, ShowActivated, Topmost, Width, Height) = (false, false, true, Wide, Tall + Foot);
        (Left, Top) = (-5000, -5000);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Content = view = new View(this);
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            Fenetres.MakeQuiet(handle);
            // Les coins arrondis de Windows 11. Windows 10 les ignore.
            var round = 2;
            DwmSetWindowAttribute(handle, 33, ref round, 4);
            for (var i = 0; i < windows.Length; i++) windows[i] = new Vignette(handle, Bands);
            HwndSource.FromHwnd(handle).AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if (message == 0x0021) { handled = true; return 3; } // Cliquer ne prend pas la main à la fenêtre ouverte.
                if (message == 0x0312) Leave();
                return IntPtr.Zero;
            });
        };
        watch.Tick += (_, _) => DropClosed();
        new WindowInteropHelper(this).EnsureHandle();
    }

    // ——— Ouvrir, fermer ———

    internal void Come(int x, int y)
    {
        OnCopies = false;
        Fill();
        var (w, h) = ((int)Math.Round(Wide * Dpi), (int)Math.Round((Tall + Foot) * Dpi));
        if (!Soi.Capture)
        {
            // Autour de la souris, sans dépasser de l'écran.
            var screen = Fenetres.ScreenOf(x, y).Full;
            x = Math.Clamp(x - w / 2, screen.Left + 8, Math.Max(screen.Left + 8, screen.Right - w - 8));
            y = Math.Clamp(y - (int)(Tall / 2 * Dpi), screen.Top + 8, Math.Max(screen.Top + 8, screen.Bottom - h - 8));
            Fenetres.Place(handle, x, y, w, h);
            RegisterHotKey(handle, 1, 0x4000, 0x1B);
        }
        Show();
        Update();
        watch.Start();
        Shown?.Invoke(true);
    }

    internal void Leave()
    {
        if (!IsVisible) return;
        watch.Stop();
        UnregisterHotKey(handle, 1);
        Stop();
        Hide();
        foreach (var w in windows) w.Free();
        tiles = [];
        Hint = null;
        Shown?.Invoke(false);
    }

    private void Fill()
    {
        foreach (var w in windows) w.Free();
        tiles = OnCopies ? Copies2() : Windows2();
        (at, goal, speed) = (0, 0, 0);
    }

    internal void Switch(bool copies)
    {
        if (copies == OnCopies || !IsVisible) return;
        OnCopies = copies;
        Stop();
        Fill();
        Update();
    }

    internal void Move(int step)
    {
        if (tiles.Count < 2) return;
        goal += step;
        Run();
    }

    internal void Pick()
    {
        var tile = Current;
        Leave();
        if (tile is not null) Chosen?.Invoke(tile);
    }

    // Une fenêtre fermée quitte le rouleau.
    private void DropClosed()
    {
        if (OnCopies) return;
        var gone = tiles.FindAll(t => !Fenetres.Exists(t.Window));
        if (gone.Count > 0) TakeOut(gone);
    }

    internal void TakeOut(List<Tile> gone)
    {
        var here = tiles.Count > 0 ? Mod(goal) : 0;
        here -= tiles.Take(here).Count(gone.Contains);
        tiles.RemoveAll(gone.Contains);
        foreach (var w in windows) w.Free();
        (goal, speed) = (tiles.Count == 0 ? 0 : here % tiles.Count, 0);
        at = goal;
        Update();
    }

    // ——— Le mouvement ———

    private void Run()
    {
        if (running) return;
        running = true;
        last = TimeSpan.Zero;
        CompositionTarget.Rendering += Frame;
    }

    private void Stop()
    {
        if (!running) return;
        running = false;
        CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == last) return;
        var f = last == TimeSpan.Zero ? 1 : Math.Min(4, (now - last).TotalSeconds * 60);
        last = now;
        // Les images de Windows suivent avec une image de retard, comme notre dessin.
        Place(at);
        Step(f);
        if (at == goal) Stop();
    }

    // Le rouleau rattrape son cran, le dépasse à peine, et s'y pose.
    internal void Step(double f)
    {
        for (; f > 0; f -= 1)
        {
            var part = Math.Min(1, f);
            speed = (speed + (goal - at) * 0.13 * part) * Math.Pow(0.66, part);
            at += speed * part;
        }
        if (Math.Abs(goal - at) < 0.002 && Math.Abs(speed) < 0.002) (at, speed) = (goal, 0);
        Update();
    }

    // ——— Le dessin ———

    private readonly record struct Slice(double From, double To, double Top, double Bottom, double Width, double Light);

    // Une bande de la case, posée sur l'arrondi. Null quand elle est passée derrière.
    private static Slice? Bend(double offset, double from, double to)
    {
        double a = offset * Turn + (from - CardTall / 2) / Round, b = offset * Turn + (to - CardTall / 2) / Round, middle = (a + b) / 2;
        if (Math.Abs(middle) > 1.45) return null;
        (a, b) = (Math.Max(a, -Math.PI / 2), Math.Min(b, Math.PI / 2));
        var face = Math.Cos(middle);
        return new Slice(from, to, Tall / 2 + Round * Math.Sin(a), Tall / 2 + Round * Math.Sin(b), CardWide * (0.9 + 0.1 * face), Math.Pow(face, 1.6));
    }

    private IEnumerable<(int Place, double Offset, Tile Tile)> Seen()
    {
        if (tiles.Count == 0) yield break;
        var middle = (int)Math.Round(at);
        for (var k = middle - Around; k <= middle + Around; k++)
            if (tiles.Count > 1 || k == goal) yield return ((k % windows.Length + windows.Length) % windows.Length, k - at, tiles[Mod(k)]);
    }

    private static IEnumerable<(double From, double To)> Cuts()
    {
        yield return (0, Head);
        for (var i = 0; i < Bands; i++) yield return (Head + Body * i / Bands, Head + Body * (i + 1) / Bands);
    }

    private void Update()
    {
        view.InvalidateVisual();
        // Les images de Windows bougent après notre dessin, sinon elles passent devant les titres.
        if (placing || running && at != goal) return;
        placing = true;
        Dispatcher.BeginInvoke(() => { placing = false; if (IsVisible) Place(at); }, DispatcherPriority.Loaded);
    }

    private bool placing;

    private void Place(double at)
    {
        var dpi = Dpi;
        int Px(double v) => (int)Math.Round(v * dpi);
        var used = new bool[windows.Length];
        var ready = windows.Count(w => w.Ready);
        foreach (var (place, offset, tile) in Seen())
        {
            used[place] = true;
            var live = windows[place];
            live.Take(tile.Window);
            for (var i = 0; i < Bands; i++)
            {
                if (!live.Ready || Bend(offset, Head + Body * i / Bands, Head + Body * (i + 1) / Bands) is not { } s || s.Top > Tall || s.Bottom < 0) { live.Hide(i); continue; }
                // Windows dessine par-dessus nous : on s'arrête avant le bas de la fenêtre.
                var cut = Math.Min(1, (Tall - s.Top) / Math.Max(0.01, s.Bottom - s.Top));
                live.Band(i, (double)i / Bands, (i + cut) / Bands, CardWide / Body,
                    new Zone { Left = Px((Wide - s.Width) / 2), Right = Px((Wide + s.Width) / 2), Top = Px(s.Top), Bottom = Px(Math.Min(Tall, s.Bottom)) }, s.Light);
            }
        }
        for (var i = 0; i < used.Length; i++) if (!used[i]) windows[i].Take(IntPtr.Zero);
        // Une image vient d'arriver ou de partir : le fond de sa case change.
        if (ready != windows.Count(w => w.Ready)) view.InvalidateVisual();
    }

    private FormattedText Say(string text, double size, Brush color, double width, int lines = 1, Typeface? face = null) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face ?? Face, size, color, Dpi)
    { MaxTextWidth = Math.Max(1, width), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis };

    private DrawingGroup Paint(Tile tile)
    {
        if (tile.Face is { } known) return known;
        var face = new DrawingGroup();
        using (var dc = face.Open())
        {
            dc.DrawRectangle(Card, null, new Rect(0, 0, CardWide, Head));
            dc.DrawRectangle(Inside, null, new Rect(0, Head, CardWide, Body));
            var x = 10.0;
            if (tile.Icon is { } icon && tile.Window != IntPtr.Zero)
            {
                dc.DrawImage(icon, new Rect(9, 6, 16, 16));
                dc.DrawImage(icon, new Rect((CardWide - 48) / 2, Head + (Body - 48) / 2, 48, 48));
                x = 32;
            }
            var title = Say(tile.Title, 13, Ink, CardWide - x - 36);
            dc.DrawText(title, new Point(x, (Head - title.Height) / 2));
            if (tile.Copy is { } copy)
            {
                if (Copies.ColorOf(copy) is { } color) dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, Head, CardWide, Body));
                else if (copy.Kind == "image" && Copies.Image(copy, 560) is { } picture)
                {
                    var scale = Math.Min((CardWide - 16) / picture.PixelWidth, (Body - 16) / picture.PixelHeight);
                    var (w, h) = (picture.PixelWidth * scale, picture.PixelHeight * scale);
                    dc.DrawImage(picture, new Rect((CardWide - w) / 2, Head + (Body - h) / 2, w, h));
                }
                else dc.DrawText(Say(copy.Kind == "fichiers" ? string.Join('\n', copy.Files.Select(f => Path.GetFileName(f.TrimEnd('\\')))) : copy.Text.Trim()[..Math.Min(600, copy.Text.Trim().Length)], 15, Ink, CardWide - 24, 6), new Point(12, Head + 12));
            }
        }
        face.Freeze();
        return tile.Face = face;
    }

    private void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(0, 0, Wide, Tall + Foot));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, Wide, Tall)));
        var dpi = Dpi;
        double Snap(double v) => Math.Round(v * dpi) / dpi;
        foreach (var (place2, offset, tile) in Seen())
        {
            var face = Paint(tile);
            // Sous une image en direct, rien à dessiner : elle couvre tout, sauf le titre.
            var live = windows[place2].Ready;
            foreach (var (from, to) in Cuts())
            {
                if (live && from > 0) break;
                if (Bend(offset, from, to) is not { } s) continue;
                var left = (Wide - s.Width) / 2;
                var place = new Rect(left, Snap(s.Top), s.Width, Math.Max(0, Snap(s.Bottom) - Snap(s.Top)));
                var tall = place.Height / (to - from);
                dc.PushClip(new RectangleGeometry(place));
                dc.PushTransform(new MatrixTransform(s.Width / CardWide, 0, 0, tall, left, place.Top - from * tall));
                dc.DrawDrawing(face);
                dc.Pop();
                if (s.Light < 0.99) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)((1 - s.Light) * 255), 0x14, 0x14, 0x15)), null, place);
                dc.Pop();
            }
        }
        // La croix de la fenêtre choisie, quand la souris est là.
        if (over && !OnCopies && tiles.Count > 0 && Math.Abs(at - goal) < 0.05) dc.DrawText(Say("\uE8BB", 10, Ink, 20, 1, Glyphs), new Point(Cross.X + 9, Cross.Y + 9));
        if (tiles.Count == 0)
        {
            var none = Say(OnCopies ? Empty : "Aucune fenêtre ouverte.", 15, Soft, Wide - 60, 4);
            none.TextAlignment = TextAlignment.Center;
            dc.DrawText(none, new Point(30, (Tall - none.Height) / 2));
        }
        dc.Pop();
        dc.DrawRectangle(Rule, null, new Rect(0, Tall, Wide, 1));
        if (Hint is not null)
        {
            var hint = Say(Hint, 13, Ink, Wide - 20);
            hint.TextAlignment = TextAlignment.Center;
            dc.DrawText(hint, new Point(10, Tall + (Foot - hint.Height) / 2));
            return;
        }
        Word(dc, "Copies", 0, OnCopies);
        Word(dc, "Fenêtres", 1, !OnCopies);
    }

    private void Word(DrawingContext dc, string text, int side, bool on)
    {
        var word = Say(text, 13, on ? Ink : Soft, Wide / 2);
        word.TextAlignment = TextAlignment.Center;
        dc.DrawText(word, new Point(side * Wide / 2, Tall + (Foot - word.Height) / 2));
    }

    private static readonly Rect Cross = new(Wide / 2 + CardWide / 2 - 30, Tall / 2 - CardTall / 2, 30, Head + 2);

    // ——— La souris ———

    internal void Tap(Point p)
    {
        if (p.Y >= Tall) { if (Hint is null) Switch(p.X < Wide / 2); return; }
        if (tiles.Count == 0) return;
        if (!OnCopies && Cross.Contains(p) && Math.Abs(at - goal) < 0.05)
        {
            Fenetres.Close(tiles[Mod(goal)].Window);
            return;
        }
        // La case sous la souris : celle du milieu se choisit, une autre vient au milieu.
        var away = (int)Math.Round(Math.Asin(Math.Clamp((p.Y - Tall / 2) / Round, -1, 1)) / Turn + at - goal);
        if (away == 0) Pick(); else Move(away);
    }

    private sealed class View : FrameworkElement
    {
        private readonly Drum drum;

        internal View(Drum drum)
        {
            this.drum = drum;
            MouseEnter += (_, _) => { drum.over = true; InvalidateVisual(); };
            MouseLeave += (_, _) => { drum.over = false; InvalidateVisual(); };
            MouseLeftButtonUp += (_, e) => drum.Tap(e.GetPosition(this));
            MouseRightButtonUp += (_, e) => { e.Handled = true; drum.Menu?.Invoke(); };
        }

        protected override void OnRender(DrawingContext dc) => drum.Render(dc);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
