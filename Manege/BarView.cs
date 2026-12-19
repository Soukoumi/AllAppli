using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Manege.Services;

namespace Manege;

// Le dessin de la barre : le son au fond, les applis qui tournent, le dépôt et l'heure.
internal sealed class BarView : FrameworkElement
{
    internal const double High = 44, Low = 48, Head = 66, Icon = 32, Step = 48;
    private const double Margin10 = 10, StartWide = 46, QuickWide = 34, TrayWide = 28, ClockWide = 74, DepotStep = 34;
    private const int DepotShown = 5;

    internal enum Zone { None, Start, Apps, Depot, Tray, Quick, Clock }

    private readonly App owner;
    private readonly List<AppEntry> apps;
    private readonly Config config;
    private readonly Sound sound;
    private readonly float[] heights = new float[Sound.Bands];
    private double turn, speed, zoom, hidden, pull;
    private double? mouse;
    private Zone over;
    private bool running, dropping, placed;
    private TimeSpan lastFrame;
    private (Zone Zone, int Item, Point Start, double LastX, long LastTime, double Moved)? press;
    private Brush first, second;
    private FormattedText? clock, name;
    private string clockText = "", nameText = "";

    internal bool Away { get; private set; }
    internal bool Sliding => press is { Zone: Zone.Apps, Moved: > 5 };
    internal bool Busy => press is not null || dropping;
    internal int Frames { get; private set; }
    internal double Turn => turn;

    private static readonly Brush Back = Frozen(Color.FromRgb(0x14, 0x18, 0x29)), Soft = Frozen(Color.FromArgb(0x24, 255, 255, 255)),
        Softer = Frozen(Color.FromArgb(0x16, 255, 255, 255)), Touch = Frozen(Color.FromArgb(1, 0, 0, 0)), White = Frozen(Colors.White), Dim = Frozen(Color.FromRgb(0xB9, 0xC0, 0xDE));
    private static readonly Pen Line = FrozenPen(Color.FromRgb(0xDF, 0xE4, 0xFB), 1.6), Dashes = FrozenPen(Color.FromRgb(0x7E, 0x87, 0xB0), 1.2, dashed: true), DashesOn = FrozenPen(Colors.White, 1.4, dashed: true);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    internal BarView(App owner, List<AppEntry> apps, Config config, Sound sound)
    {
        (this.owner, this.apps, this.config, this.sound) = (owner, apps, config, sound);
        (first, second) = (null!, null!);
        SetColors(CoverColors.Default);
        AllowDrop = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        sound.Started = () => Dispatcher.BeginInvoke(Wake);
    }

