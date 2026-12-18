using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using AllAppli.Services;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace AllAppli;

internal static class Widgets
{
    internal static readonly (string Type, string Name)[] Catalog =
    [
        ("photo", "Photo"), ("clock", "Horloge"), ("music", "Musique"),
        ("calendar", "Calendrier"), ("notes", "Notes"), ("shortcut", "Raccourci")
    ];

    internal static readonly string[] Themes = ["Nuit", "Clair", "Rose", "Océan"];

    internal sealed record Theme(Brush Background, Brush Foreground, Brush Muted, Brush Border, Brush Accent, Brush OnAccent);

    private static readonly CultureInfo French = new("fr-FR");
    private static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush B(string hex)
    {
        var brush = new SolidColorBrush(C(hex));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush G(string from, string to)
    {
        var brush = new LinearGradientBrush(C(from), C(to), new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    internal static Theme ThemeOf(string name) => name switch
    {
        "Clair" => new(B("#F0FFFFFF"), B("#17131F"), B("#8517131F"), B("#FFFFFFFF"), G("#FF5F9E", "#FF9F5F"), Brushes.White),
        "Rose" => new(G("#F5FF5F9E", "#F5FFA25F"), Brushes.White, B("#DDFFFFFF"), B("#55FFFFFF"), B("#FFFFFF"), B("#FF5F9E")),
        "Océan" => new(G("#F52F6FE0", "#F527C2C0"), Brushes.White, B("#DDFFFFFF"), B("#55FFFFFF"), B("#FFFFFF"), B("#2F6FE0")),
        _ => new(G("#EE1C1A2B", "#EE2B2542"), Brushes.White, B("#A8FFFFFF"), B("#30FFFFFF"), G("#FFC76B", "#FF7DA8"), B("#17131F"))
    };

    private static double Scale(string size) => size switch { "S" => 0.8, "L" => 1.3, _ => 1.0 };

    internal static FrameworkElement Build(WidgetWindow window)
    {
        var config = window.Config;
        var theme = ThemeOf(config.Theme);
        var k = Scale(config.Size);
        window.Clicked = null;
        return config.Type switch
        {
            "clock" => Clock(window, theme, k),
            "music" => Music(window, theme, k),
            "calendar" => Calendar(window, theme, k),
            "notes" => Notes(window, theme, k),
            "shortcut" => Shortcut(window, theme, k),
            _ => Photo(window, theme, k)
        };
    }

    // ---------- Briques ----------

    private static Border Card(Theme theme, double width, double height, UIElement child, double padding) => new()
    {
        Width = width, Height = height, CornerRadius = new CornerRadius(26), Background = theme.Background,
        BorderBrush = theme.Border, BorderThickness = new Thickness(1), Padding = new Thickness(padding), Child = child,
        Margin = new Thickness(18), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = 0.35 }
    };

    private static TextBlock Text(string text, double size, Brush color, FontWeight weight) => new()
    {
        Text = text, FontSize = size, Foreground = color, FontWeight = weight, FontFamily = Font, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static TextBlock Icon(string glyph, double size, Brush color) => new()
    {
        Text = glyph, FontSize = size, Foreground = color, FontFamily = IconFont,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private static Border Tap(UIElement content, double size, Brush background, Action action)
    {
        var button = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = background,
            Child = content, Cursor = Cursors.Hand
        };
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; action(); };
        button.MouseEnter += (_, _) => button.Opacity = 0.75;
        button.MouseLeave += (_, _) => button.Opacity = 1;
        return button;
    }

    private static StackPanel Plus(Theme theme, double k, string label)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new Border
        {
            Width = 54 * k, Height = 54 * k, CornerRadius = new CornerRadius(27 * k), Background = theme.Accent,
            Child = Icon("", 22 * k, theme.OnAccent), HorizontalAlignment = HorizontalAlignment.Center
        });
        var text = Text(label, 14 * k, theme.Foreground, FontWeights.SemiBold);
        text.Margin = new Thickness(0, 10 * k, 0, 0);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(text);
        return stack;
    }

