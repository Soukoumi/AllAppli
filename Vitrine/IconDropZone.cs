using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Vitrine.Services;

namespace Vitrine;

// Pendant qu'on traîne une vraie icône de Windows, une zone invisible se pose sur chaque autre appli du bureau.
// C'est elle qui reçoit l'icône lâchée, à la place du « Ouvrir avec » de Windows.
internal sealed class IconDropZone : Window
{
    private static readonly string[] Apps = [".lnk", ".url", ".exe"];
    private readonly Canvas canvas = new();

    internal static bool IsApp(string path) => DesktopIcons.IsSpecial(path) || Apps.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    internal IconDropZone(IReadOnlyDictionary<string, Rect> icons, Func<IDataObject, string[]> read, Action<string, string[]> dropped)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = null;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "Vitrine";
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        Content = canvas;
        SourceInitialized += (_, _) => DesktopPin.Pin(this, noActivate: true);
        Loaded += (_, _) => DesktopPin.PlaceAbove(this, Left, Top);

        // Alpha 1 : invisible, mais Windows y dépose quand même. Le reste de la fenêtre laisse tout passer.
        var idle = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        foreach (var (target, rect) in icons)
        {
            var tile = new Rectangle { Width = rect.Width, Height = rect.Height, RadiusX = 12, RadiusY = 12, Fill = idle, AllowDrop = true, StrokeThickness = 2 };
            Canvas.SetLeft(tile, rect.X - Left);
            Canvas.SetTop(tile, rect.Y - Top);
            void Over(object sender, DragEventArgs e)
            {
                e.Handled = true;
                var files = read(e.Data);
                // Un document lâché sur une appli, ou l'icône sur elle-même : on laisse faire Windows.
                if (files.Length == 0 || !files.All(IsApp) || files.Contains(target, StringComparer.OrdinalIgnoreCase))
                {
                    e.Effects = DragDropEffects.None;
                    canvas.Children.Remove(tile);
                    return;
                }
                // Jamais « Déplacer » : Windows pourrait supprimer le raccourci d'origine.
                e.Effects = (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
                tile.Fill = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
                tile.Stroke = Brushes.White;
            }
            tile.DragEnter += Over;
            tile.DragOver += Over;
            tile.DragLeave += (_, _) => { tile.Fill = idle; tile.Stroke = null; };
            tile.Drop += (sender, e) =>
            {
                Over(sender, e);
                if (e.Effects == DragDropEffects.None) return;
                var files = read(e.Data);
                Dispatcher.InvokeAsync(() => dropped(target, files));
            };
            canvas.Children.Add(tile);
        }
    }
}