    private static Brush Frozen(Color color) { var b = new SolidColorBrush(color); b.Freeze(); return b; }
    private static Pen FrozenPen(Color color, double width, bool dashed = false)
    {
        var pen = new Pen(Frozen(color), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (dashed) pen.DashStyle = new DashStyle([3, 3], 0);
        pen.Freeze();
        return pen;
    }

    internal void SetColors((Color A, Color B) colors)
    {
        (first, second) = (Frozen(Color.FromArgb(150, colors.A.R, colors.A.G, colors.A.B)), Frozen(Color.FromArgb(150, colors.B.R, colors.B.G, colors.B.B)));
        Wake();
    }

    // ——— Les places ———

    private Rect Bar => new(Margin10, ActualHeight - 2 - High + hidden * (High + 6), Math.Max(0, ActualWidth - 2 * Margin10), High);
    private double DepotWide => config.Depot.Count == 0 ? 64 : 10 + Math.Min(DepotShown, config.Depot.Count) * DepotStep;
    private double ClockLeft => Bar.Right - ClockWide - 6;
    private double QuickLeft => ClockLeft - QuickWide;
    private double TrayLeft => QuickLeft - TrayWide;
    private double DepotLeft => TrayLeft - DepotWide - 4;
    internal double TrackLeft => Bar.Left + StartWide;
    internal double TrackWide => Math.Max(0, DepotLeft - 8 - TrackLeft);
    // La longueur du tour : au moins la barre entière, pour sortir d'un côté avant de revenir de l'autre.
    private double Loop => Math.Max(apps.Count * Step, TrackWide + Step);

    internal Zone ZoneAt(double x) =>
        x < Bar.Left || x > Bar.Right ? Zone.None
        : x < TrackLeft ? Zone.Start
        : x < DepotLeft - 4 ? Zone.Apps
        : x < TrayLeft - 2 ? Zone.Depot
        : x < QuickLeft ? Zone.Tray
        : x < ClockLeft ? Zone.Quick : Zone.Clock;

    private static double Mod(double a, double b) => (a % b + b) % b;

    internal int AppAt(double x)
    {
        Place();
        var best = -1;
        for (var i = 0; i < apps.Count; i++)
            if (Math.Abs(apps[i].X - x) <= Step / 2 && (best < 0 || Math.Abs(apps[i].X - x) < Math.Abs(apps[best].X - x))) best = i;
        return best;
    }

    private int DepotAt(double x)
    {
        var i = (int)Math.Floor((x - DepotLeft - 5) / DepotStep);
        return i >= 0 && i < Math.Min(DepotShown, config.Depot.Count) ? i : -1;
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
        var moving = press is not null || dropping || Math.Abs(speed) > 0.05 || pull != 0 || Math.Abs(hidden - (Away ? 1 : 0)) > 0.002
            || Math.Abs(zoom - ZoomWanted) > 0.004 || apps.Exists(a => a.Jump > 0);
        var singing = sound.Playing && config.Sound && hidden < 1 || heights.Any(h => h > 0.004f);
        // La musique seule se contente de 30 images par seconde ; un geste a droit à tout.
        if (elapsed < (moving ? 4 : 30)) return;
        lastFrame = now;
        Advance(Math.Min(4, elapsed / 16.67));
        Frames++;
        InvalidateVisual();
        if (moving || singing) return;
        running = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private double ZoomWanted => mouse is not null && over == Zone.Apps && !Sliding && Math.Abs(speed) < 6 && hidden < 0.5 ? 1 : 0;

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
        foreach (var app in apps) app.Jump = Math.Max(0, app.Jump - 0.028 * f);
        var levels = sound.Levels;
        for (var i = 0; i < heights.Length; i++)
        {
            var wanted = config.Sound ? levels[i] : 0;
            heights[i] += (wanted - heights[i]) * (1 - MathF.Pow(wanted > heights[i] ? 0.5f : 0.86f, (float)f));
            if (wanted == 0 && heights[i] < 0.005f) heights[i] = 0;
        }
    }

    // ——— Le dessin ———

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 400) return;
        Place();
        // Une couche invisible jusqu'en bas de l'écran : c'est elle qui fait revenir la barre quand la souris touche le bord.
        dc.DrawRectangle(Touch, null, Away ? new Rect(0, ActualHeight - 2, ActualWidth, 2) : new Rect(Margin10, ActualHeight - Low, ActualWidth - 2 * Margin10, Low));
        if (hidden >= 1) return;
        var bar = Bar;
        dc.DrawRoundedRectangle(Back, null, bar, 14, 14);
        DrawSound(dc, bar);

