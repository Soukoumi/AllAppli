using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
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

    // Toute la case d'une icône, son nom compris : sinon Windows reprend la main sur les bords avec « Ouvrir avec ».
    internal static Rect Cell(Rect icon, IEnumerable<Rect> all)
    {
        double Step(Func<Rect, double> at, double most) => all.Select(i => Math.Abs(at(i) - at(icon))).Where(d => d > icon.Width).Append(most).Min();
        var width = Step(i => i.X, icon.Width * 2) - 2;
        var height = Step(i => i.Y, icon.Height + 56) - 2;
        return new Rect(icon.X + icon.Width / 2 - width / 2, icon.Y - 2, width, height);
    }

    internal IconDropZone(IReadOnlyDictionary<string, Rect> icons, Func<System.Windows.IDataObject, string[]> read, Action<string, string[]> dropped)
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
            tile.DragEnter += (sender, e) =>
            {
                Over(sender, e);
                if (e.Effects != DragDropEffects.None) Describe(e.Data, 4, "Créer un groupe avec %1", DesktopIcons.NameOf(target));
            };
            tile.DragOver += Over;
            tile.DragLeave += (_, e) => { tile.Fill = idle; tile.Stroke = null; Describe(e.Data, -1, "", ""); };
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

    // Le petit texte sous la souris, à la place de « Ouvrir avec ».
    private static void Describe(System.Windows.IDataObject data, int image, string message, string insert)
    {
        if (data is not System.Runtime.InteropServices.ComTypes.IDataObject com) return;
        var memory = Marshal.AllocHGlobal(4 + 2 * 260 * 2);
        try
        {
            Marshal.Copy(new byte[4 + 2 * 260 * 2], 0, memory, 4 + 2 * 260 * 2);
            Marshal.WriteInt32(memory, image);
            void Text(string text, int offset) => Marshal.Copy(text.ToCharArray(), 0, memory + offset, Math.Min(text.Length, 259));
            Text(message, 4);
            Text(insert, 4 + 260 * 2);
            var format = new FORMATETC { cfFormat = (short)DataFormats.GetDataFormat("DropDescription").Id, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
            var medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = memory };
            com.SetData(ref format, ref medium, true);
        }
        catch { Marshal.FreeHGlobal(memory); } // Refusé : seul le texte manque, le groupe se fait quand même.
    }
}