    private static Grid Dashed(Theme theme, double k, UIElement inside)
    {
        var grid = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        grid.Children.Add(new Rectangle
        {
            RadiusX = 18 * k, RadiusY = 18 * k, Stroke = theme.Muted, StrokeThickness = 2, StrokeDashArray = [4, 3], Opacity = 0.7
        });
        grid.Children.Add(inside);
        return grid;
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], French) + text[1..];

    // ---------- Horloge ----------

    private static FrameworkElement Clock(WidgetWindow window, Theme theme, double k)
    {
        var time = Text("", 72 * k, theme.Foreground, FontWeights.Bold);
        time.Margin = new Thickness(-2 * k, -12 * k, 0, -6 * k);
        var date = Text("", 17 * k, theme.Muted, FontWeights.SemiBold);
        void Tick()
        {
            var now = DateTime.Now;
            time.Text = now.ToString("HH:mm");
            date.Text = Capitalize(now.ToString("dddd d MMMM", French));
        }
        Tick();
        window.Every(TimeSpan.FromSeconds(2), Tick);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(time);
        stack.Children.Add(date);
        return Card(theme, 300 * k, 150 * k, stack, 26 * k);
    }

    // ---------- Photo ----------

    private static FrameworkElement Photo(WidgetWindow window, Theme theme, double k)
    {
        var size = 240 * k;
        var image = ImageService.Load(window.Config.Image, (int)(size * 2));
        if (image is null)
        {
            window.Clicked = () => ChoosePhoto(window);
            return Card(theme, size, size, Dashed(theme, k, Plus(theme, k, "Ajouter une photo")), 14 * k);
        }
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(26), Margin = new Thickness(18),
            Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
            BorderBrush = window.Config.Theme == "Nuit" ? B("#40FFFFFF") : theme.Background, BorderThickness = new Thickness(window.Config.Theme == "Nuit" ? 1 : 5),
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = 0.35 }
        };
    }

    internal static void ChoosePhoto(WidgetWindow window)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choisis une photo",
            Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|Tous les fichiers|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dialog.ShowDialog() != true) return;
        window.Config.Image = dialog.FileName;
        ((App)Application.Current).Save();
        window.Rebuild();
    }

    // ---------- Raccourci ----------

    private static FrameworkElement Shortcut(WidgetWindow window, Theme theme, double k)
    {
        var size = 136 * k;
        var target = window.Config.Target;
        if (string.IsNullOrWhiteSpace(target) || !(File.Exists(target) || Directory.Exists(target)))
        {
            window.Clicked = () => ChooseTarget(window);
            var plus = Plus(theme, k * 0.8, "Ajouter une appli");
            return Card(theme, size, size, Dashed(theme, k * 0.7, plus), 10 * k);
        }
        window.Clicked = () => Open(target);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
        var icon = ImageService.ShellIcon(target, 128);
        stack.Children.Add(icon is not null
            ? new Image { Source = icon, Width = 60 * k, Height = 60 * k }
            : Icon("", 44 * k, theme.Foreground));
        var name = Text(Path.GetFileNameWithoutExtension(target), 13 * k, theme.Foreground, FontWeights.SemiBold);
        name.Margin = new Thickness(0, 10 * k, 0, 0);
        name.MaxWidth = size - 24 * k;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(name);
        var card = Card(theme, size, size, stack, 10 * k);
        card.ToolTip = target;
        return card;
    }

    internal static void ChooseTarget(WidgetWindow window)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choisis une appli, un jeu ou un fichier",
            Filter = "Applis et raccourcis|*.exe;*.lnk;*.url;*.bat|Tous les fichiers|*.*",
            DereferenceLinks = false,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
        };
        if (dialog.ShowDialog() != true) return;
        window.Config.Target = dialog.FileName;
        ((App)Application.Current).Save();
        window.Rebuild();
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Impossible d’ouvrir " + Path.GetFileName(target) + ".\n\n" + ex.Message, "AllAppli"); }
    }

    // ---------- Notes ----------

    private static FrameworkElement Notes(WidgetWindow window, Theme theme, double k)
    {
        var dock = new DockPanel();
        var head = Text("Notes", 14 * k, theme.Muted, FontWeights.SemiBold);
        head.Margin = new Thickness(2, 0, 0, 6 * k);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        var box = new TextBox
        {
            Text = window.Config.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Foreground = theme.Foreground, CaretBrush = theme.Foreground, FontSize = 16 * k,
            FontFamily = Font, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0)
        };
        var hint = Text("Écris ce que tu veux…", 16 * k, theme.Muted, FontWeights.Normal);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(2, 0, 0, 0);
        hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) =>
        {
            window.Config.Text = box.Text;
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            window.SaveSoon();
        };
        var area = new Grid();
        area.Children.Add(box);
        area.Children.Add(hint);
        dock.Children.Add(area);
        return Card(theme, 280 * k, 240 * k, dock, 22 * k);
    }

    // ---------- Calendrier ----------

    private static FrameworkElement Calendar(WidgetWindow window, Theme theme, double k)
    {
        var today = DateTime.Today;
        var root = new StackPanel();
        var title = Text(Capitalize(today.ToString("MMMM yyyy", French)), 18 * k, theme.Foreground, FontWeights.Bold);
        title.Margin = new Thickness(4 * k, 0, 0, 10 * k);
        root.Children.Add(title);
        var grid = new UniformGrid { Columns = 7 };
        foreach (var day in new[] { "L", "M", "M", "J", "V", "S", "D" })
        {
            var head = Text(day, 12 * k, theme.Muted, FontWeights.Bold);
            head.HorizontalAlignment = HorizontalAlignment.Center;
            head.Margin = new Thickness(0, 0, 0, 6 * k);
            grid.Children.Add(head);
        }
        var first = new DateTime(today.Year, today.Month, 1);
        var offset = ((int)first.DayOfWeek + 6) % 7;
        for (var i = 0; i < offset; i++) grid.Children.Add(new Border());
        for (var day = 1; day <= DateTime.DaysInMonth(today.Year, today.Month); day++)
        {
            var isToday = day == today.Day;
            var number = Text(day.ToString(), 13 * k, isToday ? theme.OnAccent : theme.Foreground, isToday ? FontWeights.Bold : FontWeights.SemiBold);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(new Border
            {
                Width = 29 * k, Height = 29 * k, CornerRadius = new CornerRadius(14.5 * k),
                Background = isToday ? theme.Accent : Brushes.Transparent, Child = number, Margin = new Thickness(0, 1 * k, 0, 1 * k)
            });
        }
        root.Children.Add(grid);
        window.Every(TimeSpan.FromMinutes(1), () => { if (DateTime.Today != today) window.Rebuild(); });
        return Card(theme, 290 * k, 286 * k, root, 20 * k);
    }

    // ---------- Musique ----------

    private static FrameworkElement Music(WidgetWindow window, Theme theme, double k)
    {
        var placeholder = G("#FF6FA5", "#8B7CFF");
        var note = Icon("", 30 * k, Brushes.White);
        var cover = new Border { Width = 78 * k, Height = 78 * k, CornerRadius = new CornerRadius(18 * k), Background = placeholder, Child = note };
        var title = Text("Rien en lecture", 17 * k, theme.Foreground, FontWeights.Bold);
        var artist = Text("Lance une musique", 13 * k, theme.Muted, FontWeights.Normal);
        var play = Icon("", 18 * k, theme.OnAccent);
        var last = "";
        async void Refresh()
        {
            var now = await MediaService.GetAsync();
            if (now is null)
            {
                title.Text = "Rien en lecture";
                artist.Text = "Lance une musique";
                play.Text = "";
                if (last.Length > 0) { last = ""; cover.Background = placeholder; note.Visibility = Visibility.Visible; }
                return;
            }
            title.Text = now.Title;
            artist.Text = now.Artist;
            play.Text = now.Playing ? "" : "";
            if (now.Title == last) return;
            last = now.Title;
            var image = await MediaService.CoverAsync();
            cover.Background = image is not null ? new ImageBrush(image) { Stretch = Stretch.UniformToFill } : placeholder;
            note.Visibility = image is not null ? Visibility.Collapsed : Visibility.Visible;
        }
        async void Do(Func<Task> action) { await action(); await Task.Delay(350); Refresh(); }

        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8 * k, 0, 0) };
        controls.Children.Add(Tap(Icon("", 15 * k, theme.Foreground), 34 * k, Brushes.Transparent, () => Do(MediaService.PreviousAsync)));
        var playButton = Tap(play, 38 * k, theme.Accent, () => Do(MediaService.PlayPauseAsync));
        playButton.Margin = new Thickness(6 * k, 0, 6 * k, 0);
        controls.Children.Add(playButton);
        controls.Children.Add(Tap(Icon("", 15 * k, theme.Foreground), 34 * k, Brushes.Transparent, () => Do(MediaService.NextAsync)));

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16 * k, 0, 0, 0) };
        texts.Children.Add(title);
        texts.Children.Add(artist);
        texts.Children.Add(controls);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(cover);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        Refresh();
        window.Every(TimeSpan.FromSeconds(2), Refresh);
        return Card(theme, 380 * k, 126 * k, grid, 20 * k);
    }
}
