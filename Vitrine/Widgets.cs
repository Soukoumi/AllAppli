using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Vitrine.Models;
using Vitrine.Services;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Vitrine;

internal static partial class Widgets
{
    internal static readonly (string Type, string Name)[] Catalog =
    [
        ("photo", "Image"), ("clock", "Horloge"), ("music", "Musique"),
        ("calendar", "Calendrier"), ("notes", "Notes"), ("shortcut", "Raccourci"), ("group", "Groupe d’applis")
    ];

    internal static readonly string[] Themes = ["Nuit", "Clair", "Rose", "Océan", "Forêt", "Lilas", "Soleil", "Verre", "Sans fond"];
    internal static readonly (double Value, string Label)[] Opacities = [(1, "Opaque"), (0.85, "85 %"), (0.7, "70 %"), (0.5, "50 %"), (0.3, "30 %")];
    internal static readonly (string Key, string Label)[] Corners = [("Carré", "Carrés"), ("Rond", "Arrondis"), ("Bulle", "Très ronds")];
    internal static readonly (string Key, string Label)[] Fonts = [("Moderne", "Moderne"), ("Compacte", "Compacte"), ("Machine", "Machine à écrire"), ("Classique", "Classique"), ("Fun", "Fun")];
    internal static readonly string ImageFilter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|Tous les fichiers|*.*";
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff"];

    internal sealed record Theme(Brush Background, Brush Foreground, Brush Muted, Brush Border, Brush Accent, Brush OnAccent, bool LightText = true, bool Bare = false);
    private sealed record Look(Theme Theme, double K, double W, double H, double Radius, FontFamily Font, bool Shadow, double Opacity, ImageBrush? Image, WidgetConfig Config);

