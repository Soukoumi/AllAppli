using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Manege.Services;

namespace Manege;

// Le dessin de la barre : le son au fond, les applis qui tournent et l'heure.
internal sealed class BarView : FrameworkElement
{
    internal const double High = 48, Low = 48, Head = 66, Icon = 32, Step = 48;
    private const double StartWide = 54, GamesWide = 44, BinWide = 44, TrayWide = 34, ClockWide = 96, DeskWide = 12;

    internal enum Zone { None, Start, Games, Bin, Music, Apps, Tray, Quick, Clock, Desk }

    private readonly App owner;
    private readonly List<AppEntry> apps;
    private readonly Config config;
    private readonly Sound sound;
    private readonly float[] heights = new float[Sound.Bands];
    private double turn, speed, zoom, hidden, pull;
    private double? mouse;
    private double aim;
    private Music.Song? song;
    internal Music.Song? Song => song;
    private ImageBrush? cover;
    private FormattedText? songName, songArtist, sung;
    private Lyrics.Line[]? lyrics;
    private Lyrics.Line? singing;
    private long tunedAt = long.MinValue / 2;
    private double wider;
    private Zone over;
    private bool running, placed;
    private TimeSpan lastFrame;
    private AppEntry? carried;
    private long pressedAt;
    private (Zone Zone, int Item, Point Start, double LastX, long LastTime, double Moved)? press;
    private Brush front = null!, behind = null!;
    private Pen crest = null!;
    private readonly float[] late = new float[Sound.Bands];
    private System.Windows.Media.Imaging.BitmapSource? strip;
    private string[] state = [];
    private FormattedText? name;
    private string nameText = "";
    private readonly Dictionary<(string, double, Brush, bool), FormattedText> words = [];

    internal bool Away { get; private set; }
    internal bool Sliding => carried is not null || press is { Zone: Zone.Apps, Moved: > 5 };
    internal bool Busy => press is not null || binning;
    internal int Frames { get; private set; }
    internal double Turn => turn;