        if (over != Zone.None && over is not (Zone.Apps or Zone.Depot) && mouse is not null)
        {
            var (left, wide) = over switch { Zone.Start => (bar.Left + 4, StartWide - 6), Zone.Tray => (TrayLeft, TrayWide), Zone.Quick => (QuickLeft, QuickWide), _ => (ClockLeft, ClockWide) };
            dc.DrawRoundedRectangle(Soft, null, new Rect(left, bar.Top + 4, wide, High - 8), 10, 10);
        }
        DrawStart(dc, bar);
        DrawDepot(dc, bar);
        DrawRight(dc, bar);
        DrawApps(dc, bar);
    }

    private void DrawSound(DrawingContext dc, Rect bar)
    {
        if (Array.TrueForAll(heights, h => h == 0)) return;
        var wide = bar.Width / heights.Length;
        dc.PushClip(new RectangleGeometry(bar, 14, 14));
        for (var color = 0; color < 2; color++)
        {
            var shape = new StreamGeometry();
            using (var c = shape.Open())
                for (var i = color; i < heights.Length; i += 2)
                {
                    if (heights[i] <= 0) continue;
                    // Toute la barre, d'un bord à l'autre et jusqu'en haut quand ça tape.
                    var (x, y) = (bar.Left + i * wide, bar.Bottom - heights[i] * bar.Height);
                    c.BeginFigure(new Point(x, bar.Bottom), true, true);
                    c.LineTo(new Point(x, y), false, false);
                    c.LineTo(new Point(x + wide, y), false, false);
                    c.LineTo(new Point(x + wide, bar.Bottom), false, false);
                }
            shape.Freeze();
            dc.DrawGeometry(color == 0 ? first : second, null, shape);
        }
        dc.Pop();
    }

    private static void DrawStart(DrawingContext dc, Rect bar)
    {
        var (x, y) = (bar.Left + 4 + (StartWide - 6) / 2, bar.Top + High / 2);
        for (var i = 0; i < 4; i++)
            dc.DrawRoundedRectangle(White, null, new Rect(x - 9 + i % 2 * 9.5, y - 9 + i / 2 * 9.5, 8.5, 8.5), 1.8, 1.8);
    }

    private void DrawDepot(DrawingContext dc, Rect bar)
    {
        var box = new Rect(DepotLeft, bar.Top + 5, DepotWide, High - 10);
        var count = config.Depot.Count;
        dc.DrawRoundedRectangle(dropping ? Soft : count > 0 ? Softer : null, count == 0 || dropping ? dropping ? DashesOn : Dashes : null, box, 10, 10);
        if (count == 0)
        {
            var text = Text("Dépôt", 12, dropping ? White : Dim);
            dc.DrawText(text, new Point(box.Left + (box.Width - text.Width) / 2, box.Top + (box.Height - text.Height) / 2));
            return;
        }
        for (var i = 0; i < Math.Min(DepotShown, count); i++)
        {
            var spot = new Rect(box.Left + 5 + i * DepotStep + 4, box.Top + 4, 26, 26);
            if (mouse is { } m && over == Zone.Depot && DepotAt(m) == i) dc.DrawRoundedRectangle(Soft, null, Rect.Inflate(spot, 3, 3), 7, 7);
            if (DepotIcon(config.Depot[i]) is { } icon) dc.DrawImage(icon, Fit(icon, spot));
            else dc.DrawRoundedRectangle(null, Dashes, spot, 5, 5);
        }
        if (count <= DepotShown) return;
        var more = Text($"+{count - DepotShown}", 11, White);
        var tag = new Rect(box.Right - more.Width - 9, box.Top - 2, more.Width + 8, 15);
        dc.DrawRoundedRectangle(Back, null, tag, 7, 7);
        dc.DrawText(more, new Point(tag.Left + 4, tag.Top));
    }

    // Les icônes du dépôt ne sont lues qu'une fois, pas à chaque image.
    private readonly Dictionary<string, System.Windows.Media.Imaging.BitmapSource?> depotIcons = new(StringComparer.OrdinalIgnoreCase);
    private System.Windows.Media.Imaging.BitmapSource? DepotIcon(string file) =>
        depotIcons.TryGetValue(file, out var icon) ? icon : depotIcons[file] = ImageService.ShellIcon(file, 64);

    private void DrawRight(DrawingContext dc, Rect bar)
    {
        var middle = bar.Top + High / 2;
        var x = TrayLeft + TrayWide / 2;
        dc.DrawLine(Line, new Point(x - 4.5, middle + 2.5), new Point(x, middle - 2));
        dc.DrawLine(Line, new Point(x, middle - 2), new Point(x + 4.5, middle + 2.5));
        // Deux curseurs : le Wi-Fi, le volume et le reste.
        x = QuickLeft + QuickWide / 2;
        foreach (var (dy, knob) in new[] { (-4.0, -3.0), (4.0, 3.5) })
        {
            dc.DrawLine(Line, new Point(x - 8, middle + dy), new Point(x + 8, middle + dy));
            dc.DrawEllipse(White, null, new Point(x + knob, middle + dy), 2.8, 2.8);
        }
        var now = DateTime.Now.ToString("HH:mm\nddd d MMM", CultureInfo.CurrentCulture);
        if (clock is null || now != clockText)
        {
            clock = Text(clockText = now, 11.5, White);
            clock.TextAlignment = TextAlignment.Center;
            clock.SetFontSize(14, 0, 5);
        }
        dc.DrawText(clock, new Point(ClockLeft + ClockWide / 2, middle - clock.Height / 2));
    }

    private void DrawApps(DrawingContext dc, Rect bar)
    {
        var (left, right) = (TrackLeft, TrackLeft + TrackWide);
        dc.PushClip(new RectangleGeometry(new Rect(left - 4, 0, TrackWide + 8, ActualHeight)));
        var at = mouse ?? left;
        var near = mouse is null ? -1 : AppAt(at);
        // Les plus loin d'abord : celle sous la souris passe devant ses voisines.
        foreach (var app in zoom > 0 ? apps.OrderByDescending(a => Math.Abs(a.X - at)) : apps.AsEnumerable())
        {
            var edge = Math.Clamp(Math.Min((app.X + Step / 2 - left) / 40, (right - app.X + Step / 2) / 40), 0, 1);
            if (edge <= 0) continue;
            var d = app.X - at;
            var size = Icon * (1 + 0.62 * Math.Exp(-d * d / 3000) * zoom);
            var x = app.X + Math.Tanh(d / 50) * 17 * zoom;
            var bottom = bar.Bottom - 7;
            var jump = Math.Abs(Math.Sin(app.Jump * 9)) * app.Jump * 12;
            if (edge < 1) dc.PushOpacity(edge);
            if (app.Active) dc.DrawRoundedRectangle(Soft, null, new Rect(x - 20, bar.Top + 3, 40, High - 6), 10, 10);
            var spot = new Rect(x - size / 2, bottom - size - jump, size, size);
            if (app.Icon is { } icon) dc.DrawImage(icon, Fit(icon, spot));
            else dc.DrawRoundedRectangle(Dim, null, spot, 8, 8);
            if (app.Windows.Count > 0)
            {
                var wide = app.Active ? 14.0 : 5;
                dc.DrawRoundedRectangle(White, null, new Rect(x - wide / 2, bar.Bottom - 5, wide, 3), 1.5, 1.5);
            }
            if (edge < 1) dc.Pop();
        }
        dc.Pop();
        if (near < 0 || zoom < 0.4) return;
        if (name is null || nameText != apps[near].Name)
        {
            name = Text(nameText = apps[near].Name, 13, White);
            name.MaxTextWidth = 260;
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
        }
        var center = Math.Clamp(apps[near].X + Math.Tanh((apps[near].X - at) / 50) * 17 * zoom, name.Width / 2 + 14, ActualWidth - name.Width / 2 - 14);
        var label = new Rect(center - name.Width / 2 - 9, bar.Bottom - 7 - Icon * 1.62 - 31, name.Width + 18, 25);
        dc.PushOpacity(Math.Clamp((zoom - 0.4) * 2, 0, 1));
        dc.DrawRoundedRectangle(Back, null, label, 8, 8);
        dc.DrawText(name, new Point(label.Left + 9, label.Top + (label.Height - name.Height) / 2));
        dc.Pop();
    }

    private static Rect Fit(System.Windows.Media.Imaging.BitmapSource icon, Rect spot)
    {
        var scale = Math.Min(spot.Width / icon.PixelWidth, spot.Height / icon.PixelHeight);
        var (w, h) = (icon.PixelWidth * scale, icon.PixelHeight * scale);
        return new Rect(spot.Left + (spot.Width - w) / 2, spot.Top + (spot.Height - h) / 2, w, h);
    }

    private FormattedText Text(string text, double size, Brush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    // ——— La souris ———

    private void Aim(Point p)
    {
        mouse = p.X;
        over = ZoneAt(p.X);
        ToolTip = over switch
        {
            Zone.Start => "Démarrer",
            Zone.Tray => "Voir les icônes de Windows",
            Zone.Quick => "Wi-Fi, volume et batterie",
            Zone.Clock => DateTime.Now.ToString("dddd d MMMM yyyy", CultureInfo.CurrentCulture),
            Zone.Depot when DepotAt(p.X) is >= 0 and var i => Path.GetFileName(config.Depot[i].TrimEnd('\\')),
            Zone.Depot => "Glisse un fichier ici, il t'attendra",
            _ => null
        };
        Wake();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (press is { } now && e.LeftButton == MouseButtonState.Pressed)
        {
            var dx = p.X - now.LastX;
            var time = Stopwatch.GetTimestamp();
            var moved = now.Moved + Math.Abs(dx);
            if (now.Zone == Zone.Apps)
            {
                turn += dx;
                var ms = Math.Max(4, Stopwatch.GetElapsedTime(now.LastTime, time).TotalMilliseconds);
                speed = speed * 0.6 + dx / ms * 16.67 * 0.4;
            }
            press = now with { LastX = p.X, LastTime = time, Moved = moved };
            if (now.Zone == Zone.Depot && now.Item >= 0 && (p - now.Start).Length > 5) TakeBack(now.Item);
        }
        Aim(p);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (press is not null) return;
        mouse = null;
        over = Zone.None;
        Wake();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        var zone = ZoneAt(p.X);
        press = (zone, zone == Zone.Depot ? DepotAt(p.X) : zone == Zone.Apps ? AppAt(p.X) : -1, p, p.X, Stopwatch.GetTimestamp(), 0);
        (speed, pull) = (0, 0);
        CaptureMouse();
        Wake();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (press is not { } now) return;
        press = null;
        ReleaseMouseCapture();
        var p = e.GetPosition(this);
        if (now.Moved >= 5 && now.Zone == Zone.Apps)
        {
            // Tenue immobile avant de lâcher : la barre reste où on l'a mise.
            if (Stopwatch.GetElapsedTime(now.LastTime).TotalMilliseconds > 90) speed = 0;
            speed = Math.Clamp(speed, -70, 70);
        }
        else if (ZoneAt(p.X) == now.Zone)
        {
            speed = 0;
            Click(now.Zone, now.Item);
        }
        if (!IsMouseOver) { mouse = null; over = Zone.None; }
        Wake();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { press = null; Wake(); }

    private void Click(Zone zone, int item)
    {
        switch (zone)
        {
            case Zone.Start: WindowsBar.WindowsKey(); break;
            case Zone.Quick: WindowsBar.WindowsKey(WindowsBar.A); break;
            case Zone.Clock: WindowsBar.WindowsKey(WindowsBar.N); break;
            case Zone.Tray: owner.ShowWindowsBar(); break;
            case Zone.Depot when item >= 0: Windows32.Launch(config.Depot[item]); break;
            case Zone.Apps when item >= 0 && item < apps.Count: owner.Activate(apps[item]); break;
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        // Molette enfoncée : une fenêtre de plus, comme dans la barre de Windows.
        if (e.ChangedButton == MouseButton.Middle && ZoneAt(e.GetPosition(this).X) == Zone.Apps && AppAt(e.GetPosition(this).X) is >= 0 and var i) owner.Open(apps[i]);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e) => Push(e.Delta / 120.0 * 5);

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        var x = e.GetPosition(this).X;
        var zone = ZoneAt(x);
        if (zone == Zone.Depot) owner.DepotMenu(DepotAt(x));
        else owner.Menu(zone == Zone.Apps && AppAt(x) is >= 0 and var i ? apps[i] : null);
    }

    // ——— Le dépôt ———

    private static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);
    private bool fromDepot;

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Handled = true;
        // « Lien » : on garde l'adresse du fichier, il ne bouge pas de son dossier.
        e.Effects = fromDepot || !HasFiles(e) ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
        var on = e.Effects != DragDropEffects.None;
        if (on == dropping) return;
        dropping = on;
        Wake();
    }

    protected override void OnDragLeave(DragEventArgs e) { dropping = false; Wake(); }

    protected override void OnDrop(DragEventArgs e)
    {
        e.Handled = true;
        dropping = false;
        if (!fromDepot && e.Data.GetData(DataFormats.FileDrop) is string[] files) Deposit(files);
        Wake();
    }

    internal void Deposit(IEnumerable<string> files)
    {
        foreach (var file in files)
            if (!config.Depot.Contains(file, StringComparer.OrdinalIgnoreCase)) config.Depot.Add(file);
        config.Save();
        Wake();
    }

    private void TakeBack(int item)
    {
        var file = config.Depot[item];
        press = null;
        ReleaseMouseCapture();
        (mouse, over) = (null, Zone.None);
        fromDepot = true;
        var taken = DragDropEffects.None;
        try { taken = DragDrop.DoDragDrop(this, new DataObject(DataFormats.FileDrop, new[] { file }), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        catch { }
        fromDepot = false;
        // Lâché nulle part : il reste au dépôt.
        if (taken != DragDropEffects.None || !Path.Exists(file)) { config.Depot.Remove(file); config.Save(); }
        Wake();
    }
}