    private static readonly CultureInfo French = new("fr-FR");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static Look look = null!;

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush B(string hex)
    {
        var brush = new SolidColorBrush(C(hex));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush G(Color from, Color to)
    {
        var brush = new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush G(string from, string to) => G(C(from), C(to));

    internal static Theme ThemeOf(WidgetConfig config) => config.Theme switch
    {
        "Clair" => new(B("#F0FFFFFF"), B("#17131F"), B("#8517131F"), B("#FFFFFFFF"), G("#FF5F9E", "#FF9F5F"), Brushes.White, LightText: false),
        "Rose" => new(G("#F5FF5F9E", "#F5FFA25F"), Brushes.White, B("#DDFFFFFF"), B("#55FFFFFF"), B("#FFFFFF"), B("#FF5F9E")),
        "Océan" => new(G("#F52F6FE0", "#F527C2C0"), Brushes.White, B("#DDFFFFFF"), B("#55FFFFFF"), B("#FFFFFF"), B("#2F6FE0")),
        "Forêt" => new(G("#F51E7B5A", "#F55BBF7A"), Brushes.White, B("#DDFFFFFF"), B("#55FFFFFF"), B("#FFFFFF"), B("#1E7B5A")),
        "Lilas" => new(G("#F57C5CFF", "#F5C77DFF"), Brushes.White, B("#DDFFFFFF"), B("#55FFFFFF"), B("#FFFFFF"), B("#7C5CFF")),
        "Soleil" => new(G("#F5FFB347", "#F5FFDF6B"), B("#2A1A00"), B("#992A1A00"), B("#66FFFFFF"), B("#2A1A00"), B("#FFD86B"), LightText: false),
        "Verre" => new(B("#40FFFFFF"), Brushes.White, B("#E0FFFFFF"), B("#80FFFFFF"), B("#FFFFFF"), B("#17131F")),
        "Sans fond" => new(Brushes.Transparent, Brushes.White, B("#E6FFFFFF"), Brushes.Transparent, B("#FFFFFF"), B("#17131F"), Bare: true),
        "Perso" => Custom(config.CustomColor),
        _ => new(G("#EE1C1A2B", "#EE2B2542"), Brushes.White, B("#A8FFFFFF"), B("#30FFFFFF"), G("#FFC76B", "#FF7DA8"), B("#17131F"))
    };

    private static bool IsLight(Color color) => (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255 > 0.62;

    private static Theme Custom(string hex)
    {
        Color color;
        try { color = C(hex); } catch { color = C("#7C5CFF"); }
        var light = Color.FromRgb((byte)(color.R + (255 - color.R) * 0.35), (byte)(color.G + (255 - color.G) * 0.35), (byte)(color.B + (255 - color.B) * 0.35));
        var dark = IsLight(color);
        var text = dark ? B("#17131F") : (Brush)Brushes.White;
        return new(G(Color.FromArgb(0xF5, color.R, color.G, color.B), Color.FromArgb(0xF5, light.R, light.G, light.B)), text,
            dark ? B("#8517131F") : B("#DDFFFFFF"), B("#55FFFFFF"), text, new SolidColorBrush(color), LightText: !dark);
    }

    internal static double Scale(string size) => size switch
    {
        "XS" => 0.5, "S" => 0.8, "L" => 1.3, "XL" => 1.6, "M" => 1.0,
        // Taille libre, choisie en tirant un coin ou avec Ctrl + molette.
        _ => double.TryParse(size, CultureInfo.InvariantCulture, out var free) ? Math.Clamp(free, MinScale, MaxScale) : 1.0
    };
    internal const double MinScale = 0.4, MaxScale = 3;

    // Combien de fois plus large (« wide ») ou plus haut (« high ») que sa forme normale.
    internal const double MinStretch = 0.5, MaxStretch = 6;
    internal static double Stretched(WidgetConfig config, string side) => Math.Clamp(config.Number(side, 1), MinStretch, MaxStretch);

    // Un logo tout seul n'a rien à étirer.
    internal static bool CanStretch(WidgetConfig config) => config.Type != "shortcut" || config.Get("style", "Logo") != "Logo" || !DesktopIcons.Exists(config.Target);

    // La partie du widget qui s'étire, sans le nom d'un groupe ni le bord d'un polaroid.
    internal static Size Part(WidgetConfig config, Size card)
    {
        var (w, h) = (Scale(config.Size) * Stretched(config, "wide"), Scale(config.Size) * Stretched(config, "high"));
        return config.Type switch
        {
            "group" => new(150 * w, 150 * h),
            "photo" => new(ShapeOf(config).Width * w, ShapeOf(config).Height * h),
            _ => card
        };
    }

    private static Size ShapeOf(WidgetConfig config) => config.Get("shape", "Carré") switch
    {
        "Portrait" => new(200, 270), "Paysage" => new(310, 210), _ => new(240, 240)
    };

    private static FontFamily FontOf(string key) => key switch
    {
        "Compacte" => new("Bahnschrift"),
        "Machine" => new("Consolas"),
        "Classique" => new("Georgia"),
        "Fun" => new("Comic Sans MS"),
        _ => new("Segoe UI Variable Display, Segoe UI")
    };

    internal static FrameworkElement Build(WidgetWindow window)
    {
        SetLook(window);
        window.Clicked = window.DoubleClicked = null;
        return (window.Config.Type, StyleOf(window.Config)) switch
        {
            ("clock", "Aiguilles") => Hands(window),
            ("clock", "Volets") => Flaps(window),
            ("clock", "Pile") => Stacked(window),
            ("calendar", "Jour") => Today(window),
            ("calendar", "Semaine") => Week(window),
            ("notes", "Liste") => CheckList(window),
            ("shortcut", "Etiquette") when DesktopIcons.Exists(window.Config.Target) => Tag(window),
            ("group", "Barre") when Here(window.Config).Count > 0 => Bar(window),
            _ => Usual(window)
        };
    }

    private static FrameworkElement Usual(WidgetWindow window)
    {
        return window.Config.Type switch
        {
            "clock" => Clock(window),
            "music" => Music(window),
            "calendar" => Calendar(window),
            "notes" => Notes(window),
            "shortcut" => Shortcut(window),
            "group" => Group(window),
            _ => Photo(window)
        };
    }

    private static void SetLook(WidgetWindow window)
    {
        var config = window.Config;
        var k = Scale(config.Size);
        var radius = config.Corner switch { "Carré" => 8.0, "Bulle" => 999.0, _ => k < 0.8 ? 17.0 : 26.0 };
        var background = config.Type == "photo" ? null : Picture(config.Background, (int)(500 * k), Stretch.UniformToFill);
        var theme = ThemeOf(config);
        if (config.Get("accent", "") is { Length: > 0 } accent)
            try { theme = theme with { Accent = B(accent), OnAccent = IsLight(C(accent)) ? B("#17131F") : Brushes.White }; } catch (FormatException) { }
        // Étiré d'un seul côté, le widget gagne de la place mais ses textes gardent leur taille ; trop étroit, ils rapetissent pour tenir.
        var (wide, high) = (Stretched(config, "wide"), Stretched(config, "high"));
        look = new Look(theme, k * Math.Min(wide, high), k * wide, k * high, radius, FontOf(config.Font), config.Shadow, config.Opacity, background, config);
    }

    // ---------- Briques ----------

    // Une image ou un GIF animé, prêt à remplir un widget.
    private static ImageBrush? Picture(string? path, int size, Stretch stretch)
    {
        var image = ImageService.Load(path, size);
        if (image is null) return null;
        var brush = new ImageBrush(image) { Stretch = stretch };
        if (string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase) && GifService.Animation(path!, size) is { } animation)
            brush.BeginAnimation(ImageBrush.ImageSourceProperty, animation);
        return brush;
    }

    // Le morceau d'image choisi dans « Recadrer » : zoom et position, sans jamais déformer.
    private static void Crop(ImageBrush brush, WidgetConfig config, double width, double height)
    {
        if (brush.Stretch == Stretch.Uniform || brush.ImageSource is not BitmapSource image || !(width > 0) || !(height > 0)) return;
        var frame = width / height;
        var ratio = (double)image.PixelWidth / image.PixelHeight;
        var zoom = Math.Max(1, config.Number("zoom", 100) / 100);
        var w = (ratio > frame ? frame / ratio : 1) / zoom;
        var h = (ratio > frame ? 1 : ratio / frame) / zoom;
        brush.Viewbox = new Rect((1 - w) * config.Number("panx", 50) / 100, (1 - h) * config.Number("pany", 50) / 100, w, h);
        brush.Stretch = Stretch.Fill;
    }

    private static DropShadowEffect Shadow() => new() { BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = 0.35 };

    // Le fond d'un widget et son ombre, sans ce qu'il contient : l'ombre n'est pas recalculée quand un chiffre change.
    private static Border Plate(double width, double height)
    {
        var theme = look.Theme;
        var bare = theme.Bare && look.Image is null;
        var radius = Math.Min(look.Radius, Math.Min(width, height) / 2);
        Brush background;
        if (look.Image is not null)
        {
            Crop(look.Image, look.Config, width, height);
            background = look.Image;
        }
        else background = theme.Background.CloneCurrentValue();
        background.Opacity = look.Opacity;
        var inner = new Grid();
        if (look.Image is not null)
            inner.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(Math.Max(0, radius - 1)),
                Background = theme.LightText ? B("#70000000") : B("#A6FFFFFF"), Opacity = look.Opacity
            });
        return new Border
        {
            CornerRadius = new CornerRadius(radius), Background = background,
            BorderBrush = bare ? null : theme.Border, BorderThickness = new Thickness(bare ? 0 : 1), Child = inner,
            Effect = look.Shadow && !bare ? Shadow() : null
        };
    }

