using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Vitrine.Models;

namespace Vitrine;

// Les autres allures de chaque widget. La première de chaque liste est celle d'origine, dans Widgets.cs.
internal static partial class Widgets
{
    internal static (string Key, string Label)[] Styles(string type) => type switch
    {
        "clock" => [("Chiffres", "Chiffres"), ("Aiguilles", "Aiguilles"), ("Volets", "À volets"), ("Pile", "Heures sur minutes")],
        "music" => [("Carte", "Carte"), ("Disque", "Disque"), ("Cassette", "Cassette"), ("Mini", "Mini")],
        "calendar" => [("Mois", "Mois"), ("Semaine", "Semaine"), ("Jour", "Jour")],
        "notes" => [("Page", "Page"), ("Liste", "Liste à cocher"), ("Postit", "Post-it")],
        "shortcut" => [("Logo", "Juste le logo"), ("Carte", "Logo dans une carte"), ("Etiquette", "Étiquette")],
        "group" => [("Dossier", "Dossier"), ("Barre", "Barre")],
        _ => [("Simple", "Simple"), ("Ronde", "Ronde"), ("Polaroid", "Polaroid"), ("Tableau", "Tableau")]
    };

    internal static string StyleOf(WidgetConfig config) => config.Get("style", Styles(config.Type)[0].Key);

    internal static void SetStyle(WidgetConfig config, string style)
    {
        if (config.Type == "photo")
        {
            if (style == "Ronde") config.Set("shape", "Rond");
            else if (style != "Simple") config.Set("frame", style);
            return;
        }
        // Un post-it est jaune ; en le quittant, la couleur d'avant revient.
        if (style == "Postit") (config.Theme, config.CustomColor, config.Corner, config.Font) = ("Perso", "#FFE27A", "Carré", "Fun");
        else if (StyleOf(config) == "Postit") (config.Theme, config.Corner, config.Font) = ("Nuit", "Rond", "Moderne");
        config.Set("style", style);
        config.Set("wide", (string?)null);
        config.Set("high", (string?)null);
    }

    private static T Middle<T>(T element) where T : FrameworkElement
    {
        element.HorizontalAlignment = HorizontalAlignment.Center;
        element.VerticalAlignment = VerticalAlignment.Center;
        return element;
    }

    // ---------- Horloges ----------

