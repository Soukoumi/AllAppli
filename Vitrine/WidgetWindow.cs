using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using Vitrine.Models;
using Vitrine.Services;
using Forms = System.Windows.Forms;

namespace Vitrine;

// Une petite fenêtre transparente, sans bordure, posée sur le bureau. Elle se déplace à la souris.
public sealed class WidgetWindow : Window
{
    private readonly List<DispatcherTimer> timers = [];
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    internal WidgetConfig Config { get; }
    internal Action? Clicked { get; set; }
    internal bool Removing { get; set; }
    private bool dragging;
    internal bool IsDragging => dragging;

    internal void Highlight(bool on)
    {
        if (Content is not FrameworkElement content) return;
        content.RenderTransformOrigin = new Point(0.5, 0.5);
        content.RenderTransform = on ? new ScaleTransform(1.12, 1.12) : Transform.Identity;
        content.Opacity = on ? 0.85 : 1;
    }
    internal DateTime Opened { get; } = DateTime.Now;
    private static App Host => (App)Application.Current;

    internal WidgetWindow(WidgetConfig config)
    {
        Config = config;
        Title = "Vitrine";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = config.X;
        Top = config.Y;
        UseLayoutRounding = true;
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Host.Save(); };
        ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, _) => BuildMenu();
        if (!Store.Capture)
        {
            SourceInitialized += (_, _) => DesktopPin.Pin(this, noActivate: config.Type != "notes");
            Loaded += (_, _) => Place();
        }
        MouseLeftButtonDown += OnMouseDown;
        // On peut aussi lâcher une icône du bureau ou un fichier de l'explorateur sur un widget.
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            var link = (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
            e.Effects = Host.Dropped(e.Data).Length > 0 ? link : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (Host.Dropped(e.Data) is { Length: > 0 } files) Host.DropFiles(this, files);
            e.Handled = true;
        };
        PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 && !DesktopPin.CtrlDown || Host.Board.Locked) return;
            e.Handled = true;
            SetScale(Widgets.Scale(Config.Size) + (e.Delta > 0 ? 0.05 : -0.05));
            Changed();
        };
        // Pendant qu'on traîne une appli, celle qu'on survole grossit : c'est là que le groupe se créera.
        // Le quadrillage n'apparaît qu'au premier vrai mouvement, pas à chaque clic.
        LocationChanged += (_, _) => { if (dragging) Host.DragUpdate(this); };
        Closed += (_, _) => StopTimers();
        Rebuild();
    }

    internal void Place() => DesktopPin.Place(this, Config.X, Config.Y);

    internal void Rebuild()
    {
        StopTimers();
        Content = Widgets.Build(this);
    }

    internal void Every(TimeSpan interval, Action action)
    {
        var timer = new DispatcherTimer { Interval = interval };
        timer.Tick += (_, _) => action();
        timer.Start();
        timers.Add(timer);
    }

    internal void SaveSoon()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void StopTimers()
    {
        foreach (var timer in timers) timer.Stop();
        timers.Clear();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Host.Board.Locked || !DesktopPin.Peeking && DesktopPin.BehindIcons)
        {
            Clicked?.Invoke();
            return;
        }
        var (x, y) = (Left, Top);
        Drag();
        if (Math.Abs(Left - x) + Math.Abs(Top - y) < 4)
        {
            Left = x;
            Top = y;
            Clicked?.Invoke();
            return;
        }
        // Une appli lâchée sur une autre appli (ou sur un groupe) crée un groupe, comme sur téléphone.
        if (Config.Type == "shortcut" && Config.Target is not null && Host.TryGroup(this)) return;
        Host.SnapToGrid(this);
    }

    private void SetScale(double scale) => Config.Size = Math.Clamp(scale, Widgets.MinScale, Widgets.MaxScale).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private void AskSize() => SliderDialog.Show("Taille du widget",
        [("Taille", Widgets.MinScale * 100, Widgets.MaxScale * 100, Widgets.Scale(Config.Size) * 100, " %", v => SetScale(v / 100))], Rebuild, Changed);

    private void AskCrop() => SliderDialog.Show("Recadrer l’image",
    [
        ("Zoom", 100, 400, Config.Number("zoom", 100), " %", v => Config.Set("zoom", v)),
        ("Gauche / droite", 0, 100, Config.Number("panx", 50), " %", v => Config.Set("panx", v)),
        ("Haut / bas", 0, 100, Config.Number("pany", 50), " %", v => Config.Set("pany", v))
    ], Rebuild, Changed);

    private void AskColor(string option)
    {
        if (ChooseColor(Config.Get(option, "#FF7DA8")) is { } color) Option(option, color);
    }

    internal void Drag()
    {
        var handle = new WindowInteropHelper(this).Handle;
        GetWindowRect(handle, out var rect);
        GetCursorPos(out var cursor);
        grab = (cursor.X - rect.Left, cursor.Y - rect.Top);
        var source = HwndSource.FromHwnd(handle);
        source?.AddHook(OnMoving);
        dragging = true;
        try { DragMove(); } catch (InvalidOperationException) { }
        dragging = false;
        source?.RemoveHook(OnMoving);
        Host.EndDrag();
    }

    // Windows annonce chaque déplacement avant de le faire : on le corrige pour buter contre les widgets.
    // On repart toujours de la souris, sinon les corrections s'additionnent et l'appli se décale.
    private IntPtr OnMoving(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x0216) return IntPtr.Zero;
        GetCursorPos(out var cursor);
        var dpi = VisualTreeHelper.GetDpi(this);
        var rect = Marshal.PtrToStructure<NativeRect>(lParam);
        var (width, height) = (rect.Right - rect.Left, rect.Bottom - rect.Top);
        var spot = Host.Blocked(this, new Point((cursor.X - grab.X) / dpi.DpiScaleX, (cursor.Y - grab.Y) / dpi.DpiScaleY));
        rect.Left = (int)Math.Round(spot.X * dpi.DpiScaleX);
        rect.Top = (int)Math.Round(spot.Y * dpi.DpiScaleY);
        rect.Right = rect.Left + width;
        rect.Bottom = rect.Top + height;
        Marshal.StructureToPtr(rect, lParam, false);
        handled = true;
        return new IntPtr(1);
    }

    private (int X, int Y) grab;
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);

    private void Changed()
    {
        Host.Save();
        Rebuild();
        Dispatcher.InvokeAsync(() => Host.SnapToGrid(this), DispatcherPriority.Loaded);
    }

    private void Option(string key, string value)
    {
        Config.Set(key, value);
        Changed();
    }

    private void BuildMenu()
    {
        var menu = ContextMenu!;
        menu.Items.Clear();
        switch (Config.Type)
        {
            case "photo":
                menu.Items.Add(Item("Choisir une image ou un GIF…", () => Widgets.ChoosePhoto(this)));
                menu.Items.Add(Item("Diaporama d’un dossier…", () => Widgets.ChooseSlideshow(this)));
                if (Config.Get("folder", "").Length > 0)
                {
                    menu.Items.Add(Choices("Changer d’image toutes les", [("1", "1 minute"), ("5", "5 minutes"), ("15", "15 minutes"), ("60", "1 heure")], "interval", "5"));
                    menu.Items.Add(Item("Arrêter le diaporama", () => { Config.Set("folder", (string?)null); Changed(); }));
                }
                if ((Config.Image is not null || Config.Get("folder", "").Length > 0) && Config.Get("fit", "Remplir") != "Entière")
                    menu.Items.Add(Item("Recadrer l’image…", AskCrop));
                if (Config.Image is not null) menu.Items.Add(Item("Enlever l’image", () => { Config.Image = null; Changed(); }));
                menu.Items.Add(new Separator());
                menu.Items.Add(Choices("Forme", [("Carré", "Carrée"), ("Rond", "Ronde"), ("Portrait", "Portrait"), ("Paysage", "Paysage")], "shape", "Carré"));
                menu.Items.Add(Choices("Cadre", [("Aucun", "Aucun"), ("Fin", "Fin"), ("Polaroid", "Polaroid")], "frame", "Fin"));
                if (Config.Get("frame", "Fin") == "Polaroid")
                {
                    menu.Items.Add(Item("Écrire une légende…", () => Ask("Légende de l’image", "caption", "")));
                    menu.Items.Add(Choices("Inclinaison", [("-6", "Penchée à gauche"), ("0", "Droite"), ("6", "Penchée à droite")], "tilt", "0"));
                }
                menu.Items.Add(Choices("Ajustement", [("Remplir", "Remplir le cadre"), ("Entière", "Image entière")], "fit", "Remplir"));
                break;
            case "shortcut":
                menu.Items.Add(Item("Choisir une appli ou un fichier…", () => Widgets.ChooseTarget(this)));
                menu.Items.Add(Item("Renommer…", () => Ask("Nom du raccourci", "name", "")));
                menu.Items.Add(Choices("Style", [("Logo", "Juste le logo"), ("Carte", "Logo dans une carte")], "style", "Logo"));
                menu.Items.Add(Toggle("Afficher le nom", "showname", Config.Get("style", "Logo") == "Logo" ? "non" : "oui"));
                if (Config.Target is not null) menu.Items.Add(Item("Enlever l’appli", () => { Config.Target = null; Changed(); }));
                break;
            case "group":
                menu.Items.Add(Item("Ouvrir", () => Widgets.OpenGroup(this)));
                menu.Items.Add(Item("Renommer…", () => Ask("Nom du groupe", "name", "Groupe")));
                menu.Items.Add(Item("Ajouter des applis…", () => Widgets.AddToGroup(this)));
                if (!Config.Targets.Contains(DesktopIcons.RecycleBin))
                    menu.Items.Add(Item("Ajouter la corbeille", () => { Config.Targets.Add(DesktopIcons.RecycleBin); Changed(); }));
                if (Config.Targets.Count > 0)
                {
                    var remove = new MenuItem { Header = "Retirer du groupe" };
                    foreach (var target in Config.Targets.ToList())
                        remove.Items.Add(Item(Widgets.NameOf(target), () => Host.RemoveFromGroup(this, target)));
                    menu.Items.Add(remove);
                }
                menu.Items.Add(Item("Dégrouper", () => Host.Ungroup(this)));
                break;
            case "clock":
                menu.Items.Add(Choices("Format", [("24", "24 h"), ("12", "12 h (AM/PM)")], "format", "24"));
                menu.Items.Add(Toggle("Secondes", "seconds", "non"));
                menu.Items.Add(Toggle("Date", "date", "oui"));
                menu.Items.Add(Choices("Alignement", [("Gauche", "À gauche"), ("Centre", "Au centre"), ("Droite", "À droite")], "align", "Gauche"));
                menu.Items.Add(Choices("Chiffres", [("Gras", "Gras"), ("Fins", "Fins")], "weight", "Gras"));
                break;
            case "notes":
                menu.Items.Add(Item("Renommer…", () => Ask("Titre des notes", "title", "Notes")));
                menu.Items.Add(Choices("Taille du texte", [("Petit", "Petit"), ("Normal", "Normal"), ("Grand", "Grand")], "textsize", "Normal"));
                break;
            case "calendar":
                menu.Items.Add(Choices("La semaine commence le", [("Lundi", "Lundi"), ("Dimanche", "Dimanche")], "weekstart", "Lundi"));
                break;
            case "music":
                menu.Items.Add(Toggle("Pochette", "cover", "oui"));
                menu.Items.Add(Toggle("Boutons", "controls", "oui"));
                break;
        }
        menu.Items.Add(new Separator());

        var size = new MenuItem { Header = "Taille" };
        foreach (var (code, label) in Widgets.Sizes.Where(z => z.Key != "XS" || Config.Type is "group" or "shortcut"))
            size.Items.Add(Item(label, () => { Config.Size = code; Changed(); }, Config.Size == code));
        size.Items.Add(new Separator());
        size.Items.Add(Item("Taille libre…    Ctrl + molette", AskSize, !Widgets.Sizes.Any(z => z.Key == Config.Size)));
        menu.Items.Add(size);

        var look = new MenuItem { Header = "Apparence" };
        var colors = new MenuItem { Header = "Couleur" };
        foreach (var theme in Widgets.Themes)
            colors.Items.Add(Item(theme, () => { Config.Theme = theme; Changed(); }, Config.Theme == theme));
        colors.Items.Add(new Separator());
        colors.Items.Add(Item("Ma couleur…", PickColor, Config.Theme == "Perso"));
        look.Items.Add(colors);
        if (Config.Type is "music" or "calendar")
        {
            var buttons = new MenuItem { Header = Config.Type == "music" ? "Couleur des boutons" : "Couleur du jour" };
            buttons.Items.Add(Item(Config.Type == "music" ? "Bouton lecture…" : "Choisir…", () => AskColor("accent")));
            if (Config.Type == "music") buttons.Items.Add(Item("Précédent et suivant…", () => AskColor("arrows")));
            buttons.Items.Add(Item("Couleurs d’origine", () => { Config.Set("accent", (string?)null); Config.Set("arrows", (string?)null); Changed(); }));
            look.Items.Add(buttons);
        }
        var opacity = new MenuItem { Header = "Transparence" };
        foreach (var (value, label) in Widgets.Opacities)
            opacity.Items.Add(Item(label, () => { Config.Opacity = value; Changed(); }, Math.Abs(Config.Opacity - value) < 0.01));
        look.Items.Add(opacity);
        var corners = new MenuItem { Header = "Coins" };
        foreach (var (key, label) in Widgets.Corners)
            corners.Items.Add(Item(label, () => { Config.Corner = key; Changed(); }, Config.Corner == key));
        look.Items.Add(corners);
        var fonts = new MenuItem { Header = "Police" };
        foreach (var (key, label) in Widgets.Fonts)
            fonts.Items.Add(Item(label, () => { Config.Font = key; Changed(); }, Config.Font == key));
        look.Items.Add(fonts);
        look.Items.Add(Item("Ombre", () => { Config.Shadow = !Config.Shadow; Changed(); }, Config.Shadow));
        if (Config.Type != "photo")
        {
            look.Items.Add(new Separator());
            look.Items.Add(Item("Image ou GIF de fond…", () => Widgets.ChooseBackground(this)));
            if (Config.Background is not null) look.Items.Add(Item("Recadrer l’image de fond…", AskCrop));
            if (Config.Background is not null) look.Items.Add(Item("Enlever l’image de fond", () => { Config.Background = null; Changed(); }));
        }
        menu.Items.Add(look);
        menu.Items.Add(new Separator());

        var add = new MenuItem { Header = "Ajouter un widget" };
        foreach (var (type, name) in Widgets.Catalog)
            add.Items.Add(Item(name, () => Host.AddWidget(type, new Point(Left + 40, Top + 40))));
        menu.Items.Add(add);
        menu.Items.Add(Item("Dupliquer ce widget", () => Host.Duplicate(Config)));
        menu.Items.Add(Item("Verrouiller les widgets", () => Host.SetLocked(!Host.Board.Locked), Host.Board.Locked));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Retirer ce widget", () => Host.RemoveWidget(this)));
    }

    private MenuItem Choices(string header, (string Key, string Label)[] options, string option, string fallback)
    {
        var item = new MenuItem { Header = header };
        var current = Config.Get(option, fallback);
        foreach (var (key, label) in options)
            item.Items.Add(Item(label, () => Option(option, key), current == key));
        return item;
    }

    private MenuItem Toggle(string header, string option, string fallback)
    {
        var on = Config.Get(option, fallback) == "oui";
        return Item(header, () => Option(option, on ? "non" : "oui"), on);
    }

    private void Ask(string title, string option, string fallback)
    {
        var answer = Prompt(title, Config.Get(option, fallback));
        if (answer is null) return;
        Option(option, answer.Trim());
    }

    private void PickColor()
    {
        if (ChooseColor(Config.CustomColor) is not { } color) return;
        Config.CustomColor = color;
        Config.Theme = "Perso";
        Changed();
    }

    private static string? ChooseColor(string current)
    {
        using var dialog = new Forms.ColorDialog { FullOpen = true, AnyColor = true };
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(current);
            dialog.Color = System.Drawing.Color.FromArgb(color.R, color.G, color.B);
        }
        catch { }
        return dialog.ShowDialog() == Forms.DialogResult.OK ? $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}" : null;
    }

    // Petite fenêtre pour taper un texte (nom, titre, légende).
    private static string? Prompt(string title, string current)
    {
        var box = new TextBox { Text = current, FontSize = 15, Padding = new Thickness(8, 6, 8, 6), MinWidth = 300 };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Annuler", IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 5, 10, 5) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = false
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return window.ShowDialog() == true ? box.Text : null;
    }

    private static MenuItem Item(string header, Action action, bool isChecked = false)
    {
        var item = new MenuItem { Header = header, IsChecked = isChecked };
        item.Click += (_, _) => action();
        return item;
    }
}
