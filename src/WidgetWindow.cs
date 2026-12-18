using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AllAppli.Models;
using AllAppli.Services;

namespace AllAppli;

// Une petite fenêtre transparente, sans bordure, collée au bureau. Elle se déplace à la souris.
public sealed class WidgetWindow : Window
{
    private readonly List<DispatcherTimer> timers = [];
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    internal WidgetConfig Config { get; }
    internal Action? Clicked { get; set; }
    private static App Host => (App)Application.Current;

    internal WidgetWindow(WidgetConfig config)
    {
        Config = config;
        Title = "AllAppli";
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
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Host.Save(); };
        ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, _) => BuildMenu();
        if (!Store.Capture) SourceInitialized += (_, _) => DesktopPin.Pin(this);
        MouseLeftButtonDown += OnMouseDown;
        Closed += (_, _) => StopTimers();
        Deactivated += (_, _) => Host.EndPeekIfOutside();
        Rebuild();
    }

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
        if (Host.Board.Locked)
        {
            Clicked?.Invoke();
            return;
        }
        var (x, y) = (Left, Top);
        try { DragMove(); } catch (InvalidOperationException) { }
        if (Math.Abs(Left - x) + Math.Abs(Top - y) < 4)
        {
            Left = x;
            Top = y;
            Clicked?.Invoke();
            return;
        }
        Left = Math.Round(Left / 8) * 8;
        Top = Math.Round(Top / 8) * 8;
        Config.X = Left;
        Config.Y = Top;
        Host.Save();
    }

    private void Changed()
    {
        Host.Save();
        Rebuild();
    }

    private void BuildMenu()
    {
        var menu = ContextMenu!;
        menu.Items.Clear();
        switch (Config.Type)
        {
            case "photo":
                menu.Items.Add(Item("Choisir une photo…", () => Widgets.ChoosePhoto(this)));
                if (Config.Image is not null) menu.Items.Add(Item("Enlever la photo", () => { Config.Image = null; Changed(); }));
                menu.Items.Add(new Separator());
                break;
            case "shortcut":
                menu.Items.Add(Item("Choisir une appli ou un fichier…", () => Widgets.ChooseTarget(this)));
                if (Config.Target is not null) menu.Items.Add(Item("Enlever le raccourci", () => { Config.Target = null; Changed(); }));
                menu.Items.Add(new Separator());
                break;
        }
        var size = new MenuItem { Header = "Taille" };
        foreach (var (code, label) in new[] { ("S", "Petite"), ("M", "Moyenne"), ("L", "Grande") })
            size.Items.Add(Item(label, () => { Config.Size = code; Changed(); }, Config.Size == code));
        menu.Items.Add(size);
        var colors = new MenuItem { Header = "Couleur" };
        foreach (var theme in Widgets.Themes)
            colors.Items.Add(Item(theme, () => { Config.Theme = theme; Changed(); }, Config.Theme == theme));
        menu.Items.Add(colors);
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "Ajouter un widget" };
        foreach (var (type, name) in Widgets.Catalog)
            add.Items.Add(Item(name, () => Host.AddWidget(type, new Point(Left + 40, Top + 40))));
        menu.Items.Add(add);
        menu.Items.Add(Item("Verrouiller les widgets", () => Host.SetLocked(!Host.Board.Locked), Host.Board.Locked));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Retirer ce widget", () => Host.RemoveWidget(this)));
    }

    private static MenuItem Item(string header, Action action, bool isChecked = false)
    {
        var item = new MenuItem { Header = header, IsChecked = isChecked };
        item.Click += (_, _) => action();
        return item;
    }
}