    private static FrameworkElement Hands(WidgetWindow window)
    {
        var (theme, k) = (look.Theme, look.K);
        var seconds = window.Config.Get("seconds", "non") == "oui";
        var face = Middle(new Grid { Width = 196 * k, Height = 196 * k });
        for (var hour = 0; hour < 12; hour++)
        {
            var main = hour % 3 == 0;
            face.Children.Add(new Border
            {
                Width = (main ? 5 : 3) * k, Height = (main ? 15 : 8) * k, CornerRadius = new CornerRadius(2.5 * k), Background = main ? theme.Foreground : theme.Muted,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = new Point(0.5, 98 * k / ((main ? 15 : 8) * k)), RenderTransform = new RotateTransform(hour * 30)
            });
        }
        RotateTransform Hand(double width, double length, Brush color)
        {
            var turn = new RotateTransform();
            const double tail = 12;
            face.Children.Add(new Border
            {
                Width = width * k, Height = (length + tail) * k, CornerRadius = new CornerRadius(width * k / 2), Background = color,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (98 - length) * k, 0, 0),
                RenderTransformOrigin = new Point(0.5, length / (length + tail)), RenderTransform = turn
            });
            return turn;
        }
        var (hours, minutes) = (Hand(8, 48, theme.Foreground), Hand(5, 74, theme.Foreground));
        var second = seconds ? Hand(2, 80, theme.Accent) : null;
        face.Children.Add(Middle(new Ellipse { Width = 13 * k, Height = 13 * k, Fill = theme.Accent }));
        void Tick()
        {
            var now = DateTime.Now;
            hours.Angle = (now.Hour % 12 + now.Minute / 60.0) * 30;
            minutes.Angle = now.Minute * 6;
            if (second is not null) second.Angle = now.Second * 6;
        }
        Tick();
        window.Every(TimeSpan.FromSeconds(seconds ? 1 : 2), Tick);
        // Un cadran est rond, sauf si on l'a étiré.
        if (look.W == look.H) look = look with { Radius = 999 };
        return Card(240 * look.W, 240 * look.H, face, 0);
    }

    private static TextBlock Digits(double size, Brush color)
    {
        var text = Text("", size, color, FontWeights.Bold);
        Typography.SetNumeralStyle(text, FontNumeralStyle.Lining);
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return Middle(text);
    }

    private static string HoursOf(WidgetConfig config, DateTime now) => config.Get("format", "24") == "12" ? now.ToString("%h") : now.ToString("HH");

    private static FrameworkElement Flaps(WidgetWindow window)
    {
        var (theme, k) = (look.Theme, look.K);
        var row = Middle(new StackPanel { Orientation = Orientation.Horizontal });
        TextBlock Flap(double left)
        {
            var text = Digits(82 * k, B("#F4F1EA"));
            var tile = new Grid { Width = 128 * k, Height = 126 * k, Margin = new Thickness(left, 0, 0, 0) };
            tile.Children.Add(new Border { Background = B("#26242B"), CornerRadius = new CornerRadius(12 * k) });
            tile.Children.Add(new Border { Background = B("#1C1A20"), CornerRadius = new CornerRadius(0, 0, 12 * k, 12 * k), Margin = new Thickness(0, 63 * k, 0, 0) });
            tile.Children.Add(text);
            // La fente entre les deux volets, et les deux charnières.
            tile.Children.Add(new Border { Height = 3 * k, Background = B("#0C0B0E"), VerticalAlignment = VerticalAlignment.Center });
            foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
                tile.Children.Add(new Border { Width = 5 * k, Height = 18 * k, Background = B("#0C0B0E"), HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(tile);
            return text;
        }
        var (hours, minutes) = (Flap(0), Flap(10 * k));
        void Tick() => (hours.Text, minutes.Text) = (HoursOf(window.Config, DateTime.Now), DateTime.Now.ToString("mm"));
        Tick();
        window.Every(TimeSpan.FromSeconds(2), Tick);
        return Card(306 * look.W, 166 * look.H, row, 0);
    }

    private static FrameworkElement Stacked(WidgetWindow window)
    {
        var (theme, k) = (look.Theme, look.K);
        var (hours, minutes) = (Digits(104 * k, theme.Foreground), Digits(104 * k, theme.Accent));
        foreach (var text in new[] { hours, minutes })
        {
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            text.LineHeight = 92 * k;
        }
        void Tick() => (hours.Text, minutes.Text) = (HoursOf(window.Config, DateTime.Now), DateTime.Now.ToString("mm"));
        Tick();
        window.Every(TimeSpan.FromSeconds(2), Tick);
        return Card(178 * look.W, 232 * look.H, Middle(new StackPanel { Children = { hours, minutes } }), 0);
    }

    // ---------- Calendriers ----------

    private static void NextDay(WidgetWindow window, DateTime today) =>
        window.Every(TimeSpan.FromMinutes(1), () => { if (DateTime.Today != today) window.Rebuild(); });

    private static FrameworkElement Today(WidgetWindow window)
    {
        var (theme, k, today) = (look.Theme, look.K, DateTime.Today);
        var month = Middle(Text(Capitalize(today.ToString("MMMM", French)), 17 * k, theme.OnAccent, FontWeights.Bold));
        var number = Middle(Text(today.Day.ToString(), 104 * k, theme.Foreground, FontWeights.Bold));
        Typography.SetNumeralStyle(number, FontNumeralStyle.Lining);
        number.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        number.LineHeight = 108 * k;
        var name = Middle(Text(Capitalize(today.ToString("dddd", French)), 16 * k, theme.Muted, FontWeights.SemiBold));
        var (width, height) = (190 * look.W, 214 * look.H);
        var round = Math.Min(Math.Min(look.Radius, 40 * k), Math.Min(width, height) / 2);
        look = look with { Radius = round };
        var page = new DockPanel();
        var band = new Border { Height = 42 * k, Background = theme.Accent, CornerRadius = new CornerRadius(Math.Max(0, round - 1), Math.Max(0, round - 1), 0, 0), Child = month };
        DockPanel.SetDock(band, Dock.Top);
        page.Children.Add(band);
        page.Children.Add(Middle(new StackPanel { Children = { number, name } }));
        NextDay(window, today);
        return Card(width, height, page, 0);
    }

    private static FrameworkElement Week(WidgetWindow window)
    {
        var (theme, k, today) = (look.Theme, look.K, DateTime.Today);
        var back = window.Config.Get("weekstart", "Lundi") == "Dimanche" ? (int)today.DayOfWeek : ((int)today.DayOfWeek + 6) % 7;
        var row = new UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 7; i++)
        {
            var day = today.AddDays(i - back);
            var now = day == today;
            row.Children.Add(Middle(new Border
            {
                Width = 44 * k, Height = 74 * k, CornerRadius = new CornerRadius(Math.Min(look.Radius, 22 * k)), Background = now ? theme.Accent : Brushes.Transparent,
                Child = Middle(new StackPanel
                {
                    Children =
                    {
                        Middle(Text(day.ToString("ddd", French).TrimEnd('.'), 12 * k, now ? theme.OnAccent : theme.Muted, FontWeights.SemiBold)),
                        Middle(Text(day.Day.ToString(), 21 * k, now ? theme.OnAccent : theme.Foreground, FontWeights.Bold))
                    }
                })
            }));
        }
        NextDay(window, today);
        return Card(372 * look.W, 102 * look.H, row, 12 * k);
    }

    // ---------- Liste à cocher ----------

    // Une ligne cochée commence par ça : la liste reste un texte normal, lisible dans les autres styles.
    internal const string Done = "✔ ";

    internal static List<string> LinesOf(WidgetConfig config) => [.. config.Text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0)];

    private static FrameworkElement CheckList(WidgetWindow window)
    {
        var (config, theme, k) = (window.Config, look.Theme, Scale(window.Config.Size));
        var size = config.Get("textsize", "Normal") switch { "Petit" => 13.0, "Grand" => 20.0, _ => 16.0 } * k;
        var lines = LinesOf(config);
        void Write()
        {
            config.Text = string.Join('\n', lines);
            window.SaveSoon();
        }
        var dock = new DockPanel();
        var head = Text(config.Get("title", "Notes"), 14 * k, theme.Muted, FontWeights.SemiBold);
        head.Margin = new Thickness(2, 0, 0, 8 * k);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        var list = new StackPanel();
        void Add(int index)
        {
            var mark = Middle(Icon("\uE73E", size * 0.7, theme.OnAccent));
            var circle = new Border { Width = size * 1.25, Height = size * 1.25, CornerRadius = new CornerRadius(size * 0.625), BorderThickness = new Thickness(2), Child = mark, VerticalAlignment = VerticalAlignment.Top };
            var text = Text("", size, theme.Foreground, FontWeights.Normal);
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(10 * k, 0, 0, 0);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8 * k), Background = Brushes.Transparent, Cursor = Cursors.Hand, Children = { circle, text } };
            void Draw()
            {
                var done = lines[index].StartsWith(Done);
                text.Text = done ? lines[index][Done.Length..] : lines[index];
                text.TextDecorations = done ? TextDecorations.Strikethrough : null;
                text.Opacity = done ? 0.55 : 1;
                mark.Visibility = done ? Visibility.Visible : Visibility.Hidden;
                circle.Background = done ? theme.Accent : Brushes.Transparent;
                circle.BorderBrush = done ? theme.Accent : theme.Muted;
            }
            Draw();
            row.MouseLeftButtonDown += (_, e) => e.Handled = true;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                lines[index] = lines[index].StartsWith(Done) ? lines[index][Done.Length..] : Done + lines[index];
                Draw();
                Write();
            };
            list.Children.Add(row);
        }
        for (var i = 0; i < lines.Count; i++) Add(i);
        var box = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = theme.Foreground, CaretBrush = theme.Foreground, FontSize = size, FontFamily = look.Font, Padding = new Thickness(0) };
        var hint = Text("Ajouter, puis Entrée", size, theme.Muted, FontWeights.Normal);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(2, 0, 0, 0);
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || box.Text.Trim().Length == 0) return;
            lines.Add(box.Text.Trim());
            Add(lines.Count - 1);
            box.Clear();
            Write();
            scroll.ScrollToEnd();
        };
        var entry = new Grid { Margin = new Thickness(0, 6 * k, 0, 0), Children = { box, hint } };
        DockPanel.SetDock(entry, Dock.Bottom);
        dock.Children.Add(entry);
        dock.Children.Add(scroll);
        return Card(270 * look.W, 280 * look.H, dock, 22 * k);
    }

    // ---------- Applis ----------

    // Le logo et le nom côte à côte.
    private static FrameworkElement Tag(WidgetWindow window)
    {
        var (config, theme, k, target) = (window.Config, look.Theme, look.K, window.Config.Target!);
        window.DoubleClicked = () => Open(target);
        var name = config.Get("name", "") is { Length: > 0 } chosen ? chosen : NameOf(target);
        var label = Text(name, 16 * k, theme.Foreground, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(12 * k, 0, 6 * k, 0);
        var card = Card(214 * look.W, 64 * look.H, new DockPanel { Children = { Logo(target, 40 * k), label } }, 11 * k);
        card.ToolTip = name;
        card.Cursor = Cursors.Hand;
        return card;
    }

    // Les applis côte à côte : un clic sur une l'ouvre tout de suite, sans passer par le grand panneau.
    private static FrameworkElement Bar(WidgetWindow window)
    {
        var (config, k, apps) = (window.Config, look.K, Here(window.Config));
        // Étirée, elle passe sur plusieurs lignes au lieu de cacher des applis.
        var (cell, width) = (62 * k, 0.0);
        var columns = Math.Clamp((int)Math.Round(apps.Count * look.W / look.K), 1, apps.Count);
        var rows = (int)Math.Ceiling(apps.Count / (double)columns);
        width = columns * cell + 16 * k;
        var grid = Middle(new UniformGrid { Columns = columns, Rows = rows });
        foreach (var target in apps)
        {
            var logo = Middle(Logo(target, 44 * k));
            var spot = new Border { Width = cell, Height = cell, Background = Brushes.Transparent, CornerRadius = new CornerRadius(14 * k), Child = logo, ToolTip = NameOf(target), Tag = target };
            spot.MouseEnter += (_, _) => logo.Opacity = 0.75;
            spot.MouseLeave += (_, _) => logo.Opacity = 1;
            grid.Children.Add(spot);
        }
        window.Clicked = () =>
        {
            if (grid.Children.OfType<Border>().FirstOrDefault(s => s.IsMouseOver) is { Tag: string app }) Open(app);
        };
        var card = Card(width, rows * cell + 16 * k, grid, 0);
        card.Cursor = Cursors.Hand;
        return card;
    }

    // ---------- Musique ----------

    // Les morceaux d'un lecteur, déjà branchés : chaque style les range à sa façon.
    private sealed record Player(TextBlock Title, TextBlock Artist, TextBlock Play, TextBlock Time, Grid Track, Border Cover, Func<bool> Playing, Action Toggle, Action Previous, Action Next);

    // Huit images par seconde suffisent pour voir tourner.
    private static void Spin(WidgetWindow window, Player player, double step, params RotateTransform[] turns) => window.Every(TimeSpan.FromMilliseconds(125), () =>
    {
        if (!player.Playing()) return;
        foreach (var turn in turns) turn.Angle = (turn.Angle + step) % 360;
    });

    // Une image fixe de ce qui ne bouge pas : sans ça, l'ombre et les sillons seraient recalculés à chaque tour.
    private static Image Still(FrameworkElement element, double width, double height, double around)
    {
        var (w, h) = (width + 2 * around, height + 2 * around);
        var box = new Grid { Width = w, Height = h, Children = { element } };
        element.Margin = new Thickness(around);
        box.Measure(new Size(w, h));
        box.Arrange(new Rect(0, 0, w, h));
        var image = new RenderTargetBitmap((int)Math.Ceiling(w * Dpi), (int)Math.Ceiling(h * Dpi), 96 * Dpi, 96 * Dpi, PixelFormats.Pbgra32);
        image.Render(box);
        image.Freeze();
        return new Image { Source = image, Width = w, Height = h, Margin = new Thickness(-around), Stretch = Stretch.Fill };
    }

    private static Border Skip(string glyph, double k, Action action) => Tap(Icon(glyph, 15 * k, look.Theme.Foreground), 34 * k, Brushes.Transparent, action);

    private static UIElement Record(WidgetWindow window, Player p, double k)
    {
        var (theme, turn) = (look.Theme, new RotateTransform());
        var disc = Middle(new Grid { Width = 208 * k, Height = 208 * k });
        var grooves = new Grid { Width = 208 * k, Height = 208 * k, Children = { new Ellipse { Fill = B("#131216") } } };
        for (var size = 196; size > 104; size -= 13)
            grooves.Children.Add(Middle(new Ellipse { Width = size * k, Height = size * k, Stroke = B(size % 2 == 0 ? "#2C2A31" : "#232128"), StrokeThickness = 1.2 * k }));
        disc.Children.Add(Still(grooves, 208 * k, 208 * k, 0));
        p.Cover.RenderTransformOrigin = new Point(0.5, 0.5);
        p.Cover.RenderTransform = turn;
        disc.Children.Add(Middle(p.Cover));
        disc.Children.Add(Middle(new Ellipse { Width = 11 * k, Height = 11 * k, Fill = B("#131216"), Stroke = B("#F4F1EA"), StrokeThickness = 2 * k }));
        // Le bras se pose sur le disque quand ça joue.
        var arm = new RotateTransform { CenterX = 14 * k, CenterY = 14 * k };
        var stick = new Canvas { Width = 28 * k, Height = 120 * k, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, RenderTransform = arm, IsHitTestVisible = false };
        void Part(double x, double y, double width, double height, double radius, string color)
        {
            var part = new Border { Width = width * k, Height = height * k, CornerRadius = new CornerRadius(radius * k), Background = B(color) };
            Canvas.SetLeft(part, x * k);
            Canvas.SetTop(part, y * k);
            stick.Children.Add(part);
        }
        Part(12, 14, 4, 88, 2, "#D9D5CC");
        Part(9, 96, 10, 20, 3, "#F4F1EA");
        Part(2, 2, 24, 24, 12, "#8E8A83");
        Part(9, 9, 10, 10, 5, "#F4F1EA");
        disc.Children.Add(stick);
        void Rest() => arm.Angle = p.Playing() ? 26 : 2;
        Rest();
        window.Every(TimeSpan.FromMilliseconds(300), Rest);
        Spin(window, p, 6, turn);

        var button = Tap(p.Play, 38 * k, theme.Accent, p.Toggle);
        button.Margin = new Thickness(6 * k, 0, 6 * k, 0);
        var controls = Middle(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6 * k, 0, 0), Children = { Skip("\uE892", k, p.Previous), button, Skip("\uE893", k, p.Next) } });
        p.Title.Margin = new Thickness(0, 12 * k, 0, 0);
        p.Time.Margin = new Thickness(0, 2 * k, 0, 0);
        var stack = Middle(new StackPanel { Width = 210 * k, Children = { disc, Middle(p.Title), Middle(p.Artist), Middle(p.Time), controls } });
        return stack;
    }

    private static UIElement Tape(WidgetWindow window, Player p, double k, out Action<double> wound)
    {
        var turns = new[] { new RotateTransform(), new RotateTransform() };
        var rolls = new Ellipse[2];
        // La fenêtre avec les deux bobines : la bande passe de l'une à l'autre au fil du morceau.
        var glass = new Grid { Height = 74 * k, ClipToBounds = true };
        glass.Children.Add(new Border { Background = B("#1B191F"), CornerRadius = new CornerRadius(37 * k) });
        for (var i = 0; i < 2; i++)
        {
            var reel = new Grid { Width = 66 * k, Height = 66 * k, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, Margin = new Thickness(6 * k, 0, 6 * k, 0) };
            rolls[i] = Middle(new Ellipse { Fill = B("#5B3F30") });
            reel.Children.Add(rolls[i]);
            var hub = Middle(new Grid { Width = 32 * k, Height = 32 * k, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = turns[i] });
            hub.Children.Add(new Ellipse { Fill = B("#F4F1EA") });
            hub.Children.Add(Middle(new Ellipse { Width = 18 * k, Height = 18 * k, Fill = B("#1B191F") }));
            for (var tooth = 0; tooth < 6; tooth++)
                hub.Children.Add(new Border
                {
                    Width = 3.5 * k, Height = 6 * k, Margin = new Thickness(0, 6 * k, 0, 0), Background = B("#F4F1EA"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                    RenderTransformOrigin = new Point(0.5, 10.0 / 6), RenderTransform = new RotateTransform(tooth * 60)
                });
            reel.Children.Add(hub);
            glass.Children.Add(reel);
        }
        void Wind(double share)
        {
            // La surface de bande reste la même en tout.
            double Size(double part) => Math.Sqrt(36 * 36 + part * (64 * 64 - 36 * 36)) * k;
            rolls[0].Width = rolls[0].Height = Size(1 - share);
            rolls[1].Width = rolls[1].Height = Size(share);
        }
        Wind(0);
        wound = Wind;
        glass.Children.Add(Middle(Tap(p.Play, 38 * k, look.Theme.Accent, p.Toggle)));
        Spin(window, p, 17, turns);

        // L'étiquette en papier, avec le titre écrit dessus.
        p.Title.Foreground = B("#26222B");
        p.Artist.Foreground = B("#8026222B");
        p.Time.Foreground = B("#8026222B");
        p.Title.FontSize = 16 * k;
        var label = new Border
        {
            Background = B("#F4F1EA"), CornerRadius = new CornerRadius(Math.Min(10 * k, look.Radius)), Padding = new Thickness(14 * k, 8 * k, 14 * k, 9 * k),
            Child = new StackPanel { Children = { p.Title, Beside(p.Artist, p.Time) } }
        };
        var row = new DockPanel { Margin = new Thickness(0, 14 * k, 0, 0) };
        var (previous, next) = (Skip("\uE892", k, p.Previous), Skip("\uE893", k, p.Next));
        DockPanel.SetDock(next, Dock.Right);
        row.Children.Add(previous);
        row.Children.Add(next);
        glass.Margin = new Thickness(6 * k, 0, 6 * k, 0);
        row.Children.Add(glass);
        look = look with { Radius = Math.Min(look.Radius, 22 * k) };
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, row } };
    }

    private static UIElement Slim(Player p, double k)
    {
        p.Title.FontSize = 14 * k;
        p.Artist.FontSize = 12 * k;
        p.Play.FontSize = 15 * k;
        var button = Tap(p.Play, 36 * k, look.Theme.Accent, p.Toggle);
        DockPanel.SetDock(button, Dock.Right);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11 * k, 0, 8 * k, 0), Children = { p.Title, p.Artist } };
        return new DockPanel { VerticalAlignment = VerticalAlignment.Center, Children = { p.Cover, button, texts } };
    }
}