    private static readonly Brush Back = Frozen(Color.FromRgb(0x20, 0x1C, 0x1F)), Soft = Frozen(Color.FromArgb(0x24, 255, 255, 255)),
        Sunk = Frozen(Color.FromArgb(0x3C, 0, 0, 0)), Touch = Frozen(Color.FromArgb(1, 0, 0, 0)), Snow = Frozen(Colors.White), TopLine = Frozen(Color.FromArgb(0x30, 255, 255, 255));
    // L'encre : claire d'habitude, foncée sur une barre claire.
    internal static Brush Ink => White;
    internal static Brush Shade => Dim;
    private static Brush White = Snow, Dim = Frozen(Color.FromArgb(0xC0, 255, 255, 255)), Faint = Frozen(Color.FromArgb(0x50, 255, 255, 255));
    internal static Brush Tile { get; private set; } = Soft;
    private Brush? plain, ring;
    internal static readonly Brush Alert = Solid("#E0301E");
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static Brush Solid(string tone) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(tone)); b.Freeze(); return b; }
    private static readonly Pen DropLine = FrozenPen(Colors.White, 1.5);
    internal static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Glyphs = new(Panel2.Glyphs, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    internal BarView(App owner, List<AppEntry> apps, Config config, Sound sound)
    {
        (this.owner, this.apps, this.config, this.sound) = (owner, apps, config, sound);
        SetColors(Music.Default);
        AllowDrop = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        sound.Started = () => Dispatcher.BeginInvoke(Wake);
    }

    private static Brush Frozen(Color color) { var b = new SolidColorBrush(color); b.Freeze(); return b; }
    private static Pen FrozenPen(Color color, double width)
    {
        var pen = new Pen(Frozen(color), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    internal (Color, Color) Tones { get; private set; }

    private (Color, Color) found = Music.Default;

    // Les couleurs trouvées dans la pochette. Celles choisies à la main passent avant.
    internal void SetColors((Color A, Color B) colors) { found = colors; Recolor(); }

    internal static Color? Read(string? text) { try { return text is null ? null : (Color)ColorConverter.ConvertFromString(text); } catch { return null; } }

    internal Color BarTone => Read(config.BarColor) ?? Middle(Matter.Image);

    private static Color Middle(System.Windows.Media.Imaging.BitmapSource image)
    {
        var pixel = new byte[4];
        image.CopyPixels(new Int32Rect(image.PixelWidth / 2, image.PixelHeight - 3, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    // La même matière que la barre, pour tout l'écran.
    internal Brush Cloth => plain ?? Matter.At(new Rect(0, 0, 1, 1));
    internal Lyrics.Line[]? Words => lyrics;

    // Vrai quand le rideau est en haut : le fond, la vague et la musique, c'est lui qui les montre.
    private bool clear;
    internal bool Clear { get => clear; set { if (value != clear) { clear = value; Wake(); } } }

    internal void Recolor()
    {
        var bar = Read(config.BarColor);
        Matter.Choose(bar);
        (strip, ring) = (null, null);
        plain = bar is { } b ? Frozen(b) : null;
        var ink = bar is { } c && 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 150 ? Color.FromRgb(0x1C, 0x17, 0x1A) : System.Windows.Media.Colors.White;
        (White, Dim, Faint, Tile) = (Frozen(ink), Frozen(Color.FromArgb(0xC0, ink.R, ink.G, ink.B)), Frozen(Color.FromArgb(0x50, ink.R, ink.G, ink.B)), Frozen(Color.FromArgb(0x26, ink.R, ink.G, ink.B)));
        (name, songName, songArtist, sung) = (null, null, null, null);
        words.Clear();
        var wave = Read(config.WaveColor);
        Paint((wave ?? found.Item1, Read(config.WaveEnd) ?? wave ?? found.Item2));
    }

    private void Paint((Color A, Color B) colors)
    {
        Tones = colors;
        front = Blend(150);
        behind = Blend(70);
        crest = new Pen(Blend(255), 1.6) { LineJoin = PenLineJoin.Round };
        crest.Freeze();
        Wake();
        Brush Blend(byte alpha)
        {
            var brush = new LinearGradientBrush(Color.FromArgb(alpha, colors.A.R, colors.A.G, colors.A.B), Color.FromArgb(alpha, colors.B.R, colors.B.G, colors.B.B), 0);
            brush.Freeze();
            return brush;
        }
    }

    // La matière, le Wi-Fi, le volume et la batterie. Vrai si quelque chose a changé.
    internal bool RefreshState()
    {
        var fresh = new List<string> { Status.Network is not { } net ? "\uF384" : !net.Wifi ? "\uE839" : QuickPanel.Waves(net.Bars) };
        if (Status.Volume is { } v) fresh.Add(QuickPanel.VolumeGlyph(v.Level, v.Mute));
        if (Status.Battery is { } p)
        {
            var step = (int)Math.Round(p.Percent / 10.0);
            fresh.Add(((char)(p.Charging ? step == 10 ? 0xEA93 : step == 9 ? 0xE83E : 0xE85A + step : step == 10 ? 0xE83F : 0xE850 + step)).ToString());
        }
        var changed = !fresh.SequenceEqual(state) | Voisine.Jaquette.Look() | Voisine.Benne.Look();
        state = [.. fresh];
        if (Matter.Refresh()) { (strip, ring) = (null, null); changed = true; }
        return changed;
    }

    // ——— Les places ———

    private Rect Bar => new(0, ActualHeight - High + hidden * (High + 2), ActualWidth, High);
    private double QuickWide => 14 + Math.Max(1, state.Length) * 25;
    private double ClockLeft => Bar.Right - DeskWide - ClockWide;
    private double QuickLeft => ClockLeft - QuickWide;
    private double TrayLeft => QuickLeft - TrayWide;
    private double BinLeft => Bar.Left + StartWide + (Voisine.Jaquette.Here ? GamesWide : 0);
    private double MusicLeft => BinLeft + (Voisine.Benne.Here ? BinWide : 0) + 4;
    private double MusicWide => song is null ? 0 : (ActualWidth < 1200 ? 190 : 250) + wider;
    internal double TrackLeft => MusicLeft + MusicWide;
    internal double TrackWide => Math.Max(0, TrayLeft - 8 - TrackLeft);
    // La longueur du tour : au moins la barre entière, pour sortir d'un côté avant de revenir de l'autre.
    private double Loop => Math.Max(apps.Count * Step, TrackWide + Step);

    internal Zone ZoneAt(double x) =>
        x < Bar.Left || x > Bar.Right ? Zone.None
        : x < Bar.Left + StartWide ? Zone.Start
        : x < BinLeft ? Zone.Games
        : x < MusicLeft ? Zone.Bin
        : x < TrackLeft ? Zone.Music
        : x < TrayLeft - 4 ? Zone.Apps
        : x < QuickLeft ? Zone.Tray
        : x < ClockLeft ? Zone.Quick
        : x < Bar.Right - DeskWide ? Zone.Clock : Zone.Desk;

    private static double Mod(double a, double b) => (a % b + b) % b;

    internal int AppAt(double x)
    {
        Place();
        var best = -1;
        for (var i = 0; i < apps.Count; i++)
            if (Math.Abs(apps[i].X - x) <= Step / 2 && (best < 0 || Math.Abs(apps[i].X - x) < Math.Abs(apps[best].X - x))) best = i;
        return best;
    }

    private void Place()
    {
        if (!placed && TrackWide > 0)
        {
            // Au départ, les applis sont au milieu quand il y a de la place.
            turn = Math.Max(0, (TrackWide - apps.Count * Step) / 2);
            placed = true;
        }
        for (var i = 0; i < apps.Count; i++) apps[i].X = TrackLeft + Mod(i * Step + turn + Step, Loop) - Step + Step / 2;
    }

    // ——— Ranger : rester appuyé sur une appli, puis la poser ailleurs ———

    private const int HoldTime = 280;

    internal void Take(AppEntry app)
    {
        carried = app;
        (speed, pull) = (0, 0);
        Cursor = Cursors.SizeAll;
        Wake();
    }

    // La place la plus proche de la souris devient celle de l'appli tenue ; les autres se décalent en glissant.
    internal void Carry(double x)
    {
        if (carried is null) return;
        Place();
        var from = apps.IndexOf(carried);
        if (from < 0) { carried = null; return; }
        var to = from;
        for (var i = 0; i < apps.Count; i++) if (Math.Abs(apps[i].X - x) < Math.Abs(apps[to].X - x) - 2) to = i;
        if (to == from) return;
        var before = apps.ToDictionary(a => a, a => a.X + a.Shift);
        apps.RemoveAt(from);
        apps.Insert(to, carried);
        Place();
        foreach (var app in apps) app.Shift = Math.Abs(before[app] - app.X) < Step * 2.5 ? before[app] - app.X : 0;
    }

    internal void Drop(double x)
    {
        if (carried is not { } app) return;
        Place();
        app.Shift = Math.Clamp(x - app.X, -400, 400);
        carried = null;
        Cursor = null;
        owner.SavePinned();
    }

    // ——— Le mouvement ———

    internal void Slide(bool away) { if (away != Away) { Away = away; Wake(); } }
    internal void Push(double amount) { speed = Math.Clamp(speed + amount, -70, 70); pull = 0; Wake(); }

    // Tourne juste assez pour montrer une appli cachée sur le côté.
    internal void Reveal(AppEntry app)
    {
        Place();
        var (left, right) = (TrackLeft + Step / 2, TrackLeft + TrackWide - Step / 2);
        if (Busy || app.X >= left && app.X <= right) return;
        var toRight = Mod(left - app.X, Loop);
        var toLeft = Mod(app.X - right, Loop);
        pull = toRight <= toLeft ? toRight : -toLeft;
        speed = 0;
        Wake();
    }

    internal void Redo() { (strip, ring) = (null, null); words.Clear(); name = songName = songArtist = sung = null; Wake(); }

    internal void Wake()
    {
        InvalidateVisual();
        if (running) return;
        running = true;
        lastFrame = default;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (lastFrame == default) { lastFrame = now; return; }
        var elapsed = (now - lastFrame).TotalMilliseconds;
        var moving = press is not null || binning || Math.Abs(speed) > 0.05 || pull != 0 || Math.Abs(hidden - (Away ? 1 : 0)) > 0.002
            || Math.Abs(zoom - ZoomWanted) > 0.004 || apps.Exists(a => a.Jump > 0 || a.Shift != 0);
        // Le temps qu'une nouvelle ligne de paroles finisse d'arriver, même quand la vague dort.
        var coming = singing is { } line && song is { Playing: true } s && (s.Position - line.At).TotalMilliseconds is >= 0 and < 300;
        var playing = sound.Playing || late.Any(h => h > 0) || coming;
        // La musique seule se contente de 30 images par seconde ; un geste a droit à tout.
        if (elapsed < (moving ? 4 : 30)) return;
        lastFrame = now;
        Advance(Math.Min(4, elapsed / 16.67));
        Frames++;
        InvalidateVisual();
        if (moving || playing) return;
        running = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private double ZoomWanted => mouse is { } m && over == Zone.Apps && AppAt(m) >= 0 && !Sliding && Math.Abs(speed) < 6 && hidden < 0.5 ? 1 : 0;

    internal void Advance(double f)
    {
        if (press is null)
        {
            turn += speed * f;
            speed *= Math.Pow(0.955, f);
            if (Math.Abs(speed) < 0.05) speed = 0;
        }
        if (pull != 0)
        {
            var part = pull * (1 - Math.Pow(0.82, f));
            if (Math.Abs(pull) < 0.5) part = pull;
            turn += part;
            pull -= part;
        }
        turn = Mod(turn, Loop);
        zoom += (ZoomWanted - zoom) * (1 - Math.Pow(0.76, f));
        if (Math.Abs(ZoomWanted - zoom) < 0.004) zoom = ZoomWanted;
        var target = Away ? 1.0 : 0;
        hidden += (target - hidden) * (1 - Math.Pow(0.74, f));
        if (Math.Abs(target - hidden) < 0.002) hidden = target;
        foreach (var app in apps)
        {
            app.Jump = Math.Max(0, app.Jump - 0.028 * f);
            app.Shift *= Math.Pow(0.78, f);
            if (Math.Abs(app.Shift) < 0.4) app.Shift = 0;
        }
        if (carried is null && press is { Zone: Zone.Apps, Item: >= 0, Moved: < 5 } held && held.Item < apps.Count && Environment.TickCount64 - pressedAt > (edged ? HoldTime * 2 : HoldTime)) Take(apps[held.Item]);
        if (carried is not null && mouse is { } hand && apps.Count * Step > TrackWide)
        {
            // Au bord d'une barre pleine, elle tourne pour montrer la suite.
            var side = hand < TrackLeft + 40 ? 1 : hand > TrackLeft + TrackWide - 40 ? -1 : 0;
            if (side != 0) { turn = Mod(turn + side * 5 * f, Loop); Carry(hand); }
        }
        var levels = sound.Levels;
        for (var i = 0; i < heights.Length; i++)
        {
            var wanted = levels[i];
            heights[i] += (wanted - heights[i]) * (1 - MathF.Pow(wanted > heights[i] ? 0.5f : 0.86f, (float)f));
            if (wanted == 0 && heights[i] < 0.005f) heights[i] = 0;
            late[i] += (heights[i] - late[i]) * (1 - MathF.Pow(0.9f, (float)f));
            if (heights[i] == 0 && late[i] < 0.005f) late[i] = 0;
        }
    }

    // ——— Le dessin ———

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 400) return;
        Place();
        // Une couche invisible jusqu'en bas de l'écran : c'est elle qui fait revenir la barre quand la souris touche le bord.
        // Elle dépasse un peu en haut, pour attraper le bord.
        dc.DrawRectangle(Touch, null, Away ? new Rect(0, ActualHeight - 2, ActualWidth, 2) : new Rect(0, ActualHeight - Low - EdgeOver, ActualWidth, Low + EdgeOver));
        if (Away && Singing) DrawEdge(dc);
        if (hidden >= 1) return;
        var bar = Bar;
        // Collée en bas, d'un bord à l'autre : elle recouvre exactement la barre de Windows.
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (plain is null && !clear) strip ??= Matter.Strip((int)Math.Ceiling(bar.Width * dpi), (int)Math.Ceiling(High * dpi), High / SystemParameters.PrimaryScreenHeight);
        if (!clear)
        {
            if (plain is not null) dc.DrawRectangle(plain, null, bar);
            else dc.DrawImage(strip, bar);
            DrawSound(dc, bar);
            dc.DrawRectangle(TopLine, null, new Rect(bar.Left, bar.Top, bar.Width, 1));
            if (grip) dc.DrawRectangle(White, null, new Rect(bar.Left, bar.Top, bar.Width, 2));
        }

        if (over != Zone.None && over is not (Zone.Apps or Zone.Music) && mouse is not null)
        {
            var (left, wide) = over switch { Zone.Start => (bar.Left + 5, StartWide - 7), Zone.Games => (bar.Left + StartWide, GamesWide - 2), Zone.Bin => (BinLeft, BinWide - 2), Zone.Tray => (TrayLeft, TrayWide), Zone.Quick => (QuickLeft, QuickWide), Zone.Desk => (Bar.Right - 5, 10), _ => (ClockLeft, ClockWide) };
            dc.DrawRoundedRectangle(Tile, null, new Rect(left, bar.Top + 4, wide, High - 8), 8, 8);
        }
        DrawStart(dc, bar);
        if (!clear) DrawSong(dc, bar);
        DrawRight(dc, bar);
        DrawApps(dc, bar);
    }

    internal const double EdgeHigh = 9;
    internal bool Singing => !Array.TrueForAll(late, h => h == 0);

    // La barre s'est effacée devant une fenêtre : la musique reste visible, en fin liseré au bord de l'écran.
    private void DrawEdge(DrawingContext dc)
    {
        var edge = new Rect(0, ActualHeight - EdgeHigh, ActualWidth, EdgeHigh);
        dc.PushOpacity(hidden);
        dc.DrawGeometry(behind, null, Wave(late, edge, 1.12, true));
        dc.DrawGeometry(front, null, Wave(heights, edge, 1, true));
        dc.DrawGeometry(null, crest, Wave(heights, edge, 1, false));
        dc.Pop();
    }

    internal void DrawSound(DrawingContext dc, Rect bar)
    {
        if (!Array.TrueForAll(late, h => h == 0))
        {
            dc.PushClip(new RectangleGeometry(bar));
            // Deux vagues : celle de derrière suit avec un peu de retard, comme une ombre.
            dc.DrawGeometry(behind, null, Wave(late, bar, 1.12, true));
            dc.DrawGeometry(front, null, Wave(heights, bar, 1, true));
            dc.DrawGeometry(null, crest, Wave(heights, bar, 1, false));
            dc.Pop();
        }
    }

    private static StreamGeometry Wave(float[] from, Rect bar, double gain, bool closed)
    {
        var n = from.Length;
        Point At(int i)
        {
            i = Math.Clamp(i, 0, n - 1);
            var h = (from[Math.Max(0, i - 1)] + 2 * from[i] + from[Math.Min(n - 1, i + 1)]) / 4;
            return new Point(bar.Left + i * bar.Width / (n - 1), bar.Bottom + 1 - Math.Min(1, h * gain) * (bar.Height - 1));
        }
        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            if (closed) { c.BeginFigure(new Point(bar.Left, bar.Bottom + 2), true, true); c.LineTo(At(0), false, true); }
            else c.BeginFigure(At(0), false, false);
            for (var i = 0; i < n - 1; i++)
            {
                var (a, b) = (At(i), At(i + 1));
                c.QuadraticBezierTo(a, new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), !closed, true);
            }
            c.LineTo(At(n - 1), !closed, true);
            if (closed) c.LineTo(new Point(bar.Right, bar.Bottom + 2), false, true);
        }
        shape.Freeze();
        return shape;
    }

    // Notre signe à nous : un petit manège, avec son toit, ses barres et son plateau.
    private static readonly Geometry Tent = Frozen("F1 M 11.1,0.5 L 16,2.2 L 12.9,3.6 C 14.2,6 18.5,8 22.8,9.2 A 2.7,2.7 0 0 1 17.4,9.8 A 2.7,2.7 0 0 1 12,9.8 A 2.7,2.7 0 0 1 6.6,9.8 A 2.7,2.7 0 0 1 1.2,9.2 C 5.5,8 9.8,6 11.1,3.6 Z M 5.1,14 L 6.9,14 L 6.9,18.6 L 5.1,18.6 Z M 11.1,14 L 12.9,14 L 12.9,18.6 L 11.1,18.6 Z M 17.1,14 L 18.9,14 L 18.9,18.6 L 17.1,18.6 Z M 3.2,19.4 L 20.8,19.4 A 1.3,1.3 0 0 1 20.8,22 L 3.2,22 A 1.3,1.3 0 0 1 3.2,19.4 Z");
    private static Geometry Frozen(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }

    // Les bandes penchées de Jaquette.
    private static readonly Geometry Games = Frozen("M 3.5,2.5 L 6.5,2.5 L 3.5,20.5 L 0.5,20.5 Z M 9,2.5 L 18,2.5 L 15,20.5 L 6,20.5 Z M 20.5,2.5 L 23.5,2.5 L 20.5,20.5 L 17.5,20.5 Z");

    // La poubelle de Benne. Son couvercle se lève quand on apporte un fichier.
    private static readonly Geometry Bin = Frozen("M 4,10 L 20,10 L 18.4,21.5 L 5.6,21.5 Z"), Lid = Frozen("F1 M 2,5.5 L 9,5.5 L 9,2.8 L 15,2.8 L 15,5.5 L 22,5.5 L 22,8.3 L 2,8.3 Z");

    private void DrawStart(DrawingContext dc, Rect bar)
    {
        dc.PushTransform(new TranslateTransform(bar.Left + StartWide / 2 - 12, bar.Top + High / 2 - 11.5));
        dc.DrawGeometry(White, null, Tent);
        dc.Pop();
        if (Voisine.Jaquette.Here)
        {
            dc.PushTransform(new TranslateTransform(bar.Left + StartWide + GamesWide / 2 - 12, bar.Top + High / 2 - 11.5));
            dc.DrawGeometry(White, null, Games);
            dc.Pop();
        }
        if (!Voisine.Benne.Here) return;
        if (binning) dc.DrawRoundedRectangle(Soft, DropLine, new Rect(BinLeft, bar.Top + 4, BinWide - 2, High - 8), 10, 10);
        dc.PushTransform(new TranslateTransform(BinLeft + BinWide / 2 - 13, bar.Top + High / 2 - 12.5));
        dc.DrawGeometry(White, null, Bin);
        if (binning) dc.PushTransform(new RotateTransform(-24, 2, 8.3));
        dc.DrawGeometry(White, null, Lid);
        if (binning) dc.Pop();
        dc.Pop();
    }

    // ——— Le morceau : pochette, titre, artiste, et les boutons quand la souris passe dessus ———

    internal void SetSong(Music.Song? now)
    {
        // Rien de neuf, à part le temps qui passe.
        if (now == song) { if (now is { Playing: true }) InvalidateVisual(); return; }
        var left = TrackLeft;
        if (now?.Cover != song?.Cover || now is null != song is null)
        {
            cover = now?.Cover is { } image ? new ImageBrush(image) { Stretch = Stretch.UniformToFill } : null;
            cover?.Freeze();
            SetColors(now?.Cover is { } art ? Music.Pick(art) : Music.Default);
        }
        song = now;
        (songName, songArtist, sung) = (null, null, null);
        // La place du morceau se prend sur le vide : les applis ne bougent pas.
        if (placed) turn -= TrackLeft - left;
        Wake();
    }

    // La place des paroles se prend sur le vide à gauche des applis, qui ne bougent pas.
    internal void SetLyrics(Lyrics.Line[]? lines)
    {
        if (ReferenceEquals(lines, lyrics)) return;
        Place();
        var room = apps.Count == 0 ? 0 : apps.Min(a => a.X) - Step / 2 - TrackLeft + wider;
        var (left, wanted) = (TrackLeft, lines is null ? 0 : Math.Clamp(room, 100, 230));
        (lyrics, singing, sung, songName, songArtist, wider) = (lines, null, null, null, null, wanted);
        if (placed) turn -= TrackLeft - left;
        Wake();
    }

    // Redessine quand la ligne change, même si la vague dort.
    internal void Sing() { if (lyrics is { } lines && song is { Playing: true } s && Lyrics.At(lines, s.Position) != singing) Wake(); }

    private Rect CoverSpot(Rect bar) => new(MusicLeft + 2, bar.Top + 6, High - 12, High - 12);

    // 0 la pochette, 1 à 3 les boutons.
    private int MusicAt(double x)
    {
        var i = (int)Math.Floor((x - MusicLeft - High) / 38);
        return x < MusicLeft + High - 6 ? 0 : i is >= 0 and < 3 ? i + 1 : -1;
    }

    private void DrawSong(DrawingContext dc, Rect bar)
    {
        if (song is null) return;
        var spot = CoverSpot(bar);
        dc.DrawRoundedRectangle((Brush?)cover ?? Sunk, null, spot, 7, 7);
        if (cover is null) Put("\uE8D6", 16, spot.Left + spot.Width / 2);
        // Pendant qu'on recale les paroles, elles restent visibles à la place des boutons.
        if (mouse is { } m && over == Zone.Music && Environment.TickCount64 - tunedAt > 1800)
        {
            var at = MusicAt(m);
            for (var i = 1; i <= 3; i++)
            {
                var x = MusicLeft + High + (i - 1) * 38 + 19;
                if (at == i) dc.DrawRoundedRectangle(Soft, null, new Rect(x - 17, bar.Top + 7, 34, High - 14), 8, 8);
                Put(i == 1 ? "\uE892" : i == 3 ? "\uE893" : song.Playing ? "\uE769" : "\uE768", 16, x);
            }
            return;
        }
        var now = lyrics is null ? null : Lyrics.At(lyrics, song.Position);
        if (now != singing) (singing, sung, songArtist) = (now, null, null);
        if (singing is { Text.Length: > 0 } line) { Lyric(line); return; }
        songName ??= Line(song.Title, 13.5, song.Playing ? White : Dim);
        songArtist ??= Line(song.Artist, 12, Dim);
        var top = bar.Top + (High - songName.Height - (song.Artist.Length > 0 ? songArtist.Height : 0)) / 2 - (song.Length > TimeSpan.Zero ? 3 : 0);
        dc.DrawText(songName, new Point(spot.Right + 10, top));
        if (song.Artist.Length > 0) dc.DrawText(songArtist, new Point(spot.Right + 10, top + songName.Height));
        if (song.Length > TimeSpan.Zero)
        {
            var track = new Rect(spot.Right + 10, bar.Bottom - 8, MusicWide - High - 20, 2);
            dc.DrawRoundedRectangle(Faint, null, track, 1, 1);
            track.Width *= song.Position / song.Length;
            dc.DrawRoundedRectangle(White, null, track, 1, 1);
        }

        // La ligne chantée remplace le titre, qui reste en petit dessous. Une longue ligne rétrécit un peu, puis passe sur deux rangs.
        // Quand le moment est estimé, la suite prend la place du titre : la bonne ligne est presque toujours l'une des deux.
        void Lyric(Lyrics.Line line)
        {
            var wide = MusicWide - High - 20;
            if (sung is null)
            {
                sung = Line(line.Text, 14, White);
                sung.MaxTextWidth = 0;
                var size = Math.Clamp(14 * wide / Math.Max(1, sung.Width), 12, 14);
                var rows = line.Next is null && sung.Width * size / 14 > wide ? 2 : 1;
                sung = Line(line.Text, size, White);
                sung.MaxLineCount = rows;
            }
            songArtist ??= Line(line.Next ?? song.Title + ", " + song.Artist, 11.5, Dim);
            var alone = sung.Height > 24;
            var high = sung.Height + (alone ? 0 : songArtist.Height);
            // Elle arrive en douceur, en montant de quelques points.
            var part = song.Playing ? Math.Clamp((song.Position - line.At).TotalMilliseconds / 180, 0, 1) : 1;
            var y = bar.Top + (High - high) / 2;
            dc.PushOpacity(part);
            dc.DrawText(sung, new Point(spot.Right + 10, y + (1 - part) * 5));
            dc.Pop();
            if (!alone) dc.DrawText(songArtist, new Point(spot.Right + 10, y + sung.Height));
        }

        void Put(string glyph, double size, double x) { var t = Text(glyph, size, White, Glyphs); dc.DrawText(t, new Point(x - t.Width / 2, bar.Top + (High - t.Height) / 2)); }
        FormattedText Line(string text, double size, Brush brush) => new(text.Length == 0 ? " " : text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = MusicWide - High - 20, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
    }

    private void DrawRight(DrawingContext dc, Rect bar)
    {
        var middle = bar.Top + High / 2;
        Middle(Text("\uE70E", 12, White, Glyphs), TrayLeft + TrayWide / 2);
        // Une appli absente de la barre a reçu quelque chose : elle attend derrière la flèche.
        if (owner.Missed.Count > 0) Dot(dc, new Point(TrayLeft + TrayWide - 9, bar.Top + 14));
        for (var i = 0; i < state.Length; i++)
        {
            // Wi-Fi faible : les ondes qui manquent restent visibles, en pâle.
            if (state[i][0] is >= '\uE872' and <= '\uE874') Middle(Text("\uE701", 16, Faint, Glyphs), QuickLeft + 7 + 12.5 + i * 25);
            Middle(Text(state[i], 16, White, Glyphs), QuickLeft + 7 + 12.5 + i * 25);
        }
        var now = DateTime.Now;
        var time = Text(now.ToString("t", CultureInfo.CurrentCulture), 15, White);
        var date = Text(now.ToString("ddd d MMM", CultureInfo.CurrentCulture), 12, Dim);
        var (end, top) = (ClockLeft + ClockWide - 10, middle - (time.Height + date.Height) / 2);
        dc.DrawText(time, new Point(end - time.Width, top));
        dc.DrawText(date, new Point(end - date.Width, top + time.Height));
        // Tout au bout, comme dans Windows : un clic montre le bureau.
        dc.DrawRectangle(Faint, null, new Rect(bar.Right - DeskWide + 4, bar.Top + 14, 1, High - 28));
        void Middle(FormattedText t, double x) => dc.DrawText(t, new Point(x - t.Width / 2, middle - t.Height / 2));
    }

    private void DrawApps(DrawingContext dc, Rect bar)
    {
        var (left, right) = (TrackLeft, TrackLeft + TrackWide);
        dc.PushClip(new RectangleGeometry(new Rect(left - 4, 0, TrackWide + 8, ActualHeight)));
        // Dans le vide ou en dehors, on garde le dernier endroit visé : les applis reviennent tranquillement à leur place.
        if (mouse is { } m && over == Zone.Apps && AppAt(m) >= 0) aim = m;
        var at = aim;
        var near = mouse is null || ZoomWanted == 0 ? -1 : AppAt(at);
        // Les plus loin d'abord : celle sous la souris passe devant ses voisines.
        var order = zoom > 0 ? apps.OrderByDescending(a => Math.Abs(a.X - at)) : apps.AsEnumerable();
        foreach (var app in carried is null ? order : order.Where(a => a != carried).Append(carried))
        {
            var held = app == carried;
            var edge = held ? 1 : Math.Clamp(Math.Min((app.X + Step / 2 - left) / 40, (right - app.X + Step / 2) / 40), 0, 1);
            if (edge <= 0) continue;
            var d = app.X - at;
            var size = held ? Icon * 1.25 : Icon * (1 + 0.62 * Math.Exp(-d * d / 3000) * zoom);
            var x = held ? Math.Clamp(mouse ?? app.X, left + Step / 2, right - Step / 2) : app.X + app.Shift + Math.Tanh(d / 50) * 17 * zoom;
            var bottom = bar.Bottom - (held ? 13 : 10);
            var jump = Math.Abs(Math.Sin(app.Jump * 9)) * app.Jump * 12;
            if (edge < 1) dc.PushOpacity(edge);
            if (app.Active && !held) dc.DrawRoundedRectangle(Tile, null, new Rect(x - 22, bar.Top + 3, 44, High - 6), 8, 8);
            var spot = new Rect(x - size / 2, bottom - size - jump, size, size);
            if (app.Icon is { } icon) dc.DrawImage(icon, Fit(icon, spot));
            else dc.DrawRoundedRectangle(Dim, null, spot, 8, 8);
            if (app.Windows.Count > 0 && !held)
            {
                // Un trait par fenêtre, trois au plus. Le premier s'allonge quand l'appli est devant.
                var (count, first) = (Math.Min(3, app.Windows.Count), app.Active ? 16.0 : 6);
                var start = x - (first + (count - 1) * 8) / 2;
                for (var i = 0; i < count; i++) dc.DrawRoundedRectangle(app.Light, null, new Rect(i == 0 ? start : start + first + 2 + (i - 1) * 8, bar.Bottom - 6, i == 0 ? first : 6, 3), 1.5, 1.5);
            }
            if (app.Unread > 0)
            {
                var count = Text(app.Unread > 99 ? "99+" : app.Unread.ToString(), 11, Brushes.White, Bold);
                var wide = Math.Max(17, count.Width + 8);
                var badge = new Rect(Math.Min(spot.Right + 6, x + Step / 2 + 10 * zoom) - wide, spot.Top - 4, wide, 17);
                dc.DrawRoundedRectangle(Ring, null, Rect.Inflate(badge, 2, 2), 10.5, 10.5);
                dc.DrawRoundedRectangle(Alert, null, badge, 8.5, 8.5);
                dc.DrawText(count, new Point(badge.Left + (wide - count.Width) / 2, badge.Top + (17 - count.Height) / 2));
            }
            else if (app.Calls) Dot(dc, new Point(spot.Right - 2, spot.Top + 3));
            if (edge < 1) dc.Pop();
        }
        dc.Pop();
        if (near < 0 || zoom < 0.4 || owner.Preview.Shown is not null) return;
        if (name is null || nameText != apps[near].Name)
        {
            name = new FormattedText(nameText = apps[near].Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 13, Snow, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            name.MaxTextWidth = 260;
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
        }
        var center = Math.Clamp(apps[near].X + Math.Tanh((apps[near].X - at) / 50) * 17 * zoom, name.Width / 2 + 14, ActualWidth - name.Width / 2 - 14);
        var label = new Rect(center - name.Width / 2 - 9, bar.Bottom - 10 - Icon * 1.62 - 31, name.Width + 18, 25);
        dc.PushOpacity(Math.Clamp((zoom - 0.4) * 2, 0, 1));
        dc.DrawRoundedRectangle(Back, null, label, 8, 8);
        dc.DrawText(name, new Point(label.Left + 9, label.Top + (label.Height - name.Height) / 2));
        dc.Pop();
    }

    // Un cerne de la couleur de la barre détache la pastille de l'icône.
    private Brush Ring => ring ??= Frozen(BarTone);
    private void Dot(DrawingContext dc, Point at)
    {
        dc.DrawEllipse(Ring, null, at, 7, 7);
        dc.DrawEllipse(Alert, null, at, 5, 5);
    }

    internal static Rect Fit(System.Windows.Media.Imaging.BitmapSource icon, Rect spot)
    {
        var scale = Math.Min(spot.Width / icon.PixelWidth, spot.Height / icon.PixelHeight);
        var (w, h) = (icon.PixelWidth * scale, icon.PixelHeight * scale);
        return new Rect(spot.Left + (spot.Width - w) / 2, spot.Top + (spot.Height - h) / 2, w, h);
    }

    // Les textes ne sont préparés qu'une fois : la barre se redessine souvent.
    private FormattedText Text(string text, double size, Brush brush, Typeface? face = null)
    {
        if (words.TryGetValue((text, size, brush, face is null), out var known)) return known;
        if (words.Count > 60) words.Clear();
        return words[(text, size, brush, face is null)] = new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face ?? Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    // ——— Le bord du haut, qu'on tire pour monter la barre en plein écran ———

    private const double EdgeOver = 3, EdgeIn = 7;
    // grip : la souris est sur le bord. edged : on y a appuyé. pulling : on tire.
    private bool grip, edged, pulling;

    private bool OnEdge(double y) => !Away && !owner.Raised && y < Bar.Top + EdgeIn;

    private void LetGo() { if (!pulling) return; pulling = false; owner.Curtain?.Release(); }

    // ——— La souris ———

    private void Aim(Point p)
    {
        mouse = p.X;
        over = ZoneAt(p.X);
        // Le rideau a déjà la musique en grand.
        if (clear && over == Zone.Music) over = Zone.None;
        grip = press is null && OnEdge(p.Y);
        if (carried is null) Cursor = grip ? Cursors.SizeNS : null;
        ToolTip = grip ? "Tire vers le haut pour le plein écran" : over switch
        {
            Zone.Start => "Démarrer",
            Zone.Games => "Tes jeux",
            Zone.Bin => "Ta poubelle",
            Zone.Music when song is { } s => (s.Artist.Length > 0 ? $"{s.Title}, {s.Artist}" : s.Title) + (lyrics is null ? "" : "\nParoles décalées ? Tourne la molette ici"),
            Zone.Tray => owner.Missed.Count > 0 ? "Tu as reçu quelque chose : " + string.Join(", ", owner.Missed.Values.Select(m => m.Name)) : "Applis en arrière-plan",
            Zone.Desk => "Montrer le bureau",
            Zone.Quick => "Réglages rapides (la molette change le volume)",
            Zone.Clock => DateTime.Now.ToString("dddd d MMMM yyyy", CultureInfo.CurrentCulture),
            _ => null
        };
        owner.Preview.Hover(over == Zone.Apps && AppAt(p.X) is >= 0 and var at ? apps[at] : null);
        Wake();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (pulling) { owner.Curtain?.Drag(); return; }
        if (press is { } now && e.LeftButton == MouseButtonState.Pressed)
        {
            if (edged && carried is null && now.Start.Y - p.Y is > 5 and var rise && rise >= Math.Abs(p.X - now.Start.X))
            {
                (press, mouse, over, grip, speed, pulling) = (null, null, Zone.None, false, 0, true);
                owner.Raise().Take();
                Wake();
                return;
            }
            var dx = p.X - now.LastX;
            var time = Stopwatch.GetTimestamp();
            var moved = now.Moved + Math.Abs(dx);
            if (carried is not null) Carry(p.X);
            else if (now.Zone == Zone.Apps)
            {
                turn += dx;
                var ms = Math.Max(4, Stopwatch.GetElapsedTime(now.LastTime, time).TotalMilliseconds);
                speed = speed * 0.6 + dx / ms * 16.67 * 0.4;
            }
            press = now with { LastX = p.X, LastTime = time, Moved = moved };
        }
        Aim(p);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (press is not null || pulling) return;
        (mouse, grip) = (null, false);
        over = Zone.None;
        owner.Preview.Hover(null);
        Wake();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        var zone = ZoneAt(p.X);
        press = (zone, zone == Zone.Apps ? AppAt(p.X) : zone == Zone.Music ? MusicAt(p.X) : -1, p, p.X, Stopwatch.GetTimestamp(), 0);
        edged = OnEdge(p.Y);
        (speed, pull) = (0, 0);
        pressedAt = Environment.TickCount64;
        CaptureMouse();
        Wake();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (pulling) { LetGo(); ReleaseMouseCapture(); return; }
        if (press is not { } now) return;
        press = null;
        var p = e.GetPosition(this);
        var arranged = carried is not null;
        Drop(p.X);
        ReleaseMouseCapture();
        if (arranged) speed = 0;
        else if (now.Moved >= 5 && now.Zone == Zone.Apps)
        {
            // Tenue immobile avant de lâcher : la barre reste où on l'a mise.
            if (Stopwatch.GetElapsedTime(now.LastTime).TotalMilliseconds > 90) speed = 0;
            speed = Math.Clamp(speed, -70, 70);
        }
        else if (ZoneAt(p.X) == now.Zone)
        {
            speed = 0;
            // Un clic sur le bord, là où il n'y a rien d'autre, la monte aussi.
            if (edged && now.Zone == Zone.Apps && now.Item < 0) owner.Raise().Settle(true);
            else if (!clear || now.Zone != Zone.Music) Click(now.Zone, now.Item);
        }
        if (!IsMouseOver) { mouse = null; over = Zone.None; owner.Preview.Hover(null); }
        Wake();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { LetGo(); press = null; if (carried is { } app) Drop(app.X); Wake(); }

    private void Click(Zone zone, int item)
    {
        switch (zone)
        {
            case Zone.Start or Zone.Quick or Zone.Clock or Zone.Tray: owner.Toggle(zone); break;
            case Zone.Games: Voisine.Jaquette.Open(); break;
            case Zone.Bin: Voisine.Benne.Open(); break;
            case Zone.Desk: owner.Curtain?.Settle(false); WindowsBar.WindowsKey(WindowsBar.D); break;
            case Zone.Music when item >= 0: owner.Play(item, song); break;
            case Zone.Apps when item >= 0 && item < apps.Count: owner.Activate(apps[item]); break;
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        // Molette enfoncée : une fenêtre de plus, comme dans la barre de Windows.
        if (e.ChangedButton == MouseButton.Middle && ZoneAt(e.GetPosition(this).X) == Zone.Apps && AppAt(e.GetPosition(this).X) is >= 0 and var i) owner.Open(apps[i]);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (ZoneAt(e.GetPosition(this).X) == Zone.Music && lyrics is not null && !clear)
        {
            // Vers le haut, on revient dans le texte ; vers le bas, on avance.
            tunedAt = Environment.TickCount64;
            owner.Retime(s => Lyrics.Nudge(s, -Math.Sign(e.Delta)));
            return;
        }
        if (ZoneAt(e.GetPosition(this).X) != Zone.Quick) { Push(e.Delta / 120.0 * 5); return; }
        if (Status.Volume is { } v) Status.SetVolume(v.Level + e.Delta / 120.0 * 0.02);
        RefreshState();
        Wake();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        var x = e.GetPosition(this).X;
        var zone = ZoneAt(x);
        owner.Menu(zone == Zone.Apps && AppAt(x) is >= 0 and var i ? apps[i] : null, zone == Zone.Music);
    }

    // ——— Un fichier glissé sur la poubelle ———

    private static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);
    private bool binning;

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Handled = true;
        // « Lien » : celui qui donne le fichier n'y touche pas, c'est la poubelle qui le jette.
        e.Effects = !HasFiles(e) || ZoneAt(e.GetPosition(this).X) != Zone.Bin ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
        var bin = e.Effects != DragDropEffects.None;
        if (bin == binning) return;
        binning = bin;
        Wake();
    }

    protected override void OnDragLeave(DragEventArgs e) { binning = false; Wake(); }

    protected override void OnDrop(DragEventArgs e)
    {
        e.Handled = true;
        binning = false;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && ZoneAt(e.GetPosition(this).X) == Zone.Bin) Throw(files); // Dans la corbeille de Windows, d'où il peut revenir.
        Wake();
    }

    internal static Thread Throw(string[] files)
    {
        // À part : jeter un gros dossier ne fige pas la barre.
        var work = new Thread(() => Commun.Jeter.ToBin(files)) { IsBackground = true };
        work.SetApartmentState(ApartmentState.STA);
        work.Start();
        return work;
    }
}
