using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Poche;

// La bosse au bord droit de l'écran, qui se gonfle pour montrer les copies.
internal sealed class Pocket : Window
{
    internal const double Wide = 330, Tall = 560, Thick = 9, Small = 34, PanelWide = 300;
    private static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Brush Back = Solid(0xFF, 0x1C, 0x1C, 0x1E), Line = Solid(0xFF, 0x55, 0x55, 0x59), Over = Solid(0xFF, 0x33, 0x33, 0x37),
        Ink = Solid(0xFF, 0xF2, 0xF2, 0xF2), Soft = Solid(0xFF, 0xA6, 0xA6, 0xAB), Rest = Solid(1, 0, 0, 0);

    private readonly App app;
    private readonly System.Windows.Shapes.Path shape = new() { Fill = Back, Stroke = Line, StrokeThickness = 1 };
    private readonly Grid panel = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel list = new();
    private readonly ScrollViewer scroll;
    private readonly TextBlock title = Say("Poche", 15), undo, clear;
    private readonly Dictionary<string, BitmapSource?> pictures = [];
    private readonly DispatcherTimer wait = new(DispatcherPriority.Input);
    private bool open, running, holding, waitOpens;
    private double grown, speed, bump, high = 200;
    private TimeSpan last;

    internal bool Opened => open;