    private static Grid Card(double width, double height, UIElement child, double padding)
    {
        var content = new Border { Padding = new Thickness(padding + 1), Child = child };
        if (look.Theme.Bare && look.Image is null) content.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Direction = 270, Opacity = 0.85 };
        return new Grid { Width = width, Height = height, Margin = new Thickness(18), Children = { Plate(width, height), content } };
    }

    private static TextBlock Text(string text, double size, Brush color, FontWeight weight) => new()
    {
        Text = text, FontSize = size, Foreground = color, FontWeight = weight, FontFamily = look.Font, TextTrimming = TextTrimming.CharacterEllipsis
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

    private static StackPanel Plus(double k, string label)
    {
        var theme = look.Theme;
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new Border
        {
            Width = 54 * k, Height = 54 * k, CornerRadius = new CornerRadius(27 * k), Background = theme.Accent,
            Child = Icon("", 22 * k, theme.OnAccent), HorizontalAlignment = HorizontalAlignment.Center
        });
        if (label.Length == 0) return stack;
        var text = Text(label, 14 * k, theme.Foreground, FontWeights.SemiBold);
        text.Margin = new Thickness(0, 10 * k, 0, 0);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(text);
        return stack;
    }

    private static Grid Dashed(double k, UIElement inside)
    {
        var grid = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        grid.Children.Add(new Rectangle
        {
            RadiusX = Math.Min(18 * k, look.Radius), RadiusY = Math.Min(18 * k, look.Radius), Stroke = look.Theme.Muted,
            StrokeThickness = 2, StrokeDashArray = [4, 3], Opacity = 0.7
        });
        grid.Children.Add(inside);
        return grid;
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], French) + text[1..];

    private static void Save() => ((App)Application.Current).Save();

    // ---------- Horloge ----------

    private static FrameworkElement Clock(WidgetWindow window)
    {
        var config = window.Config;
        var theme = look.Theme;
        var k = look.K;
        var twelve = config.Get("format", "24") == "12";
        var seconds = config.Get("seconds", "non") == "oui";
        var showDate = config.Get("date", "oui") == "oui";
        var align = config.Get("align", "Gauche") switch { "Centre" => HorizontalAlignment.Center, "Droite" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        var thin = config.Get("weight", "Gras") == "Fins";
        var time = Text("", 72 * k, theme.Foreground, thin ? FontWeights.Light : FontWeights.Bold);
        // Sans ça, Georgia dessine des chiffres à l'ancienne, les uns plus hauts ou plus bas que les autres.
        Typography.SetNumeralStyle(time, FontNumeralStyle.Lining);
        Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
        time.Margin = new Thickness(-2 * k, -12 * k, 0, showDate ? -6 * k : -8 * k);
        time.HorizontalAlignment = align;
        var date = Text("", 17 * k, theme.Muted, FontWeights.SemiBold);
        date.HorizontalAlignment = align;
        Typography.SetNumeralStyle(date, FontNumeralStyle.Lining);
        void Tick()
        {
            var now = DateTime.Now;
            time.Text = twelve
                ? now.ToString(seconds ? "h:mm:ss tt" : "h:mm tt", CultureInfo.InvariantCulture)
                : now.ToString(seconds ? "HH:mm:ss" : "HH:mm");
            date.Text = Capitalize(now.ToString("dddd d MMMM", French));
        }
        Tick();
        window.Every(TimeSpan.FromSeconds(seconds ? 1 : 2), Tick);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(time);
        if (showDate) stack.Children.Add(date);
        var width = (twelve ? 70 : 0) + (seconds ? 110 : 0) + 300;
        return Card(width * look.W, (showDate ? 150 : 124) * look.H, stack, 26 * k);
    }

    // ---------- Photo ----------

    private static List<string> FolderImages(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    private static FrameworkElement Photo(WidgetWindow window)
    {
        var config = window.Config;
        var theme = look.Theme;
        var k = look.K;
        var (width, height) = (ShapeOf(config).Width * look.W, ShapeOf(config).Height * look.H);
        var round = config.Get("shape", "Carré") == "Rond";
        var path = config.Image;
        var images = FolderImages(config.Get("folder", ""));
        if (images.Count > 0)
        {
            int.TryParse(config.Get("index", "0"), out var index);
            index = Math.Abs(index) % images.Count;
            path = images[index];
            void Next()
            {
                config.Set("index", ((index + 1) % images.Count).ToString());
                Save();
                window.Rebuild();
            }
            window.Clicked = Next;
            int.TryParse(config.Get("interval", "5"), out var minutes);
            window.Every(TimeSpan.FromMinutes(Math.Max(1, minutes)), Next);
        }
        var brush = Picture(path, (int)(Math.Max(width, height) * 1.5), config.Get("fit", "Remplir") == "Entière" ? Stretch.Uniform : Stretch.UniformToFill);
        if (brush is not null) Crop(brush, config, width, height);
        if (brush is null)
        {
            window.Clicked = () => ChoosePhoto(window);
            if (round) look = look with { Radius = 999 };
            return Card(width, height, Dashed(k, Plus(k, "Ajouter une image")), 14 * k);
        }
        var radius = round ? Math.Min(width, height) / 2 : Math.Min(look.Radius, Math.Min(width, height) / 2);
        var picture = new Border { CornerRadius = new CornerRadius(radius), Background = brush };
        FrameworkElement result;
        switch (config.Get("frame", "Fin"))
        {
            case "Polaroid":
                var caption = Text(config.Get("caption", ""), 15 * k, B("#2A2433"), FontWeights.SemiBold);
                caption.FontFamily = new FontFamily("Segoe Print, Comic Sans MS");
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.VerticalAlignment = VerticalAlignment.Center;
                picture.CornerRadius = new CornerRadius(round ? radius : 3 * k);
                picture.Width = width;
                picture.Height = height;
                var polaroid = new DockPanel();
                DockPanel.SetDock(picture, Dock.Top);
                polaroid.Children.Add(picture);
                polaroid.Children.Add(new Border { Height = 44 * k, Child = caption });
                result = new Border
                {
                    Background = B("#FFFDF8"), Padding = new Thickness(12 * k, 12 * k, 12 * k, 0), CornerRadius = new CornerRadius(6 * k), Child = polaroid,
                    RenderTransform = new RotateTransform(double.TryParse(config.Get("tilt", "0"), out var tilt) ? tilt : 0), RenderTransformOrigin = new Point(0.5, 0.5)
                };
                break;
            case "Tableau":
                picture.CornerRadius = new CornerRadius(round ? radius : 0);
                picture.Width = width;
                picture.Height = height;
                result = new Border
                {
                    Background = B("#FAF7F0"), BorderBrush = config.Theme == "Nuit" ? B("#2B2320") : theme.Background, BorderThickness = new Thickness(11 * k),
                    Padding = new Thickness(20 * k), CornerRadius = new CornerRadius(round ? 999 : 0), Child = picture
                };
                break;
            case "Aucun":
                picture.Width = width;
                picture.Height = height;
                result = picture;
                break;
            default:
                picture.Width = width;
                picture.Height = height;
                picture.BorderBrush = config.Theme is "Nuit" or "Sans fond" ? B("#40FFFFFF") : theme.Background;
                picture.BorderThickness = new Thickness(config.Theme is "Nuit" or "Sans fond" ? 1 : 5);
                result = picture;
                break;
        }
        result.Margin = new Thickness(18);
        result.Opacity = look.Opacity;
        if (look.Shadow) result.Effect = Shadow();
        return result;
    }

    internal static void ChoosePhoto(WidgetWindow window)
    {
        var dialog = new OpenFileDialog { Title = "Choisis une image ou un GIF", Filter = ImageFilter, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dialog.ShowDialog() != true) return;
        window.Config.Image = dialog.FileName;
        window.Config.Set("folder", null);
        Save();
        window.Rebuild();
    }

    internal static void ChooseSlideshow(WidgetWindow window)
    {
        var dialog = new OpenFolderDialog { Title = "Choisis un dossier d’images", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dialog.ShowDialog() != true) return;
        if (FolderImages(dialog.FolderName).Count == 0)
        {
            MessageBox.Show("Il n’y a pas d’image dans ce dossier.", "Diaporama");
            return;
        }
        window.Config.Set("folder", dialog.FolderName);
        window.Config.Set("index", "0");
        Save();
        window.Rebuild();
    }

    internal static void ChooseBackground(WidgetWindow window)
    {
        var dialog = new OpenFileDialog { Title = "Choisis une image de fond", Filter = ImageFilter, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dialog.ShowDialog() != true) return;
        window.Config.Background = dialog.FileName;
        Save();
        window.Rebuild();
    }

    // ---------- Raccourci ----------

    private static FrameworkElement Shortcut(WidgetWindow window)
    {
        var config = window.Config;
        var theme = look.Theme;
        var k = look.K;
        var size = 136 * k;
        var target = config.Target;
        var logoOnly = config.Get("style", "Logo") == "Logo";
        // Son raccourci est parti du bureau : il réapparaîtra avec lui.
        if (target is not null && DesktopIcons.Gone(target)) return new Grid();
        if (!DesktopIcons.Exists(target))
        {
            window.Clicked = () => ChooseTarget(window);
            return Card(136 * look.W, 136 * look.H, Dashed(k * 0.7, Plus(k * 0.8, "Ajouter une appli")), 10 * k);
        }
        window.DoubleClicked = () => Open(target!);
        var name = config.Get("name", "");
        if (name.Length == 0) name = NameOf(target!);
        var icon = ImageService.ShellIcon(target!, (logoOnly ? 96 : 60) * k * Dpi);
        FrameworkElement logo = icon is not null
            ? new Image { Source = icon, Width = (logoOnly ? 96 : 60) * k, Height = (logoOnly ? 96 : 60) * k }
            : Icon("", (logoOnly ? 70 : 44) * k, theme.Foreground);
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        stack.Children.Add(logo);
        if (config.Get("showname", logoOnly ? "non" : "oui") == "oui")
        {
            var label = Text(name, 13 * k, theme.Foreground, FontWeights.SemiBold);
            label.Margin = new Thickness(0, 8 * k, 0, 0);
            label.MaxWidth = size;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            if (logoOnly) label.Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Direction = 270, Opacity = 0.9 };
            stack.Children.Add(label);
        }
        if (logoOnly)
        {
            stack.Margin = new Thickness(18);
            stack.Opacity = look.Opacity;
            stack.ToolTip = name;
            if (look.Shadow) logo.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.4 };
            return stack;
        }
        var card = Card(136 * look.W, 136 * look.H, stack, 10 * k);
        card.ToolTip = name;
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
        Save();
        window.Rebuild();
    }

    // ---------- Groupe d'applis (comme un dossier sur téléphone) ----------

    internal static string NameOf(string target) => DesktopIcons.NameOf(target);

    private static double Dpi => Application.Current.Windows.Count > 0 ? VisualTreeHelper.GetDpi(Application.Current.Windows[0]).DpiScaleX : 1;

    private static FrameworkElement Logo(string target, double size)
    {
        var icon = DesktopIcons.Exists(target) ? ImageService.ShellIcon(target, size * Dpi) : null;
        FrameworkElement logo = icon is not null
            ? new Image { Source = icon, Width = size, Height = size }
            : Icon("\uE8A5", size * 0.75, look.Theme.Foreground);
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        return logo;
    }

    // Les applis du groupe encore sur le bureau.
    private static List<string> Here(Models.WidgetConfig config) => [.. config.Targets.Where(t => !DesktopIcons.Gone(t))];

    private static FrameworkElement Group(WidgetWindow window)
    {
        var config = window.Config;
        var theme = look.Theme;
        var k = look.K;
        var (width, height) = (150 * look.W, 150 * look.H);
        var apps = Here(config);
        if (apps.Count == 0)
        {
            window.Clicked = () => AddToGroup(window);
            return Card(width, height, Dashed(k * 0.7, Plus(k * 0.8, "Ajouter des applis")), 10 * k);
        }
        // Les icônes prennent toute la place : le rangement qui les montre le plus grand possible.
        var (inW, inH, cell) = (width - 28 * k, height - 28 * k, 122 * k / (apps.Count <= 4 ? 2 : 3));
        for (var n = 1; n <= apps.Count; n++) cell = Math.Max(cell, Math.Min(inW / n, inH / Math.Ceiling(apps.Count / (double)n)));
        if (look.W == look.H) cell = 122 * k / (apps.Count <= 4 ? 2 : 3);
        var (columns, rows) = ((int)(inW / cell + 0.01), (int)(inH / cell + 0.01));
        var grid = new UniformGrid { Columns = columns, Rows = rows, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var target in apps.Take(columns * rows))
        {
            var logo = Logo(target, cell * 0.72);
            logo.Margin = new Thickness(cell * 0.14);
            grid.Children.Add(logo);
        }
        window.Clicked = () => OpenGroup(window);
        DropPanel(window);
        if (window.IsMouseOver) PreparePanel(window);
        var card = Card(width, height, grid, 12 * k);
        card.Cursor = Cursors.Hand;
        var stack = new StackPanel();
        stack.Children.Add(card);
        var name = Text(config.Get("name", "Groupe"), Math.Max(12, 14 * k), Brushes.White, k < 0.8 ? FontWeights.Normal : FontWeights.SemiBold);
        name.MaxWidth = width + 24;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, k < 0.8 ? -14 : -10 * k, 0, 10);
        name.Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Direction = 270, Opacity = 0.9 };
        stack.Children.Add(name);
        return stack;
    }

    // Ouvre le groupe en grand, par-dessus tout. Un clic ailleurs le referme.
    internal static void OpenGroup(WidgetWindow window)
    {
        if (Here(window.Config).Count == 0) return;
        window.Panel ??= BuildPanel(window);
        window.Panel.Open(new Rect(new Point(window.Left + 18, window.Top + 18), Part(window.Config, default)));
    }

    // Le panneau ne montre plus la bonne chose, ou ne sert plus. Ouvert, on attend qu'il se ferme.
    internal static void DropPanel(WidgetWindow window)
    {
        if (window.Panel is { IsOpen: true } open)
        {
            open.Stale = true;
            return;
        }
        window.Panel?.Dispose();
        window.Panel = null;
    }

    // Fabrique le panneau d'avance quand la souris arrive sur le groupe : au clic, il est déjà là.
    internal static void PreparePanel(WidgetWindow window)
    {
        window.Dispatcher.InvokeAsync(() =>
        {
            if (window.Panel is null && window.IsVisible && window.IsMouseOver && !Application.Current.Windows.OfType<WidgetWindow>().Any(w => w.IsDragging) && Here(window.Config).Count > 0) window.Panel = BuildPanel(window);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static GroupPanel BuildPanel(WidgetWindow window)
    {
        var config = window.Config;
        SetLook(window);
        var theme = look.Theme;
        // Toujours la même taille, compacte, même si le groupe est grand sur le bureau.
        const double k = 0.74;
        // Les thèmes transparents seraient illisibles en grand : on prend un fond sombre presque plein.
        var solid = look.Image is null && (theme.Bare || config.Theme == "Verre");
        var ink = solid ? Brushes.White : theme.Foreground;
        var hover = look.Image is not null || solid || theme.LightText ? B("#2EFFFFFF") : B("#1A000000");
        var here = Here(config);
        var count = here.Count;
        var panel = new UniformGrid { Columns = count <= 4 ? Math.Max(1, Math.Min(count, 2)) : count <= 9 ? 3 : count <= 16 ? 4 : 5, HorizontalAlignment = HorizontalAlignment.Center };
        var popup = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            Topmost = true, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Title = "Vitrine"
        };
        GroupPanel big = null!;
        foreach (var target in here)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var logo = Logo(target, 72 * k);
            logo.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(logo);
            var label = Text(NameOf(target), 12, ink, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(6 * k, 10 * k, 6 * k, 0);
            stack.Children.Add(label);
            var item = new Border
            {
                Width = 124 * k, Height = 128 * k, Margin = new Thickness(4 * k), CornerRadius = new CornerRadius(18 * k),
                Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = NameOf(target), Child = stack
            };
            item.MouseEnter += (_, _) => item.Background = hover;
            item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
            var app = target;
            // Clic : ouvre l'appli. Glisser dans le panneau : la range ailleurs. Glisser dehors : la sort du groupe.
            Point? start = null;
            var moving = false;
            item.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(popup); item.CaptureMouse(); e.Handled = true; };
            item.MouseMove += (_, e) =>
            {
                if (start is null || e.LeftButton != MouseButtonState.Pressed) return;
                var cursor = e.GetPosition(popup);
                if (!moving && (cursor - start.Value).Length < 10) return;
                moving = true;
                item.Opacity = 0.55;
                if (new Rect(18, 18, popup.ActualWidth - 36, popup.ActualHeight - 36).Contains(cursor))
                {
                    MoveInside(panel, item, e.GetPosition(panel), config.Targets);
                    return;
                }
                start = null;
                item.ReleaseMouseCapture();
                var screen = popup.PointToScreen(cursor);
                var dip = PresentationSource.FromVisual(popup)?.CompositionTarget?.TransformFromDevice.Transform(screen) ?? screen;
                big.CloseNow();
                ((App)Application.Current).DragOutOfGroup(window, app, dip);
            };
            item.MouseLeftButtonUp += (_, e) =>
            {
                if (start is null) return;
                start = null;
                item.ReleaseMouseCapture();
                item.Opacity = 1;
                e.Handled = true;
                if (moving)
                {
                    moving = false;
                    Save();
                    window.Rebuild();
                    return;
                }
                big.Close();
                Open(app);
            };
            panel.Children.Add(item);
        }
        var root = new StackPanel();
        var title = Text(config.Get("name", "Groupe"), 26 * k, ink, FontWeights.Bold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.MaxWidth = 340;
        title.Margin = new Thickness(0, 0, 0, 16 * k);
        root.Children.Add(title);
        root.Children.Add(new ScrollViewer
        {
            Content = panel, MaxHeight = SystemParameters.WorkArea.Height * 0.65, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false
        });
        var card = Plate(0, 0);
        card.Margin = new Thickness(18);
        card.CornerRadius = new CornerRadius(Math.Min(look.Radius, 30));
        if (solid)
        {
            card.Background = B("#F01E1C2C");
            card.BorderBrush = B("#33FFFFFF");
            card.BorderThickness = new Thickness(1);
        }
        if (card.Background is { IsFrozen: false } background) background.Opacity = 1;
        var content = new Border { Margin = new Thickness(18), Padding = new Thickness(26 * k), MinWidth = 210, Background = Brushes.Transparent, Child = root };
        var layers = new Grid();
        // L'ombre fait partie de l'image gardée : sinon elle serait recalculée à chaque image de l'animation.
        var back = new Grid();
        back.Children.Add(card);
        layers.Children.Add(back);
        layers.Children.Add(content);
        popup.Content = layers;
        big = new GroupPanel(window, popup, back, content, Dpi);
        return big;
    }

    // Met l'appli traînée à la place de celle qui est sous la souris ; les autres se décalent.
    internal static void MoveInside(Panel panel, UIElement item, Point cursor, List<string> targets)
    {
        var from = panel.Children.IndexOf(item);
        var to = -1;
        for (var i = 0; i < panel.Children.Count && to < 0; i++)
            if (new Rect(panel.Children[i].TranslatePoint(new Point(), panel), panel.Children[i].RenderSize).Contains(cursor)) to = i;
        if (to < 0 || to == from) return;
        var captured = item.IsMouseCaptured;
        panel.Children.RemoveAt(from);
        panel.Children.Insert(to, item);
        // Le panneau ne montre pas celles qui ont quitté le bureau : on se repère à la voisine, pas au numéro.
        var here = targets.Where(t => !DesktopIcons.Gone(t)).ToList();
        var (target, next) = (here[from], here[to]);
        targets.Remove(target);
        targets.Insert(targets.IndexOf(next) + (to > from ? 1 : 0), target);
        panel.UpdateLayout();
        if (captured) item.CaptureMouse();
    }

    internal static void AddToGroup(WidgetWindow window)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Ajoute une appli au groupe", Filter = "Applis et raccourcis|*.exe;*.lnk;*.url;*.bat|Tous les fichiers|*.*",
            DereferenceLinks = false, Multiselect = true, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
        };
        if (dialog.ShowDialog() != true) return;
        window.Config.Targets.AddRange(dialog.FileNames.Where(f => !window.Config.Targets.Contains(f)));
        Save();
        window.Rebuild();
    }

    internal static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Impossible d’ouvrir " + NameOf(target) + ".\n\n" + ex.Message, "Vitrine"); }
    }

    // ---------- Notes ----------

    private static FrameworkElement Notes(WidgetWindow window)
    {
        var config = window.Config;
        var theme = look.Theme;
        var k = Scale(config.Size); // Plus de place, c'est plus de lignes : le texte garde sa taille.
        var fontSize = config.Get("textsize", "Normal") switch { "Petit" => 13.0, "Grand" => 20.0, _ => 16.0 } * k;
        var dock = new DockPanel();
        var head = Text(config.Get("title", "Notes"), 14 * k, theme.Muted, FontWeights.SemiBold);
        head.Margin = new Thickness(2, 0, 0, 6 * k);
        DockPanel.SetDock(head, Dock.Top);
        var sticky = StyleOf(config) == "Postit";
        if (!sticky) dock.Children.Add(head);
        var box = new TextBox
        {
            Text = config.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Foreground = theme.Foreground, CaretBrush = theme.Foreground, FontSize = fontSize,
            FontFamily = look.Font, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0)
        };
        var hint = Text("Écris ce que tu veux…", fontSize, theme.Muted, FontWeights.Normal);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(2, 0, 0, 0);
        hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) =>
        {
            config.Text = box.Text;
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            window.SaveSoon();
        };
        var area = new Grid();
        area.Children.Add(box);
        area.Children.Add(hint);
        dock.Children.Add(area);
        if (!sticky) return Card(280 * look.W, 240 * look.H, dock, 22 * k);
        // Un carré de papier, tenu par un bout de scotch.
        var paper = Card(230 * look.W, 230 * look.H, dock, 26 * k);
        paper.Children.Add(new Border
        {
            Width = 78 * k, Height = 22 * k, Margin = new Thickness(0, -10 * k, 0, 0), Background = B("#A8F5F1E4"), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top
        });
        return paper;
    }

    // ---------- Calendrier ----------

    private static FrameworkElement Calendar(WidgetWindow window)
    {
        var theme = look.Theme;
        var k = look.K;
        var sunday = window.Config.Get("weekstart", "Lundi") == "Dimanche";
        var today = DateTime.Today;
        // Étiré en hauteur, les semaines s'écartent pour remplir.
        Panel root = look.H > look.K * 1.01 ? new DockPanel() : new StackPanel();
        var title = Text(Capitalize(today.ToString("MMMM yyyy", French)), 18 * k, theme.Foreground, FontWeights.Bold);
        title.Margin = new Thickness(4 * k, 0, 0, 10 * k);
        DockPanel.SetDock(title, Dock.Top);
        root.Children.Add(title);
        var grid = new UniformGrid { Columns = 7 };
        var heads = sunday ? new[] { "D", "L", "M", "M", "J", "V", "S" } : ["L", "M", "M", "J", "V", "S", "D"];
        foreach (var day in heads)
        {
            var head = Text(day, 12 * k, theme.Muted, FontWeights.Bold);
            head.HorizontalAlignment = HorizontalAlignment.Center;
            head.Margin = new Thickness(0, 0, 0, 6 * k);
            grid.Children.Add(head);
        }
        var first = new DateTime(today.Year, today.Month, 1);
        var offset = sunday ? (int)first.DayOfWeek : ((int)first.DayOfWeek + 6) % 7;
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
        return Card(290 * look.W, 286 * look.H, root, 20 * k);
    }

    // ---------- Musique ----------

    private static string Minutes(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    // Le temps se met à droite, sur la même ligne : le widget garde sa taille.
    private static Grid Beside(FrameworkElement main, TextBlock time)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(time, 1);
        row.Children.Add(main);
        row.Children.Add(time);
        return row;
    }

    // La ligne d'avancement, tout en bas du widget.
    private static Grid Progress(Theme theme, double k, ColumnDefinition done, ColumnDefinition rest)
    {
        var track = new Grid { Height = 3 * k, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -11 * k), Visibility = Visibility.Collapsed };
        track.ColumnDefinitions.Add(done);
        track.ColumnDefinitions.Add(rest);
        var back = new Border { Background = theme.Muted, Opacity = 0.3, CornerRadius = new CornerRadius(1.5 * k) };
        Grid.SetColumnSpan(back, 2);
        track.Children.Add(back);
        track.Children.Add(new Border { Background = theme.Accent, CornerRadius = new CornerRadius(1.5 * k) });
        return track;
    }

    // Ce qu'on a entendu en dernier, et sa pochette.
    private static NowPlaying? heard;
    private static (int Edition, BitmapImage? Image) sleeve = (-1, null);

    private static FrameworkElement Music(WidgetWindow window)
    {
        var config = window.Config;
        var theme = look.Theme;
        var showCover = config.Get("cover", "oui") == "oui";
        var showControls = config.Get("controls", "oui") == "oui";
        var style = StyleOf(config);
        var card = style == "Carte";
        var (width, height) = style switch
        {
            "Disque" => (250 * look.W, 364 * look.H),
            "Cassette" => (310 * look.W, 206 * look.H),
            "Mini" => (300 * look.W, 64 * look.H),
            _ => ((showCover ? 380 : 300) * look.W, (showControls ? 126 : 96) * look.H)
        };
        if (!card) showCover = style != "Cassette";
        // Plus haut que large : la pochette passe au-dessus du titre.
        var tall = card && showCover && height > width * 0.95;
        var k = tall ? Math.Min(width / 250, height / 260) : look.K;
        var placeholder = G("#FF6FA5", "#8B7CFF");
        var note = Icon("", 30 * k, Brushes.White);
        // La pochette grandit avec la hauteur, sans manger la place du titre.
        var side = tall ? Math.Min(width - 40 * k, height - (showControls ? 164 : 120) * k) : Math.Max((showControls ? 78 : 54) * k, Math.Min(height - 48 * k, width - 40 * k - 226 * k));
        if (style == "Disque") side = 92 * k;
        if (style == "Mini") side = 42 * k;
        var cover = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(card ? Math.Min(18 * k, look.Radius) : side / 2), Background = placeholder, Child = note };
        if (style == "Mini") note.FontSize = 18 * k;
        var title = Text("Rien en lecture", 17 * k, theme.Foreground, FontWeights.Bold);
        var artist = Text("Lance une musique", 13 * k, theme.Muted, FontWeights.Normal);
        var play = Icon("", 18 * k, theme.OnAccent);
        var showTime = config.Get("time", "oui") == "oui";
        var time = Text("", 12.5 * k, theme.Muted, FontWeights.SemiBold);
        time.VerticalAlignment = VerticalAlignment.Center;
        time.HorizontalAlignment = HorizontalAlignment.Right;
        var done = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
        var rest = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var track = Progress(theme, k, done, rest);
        // Sur une carte très ronde, la ligne se raccourcit pour rester dans l'arrondi.
        var bend = Math.Min(look.Radius, (showControls ? 63 : 48) * k);
        var lift = Math.Min(9 * k, bend);
        var inset = Math.Max(0, bend - Math.Sqrt(bend * bend - (bend - lift) * (bend - lift)) + 8 * k - 20 * k);
        track.Margin = new Thickness(inset, 0, inset, -11 * k);
        NowPlaying? current = null;
        Action<double>? wound = null;
        void Tick()
        {
            // Une radio ou un direct n'a pas de durée : on n'affiche rien.
            var known = showTime && current is { Length.TotalSeconds: >= 1 };
            time.Visibility = track.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
            if (!known) return;
            var position = current!.Position;
            time.Text = $"{Minutes(position)} / {Minutes(current.Length)}";
            var share = position / current.Length;
            (done.Width, rest.Width) = (new GridLength(share, GridUnitType.Star), new GridLength(1 - share, GridUnitType.Star));
            wound?.Invoke(share);
        }
        var last = -1;
        void Show(NowPlaying? now)
        {
            current = now;
            Tick();
            if (now is null)
            {
                title.Text = "Rien en lecture";
                artist.Text = "Lance une musique";
                play.Text = "";
                if (last >= 0) { last = -1; cover.Background = placeholder; note.Visibility = Visibility.Visible; }
                return;
            }
            title.Text = now.Title;
            artist.Text = now.Artist;
            play.Text = now.Playing ? "" : "";
        }
        void Paint(BitmapImage? image)
        {
            cover.Background = image is not null ? new ImageBrush(image) { Stretch = Stretch.UniformToFill } : placeholder;
            note.Visibility = image is not null ? Visibility.Collapsed : Visibility.Visible;
        }
        async void Refresh()
        {
            Show(heard = await MediaService.GetAsync());
            if (heard is not { } now || now.Edition == last || !showCover) return;
            last = now.Edition;
            var image = await MediaService.CoverAsync();
            sleeve = (now.Edition, image);
            Paint(image);
        }
        async void Do(Func<Task> action) { await action(); await Task.Delay(350); Refresh(); }

        UIElement content;
        if (!card)
        {
            var player = new Player(title, artist, play, time, track, cover, () => current?.Playing == true, () => Do(MediaService.PlayPauseAsync), () => Do(MediaService.PreviousAsync), () => Do(MediaService.NextAsync));
            content = style switch { "Disque" => Record(window, player, k), "Cassette" => Tape(window, player, k, out wound), _ => Slim(player, k) };
        }
        else content = Usually();
        UIElement Usually()
        {
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = tall ? new Thickness(0, 14 * k, 0, 0) : new Thickness(showCover ? 16 * k : 4 * k, 0, 0, 0) };
            texts.Children.Add(title);
            texts.Children.Add(showControls ? artist : Beside(artist, time));
            if (showControls)
            {
                Brush arrows = theme.Foreground;
                try { if (config.Get("arrows", "") is { Length: > 0 } chosen) arrows = B(chosen); } catch (FormatException) { }
                var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3 * k, 0, 0) };
                controls.Children.Add(Tap(Icon("", 15 * k, arrows), 34 * k, Brushes.Transparent, () => Do(MediaService.PreviousAsync)));
                var playButton = Tap(play, 38 * k, theme.Accent, () => Do(MediaService.PlayPauseAsync));
                playButton.Margin = new Thickness(6 * k, 0, 6 * k, 0);
                controls.Children.Add(playButton);
                controls.Children.Add(Tap(Icon("", 15 * k, arrows), 34 * k, Brushes.Transparent, () => Do(MediaService.NextAsync)));
                texts.Children.Add(Beside(controls, time));
            }
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            if (showCover) grid.Children.Add(cover);
            if (tall)
            {
                grid.Children.Clear();
                var pile = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { cover, texts } };
                Grid.SetColumnSpan(pile, 2);
                grid.Children.Add(pile);
            }
            else
            {
                Grid.SetColumn(texts, 1);
                grid.Children.Add(texts);
            }
            Grid.SetColumnSpan(track, 2);
            grid.Children.Add(track);
            return grid;
        }
        // Redessiné pendant qu'on l'étire : il repart de ce qu'il montrait, sans clignoter.
        if (heard is not null)
        {
            Show(heard);
            if (showCover && sleeve.Image is not null && sleeve.Edition == heard.Edition) { last = heard.Edition; Paint(sleeve.Image); }
        }
        Refresh();
        window.Every(TimeSpan.FromSeconds(2), Refresh);
        if (showTime) window.Every(TimeSpan.FromSeconds(1), Tick);
        var whole = Card(width, height, content, style switch { "Mini" => 11 * k, "Cassette" => 14 * k, _ => 20 * k });
        // Un GIF de fond doit continuer à bouger.
        if (style is "Disque" or "Cassette" && look.Image?.HasAnimatedProperties != true)
        {
            whole.Children.RemoveAt(0);
            whole.Children.Insert(0, Still(Plate(width, height), width, height, 18));
        }
        return whole;
    }
}