    private static Brush Solid(byte a, byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromArgb(a, r, g, b)); s.Freeze(); return s; }
    private static TextBlock Say(string text, double size, Brush? color = null) => new() { Text = text, FontSize = size, Foreground = color ?? Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    internal Pocket(App app)
    {
        this.app = app;
        (Title, WindowStyle, AllowsTransparency, Background, ResizeMode) = ("Poche", WindowStyle.None, true, null, ResizeMode.NoResize);
        (ShowInTaskbar, ShowActivated, Topmost, Width, Height) = (false, false, true, Wide, Tall);
        (Left, Top) = (-5000, -5000);
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SourceInitialized += (_, _) => Fenetres.MakeQuiet(new WindowInteropHelper(this).Handle);

        scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        undo = Word("Annuler", app.Undo);
        clear = Word("Tout vider", app.Clear);
        var head = new Grid { Height = 40, Background = Rest, Cursor = Cursors.SizeNS, Margin = new Thickness(10, 0, 10, 0) };
        head.Children.Add(title);
        var words = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        words.Children.Add(undo);
        words.Children.Add(clear);
        head.Children.Add(words);
        MakeMovable(head);
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition());
        panel.Children.Add(head);
        Grid.SetRow(scroll, 1);
        panel.Children.Add(scroll);
        (panel.Width, panel.HorizontalAlignment, panel.VerticalAlignment, panel.Margin) = (PanelWide - 12, HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 4, 0));

        var root = new Grid();
        root.Children.Add(shape);
        root.Children.Add(panel);
        Content = root;
        wait.Tick += (_, _) => { wait.Stop(); if (waitOpens) OpenUp(); else if (!holding && root.ContextMenu?.IsOpen != true) CloseUp(); };
        root.MouseEnter += (_, e) =>
        {
            // Un bouton tenu : on est en train de faire défiler une page ou de déplacer quelque chose.
            if (!open && (e.LeftButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed)) return;
            if (open) wait.Stop(); else Wait(true, 130);
        };
        root.MouseLeave += (_, _) => { if (open) Wait(false, 280); else wait.Stop(); };
        shape.MouseLeftButtonUp += (_, _) => OpenUp();
        ContextMenuService.SetIsEnabled(root, false);
        root.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var menu = root.ContextMenu = app.Menu();
            menu.Closed += (_, _) => { if (!IsMouseOver) Wait(false, 280); };
            menu.IsOpen = true;
        };
        Refresh();
        Draw();
    }

    private void Wait(bool opens, int time)
    {
        waitOpens = opens;
        wait.Stop();
        wait.Interval = TimeSpan.FromMilliseconds(time);
        wait.Start();
    }

    // Contre le bord droit de l'écran principal, en vrais pixels.
    internal void Put()
    {
        if (Soi.Capture) return;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var screen = Fenetres.ScreenOf(0, 0).Full;
        var (w, h) = ((int)Math.Round(Wide * dpi), (int)Math.Round(Tall * dpi));
        Fenetres.Place(new WindowInteropHelper(this).Handle, screen.Right - w, screen.Top + (int)Math.Round((screen.Height - h) * Math.Clamp(app.Config.Height, 0, 1)), w, h);
    }

    // On attrape le haut de Poche pour la mettre plus haut ou plus bas.
    private void MakeMovable(FrameworkElement head)
    {
        var (from, place) = (0, 0.0);
        head.MouseLeftButtonDown += (_, e) => { holding = true; (from, place) = (Fenetres.Cursor().Y, app.Config.Height); head.CaptureMouse(); e.Handled = true; };
        head.MouseMove += (_, _) =>
        {
            if (!head.IsMouseCaptured) return;
            var free = Fenetres.ScreenOf(0, 0).Full.Height - ActualHeight * VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (free <= 0) return;
            app.Config.Height = Math.Clamp(place + (Fenetres.Cursor().Y - from) / free, 0, 1);
            Put();
        };
        head.MouseLeftButtonUp += (_, _) => head.ReleaseMouseCapture();
        head.LostMouseCapture += (_, _) => { holding = false; Soi.Save(app.Config); if (!IsMouseOver) Wait(false, 280); };
    }

    // ——— Ouvrir, fermer ———

    internal void OpenUp()
    {
        if (open || !IsVisible) return;
        open = true;
        Refresh();
        scroll.ScrollToTop();
        Run();
        // Ouverte sans la souris dessus, elle se referme d'elle-même.
        if (!IsMouseOver) Wait(false, 5000);
    }

    internal void CloseUp()
    {
        wait.Stop();
        if (!open) return;
        open = false;
        panel.Visibility = Visibility.Collapsed;
        Run();
    }

    internal void Vanish()
    {
        CloseUp();
        (grown, speed, bump) = (0, 0, 0);
        Draw();
        Hide();
    }

    internal void Bounce()
    {
        if (open) return;
        bump = 1;
        Run();
    }

    private void Run()
    {
        if (running) return;
        running = true;
        last = TimeSpan.Zero;
        CompositionTarget.Rendering += Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == last) return;
        var f = last == TimeSpan.Zero ? 1 : Math.Min(4, (now - last).TotalSeconds * 60);
        last = now;
        Step(f);
        if (grown != Goal || bump > 0) return;
        running = false;
        CompositionTarget.Rendering -= Frame;
        // Fermée, elle ne garde pas les images en mémoire.
        if (!open) { list.Children.Clear(); pictures.Clear(); }
    }

    private double Goal => open ? 1 : 0;

    internal void Step(double f)
    {
        for (; f > 0; f -= 1)
        {
            var part = Math.Min(1, f);
            speed = (speed + (Goal - grown) * 0.10 * part) * Math.Pow(0.66, part);
            grown += speed * part;
            bump *= Math.Pow(0.86, part);
        }
        if (Math.Abs(Goal - grown) < 0.002 && Math.Abs(speed) < 0.002) (grown, speed) = (Goal, 0);
        if (bump < 0.02) bump = 0;
        if (open && grown > 0.82) panel.Visibility = Visibility.Visible;
        Draw();
    }

    // Le contour : deux petites courbes rejoignent le bord de l'écran, comme une poche qui se gonfle.
    private void Draw()
    {
        var t = Math.Max(0, grown);
        var deep = Math.Max(1, Thick + (PanelWide - Thick) * t + 12 * bump);
        var half = Small + (high / 2 - Small) * Math.Min(1.02, t);
        double w = Wide, c = Tall / 2, r = Math.Min(14, deep / 2), y = 16;
        double top = c - half, bottom = c + half;
        var g = new StreamGeometry();
        using (var d = g.Open())
        {
            d.BeginFigure(new Point(w + 2, top - y), true, true);
            d.LineTo(new Point(w, top - y), true, false);
            d.QuadraticBezierTo(new Point(w, top), new Point(w - r, top), true, false);
            d.LineTo(new Point(w - deep + r, top), true, false);
            d.QuadraticBezierTo(new Point(w - deep, top), new Point(w - deep, top + y), true, false);
            d.LineTo(new Point(w - deep, bottom - y), true, false);
            d.QuadraticBezierTo(new Point(w - deep, bottom), new Point(w - deep + r, bottom), true, false);
            d.LineTo(new Point(w - r, bottom), true, false);
            d.QuadraticBezierTo(new Point(w, bottom), new Point(w, bottom + y), true, false);
            d.LineTo(new Point(w + 2, bottom + y), true, false);
        }
        g.Freeze();
        shape.Data = g;
    }

    // ——— La liste ———

    internal void Refresh()
    {
        if (!open && !Soi.Capture) return;
        list.Children.Clear();
        title.Text = app.Config.Paused ? "Poche (en pause)" : "Poche";
        undo.Visibility = app.CanUndo ? Visibility.Visible : Visibility.Collapsed;
        clear.Visibility = app.Kept.Exists(c => !c.Pinned) ? Visibility.Visible : Visibility.Collapsed;
        double tall = 0;
        foreach (var copy in Copies.Sort(app.Kept)) { var row = Row(copy); list.Children.Add(row); tall += row.Height; }
        if (app.Kept.Count == 0)
        {
            var empty = Say("Copie quelque chose, ça arrive ici.", 14, Soft);
            (empty.Height, empty.Margin) = (44, new Thickness(10, 10, 10, 0));
            list.Children.Add(empty);
            tall = 54;
        }
        high = Math.Min(Tall - 40, 40 + tall + 12);
        panel.Height = high - 6;
        Draw();
    }

    private Border Row(Copy copy)
    {
        var grid = new Grid();
        FrameworkElement what;
        double tall = 40;
        if (copy.Kind == "image")
        {
            if (!pictures.TryGetValue(copy.Id, out var picture)) pictures[copy.Id] = picture = Copies.Image(copy, 360);
            if (picture is null) what = Say("Image introuvable", 14, Soft);
            else
            {
                tall = Math.Clamp((double)picture.PixelHeight * (PanelWide - 36) / picture.PixelWidth, 48, 110) + 12;
                what = new Image { Source = picture, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 6) };
            }
        }
        else
        {
            var text = Say(copy.Label, 14);
            if (copy.Kind == "lien") text.TextDecorations = TextDecorations.Underline;
            what = text;
            if (Copies.ColorOf(copy) is { } color)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(new Border { Width = 20, Height = 20, Background = new SolidColorBrush(color), BorderBrush = Line, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0) });
                line.Children.Add(text);
                what = line;
            }
        }
        grid.Children.Add(what);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Background = Over, Visibility = Visibility.Collapsed };
        tools.Children.Add(Tool("\uE718", copy.Pinned ? "Ne plus épingler" : "Garder en haut", () => app.Pin(copy)));
        tools.Children.Add(Tool("\uE74D", "Supprimer", () => app.Remove(copy)));
        if (copy.Pinned)
        {
            what.Margin = new Thickness(what.Margin.Left, what.Margin.Top, 22, what.Margin.Bottom);
            grid.Children.Add(new TextBlock { Text = "\uE718", FontFamily = Glyphs, FontSize = 12, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        }
        grid.Children.Add(tools);
        var row = new Border { Child = grid, Height = tall, Padding = new Thickness(10, 0, 6, 0), CornerRadius = new CornerRadius(6), Background = Rest, Cursor = Cursors.Hand };
        row.MouseEnter += (_, _) => { row.Background = Over; tools.Visibility = Visibility.Visible; };
        row.MouseLeave += (_, _) => { row.Background = Rest; tools.Visibility = Visibility.Collapsed; };

        // Un clic colle. Garder le bouton appuyé et tirer : la copie suit la souris.
        Point? from = null;
        row.MouseLeftButtonDown += (_, e) => { from = e.GetPosition(this); e.Handled = true; };
        row.MouseMove += (_, e) =>
        {
            if (from is not { } start || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - start).Length < 7) return;
            from = null;
            if (Copies.Data(copy) is not { } data) return;
            holding = true;
            try { DragDrop.DoDragDrop(row, data, DragDropEffects.Copy); } catch { }
            holding = false;
            if (!IsMouseOver) CloseUp();
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (from is null) return;
            from = null;
            app.Paste(copy);
        };
        return row;
    }

    private static Border Tool(string glyph, string tip, Action action)
    {
        var text = new TextBlock { Text = glyph, FontFamily = Glyphs, FontSize = 14, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var tool = new Border { Child = text, Width = 32, Height = 32, Background = Rest, ToolTip = tip };
        tool.MouseEnter += (_, _) => text.Foreground = Ink;
        tool.MouseLeave += (_, _) => text.Foreground = Soft;
        OnTap(tool, action);
        return tool;
    }

    private static TextBlock Word(string text, Action action)
    {
        var word = Say(text, 13, Soft);
        (word.Background, word.Padding, word.Cursor) = (Rest, new Thickness(12, 6, 0, 6), Cursors.Hand);
        word.MouseEnter += (_, _) => word.Foreground = Ink;
        word.MouseLeave += (_, _) => word.Foreground = Soft;
        OnTap(word, action);
        return word;
    }

    private static void OnTap(UIElement element, Action action)
    {
        element.MouseLeftButtonDown += (_, e) => e.Handled = true;
        element.MouseLeftButtonUp += (_, e) => { e.Handled = true; action(); };
    }
}
