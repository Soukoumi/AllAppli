using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Vitrine.Services;

namespace Vitrine;

// Le quadrillage qui apparaît pendant qu'on déplace un widget, avec la case où il va se poser.
internal sealed class GridOverlay : Window
{
    internal const double Cell = 40;
    internal const double Inset = 16;
    private readonly Rectangle ghost;

    internal static Point Origin => new(SystemParameters.WorkArea.Left + Inset, SystemParameters.WorkArea.Top + Inset);

    // Les lignes verticales, marge de droite comprise.
    internal static IEnumerable<double> Lines()
    {
        var end = SystemParameters.WorkArea.Right - Inset;
        for (var x = Origin.X; x < end; x += Cell) yield return x;
        yield return end;
    }

    // Pareil pour les lignes couchées.
    internal static IEnumerable<double> Rows()
    {
        var end = SystemParameters.WorkArea.Bottom - Inset;
        for (var y = Origin.Y; y < end; y += Cell) yield return y;
        yield return end;
    }

    internal GridOverlay()
    {
        var area = SystemParameters.WorkArea;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = area.Left;
        Top = area.Top;
        Width = area.Width;
        Height = area.Height;
        Title = "Vitrine";
        IsHitTestVisible = false;

        var dot = new GeometryDrawing(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), null, new EllipseGeometry(new Point(0, 0), 1.8, 1.8));
        var line = new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 1), new RectangleGeometry(new Rect(0, 0, Cell, Cell)));
        var tile = new DrawingBrush(new DrawingGroup { Children = { line, dot } })
        {
            TileMode = TileMode.Tile, Stretch = Stretch.None, ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(Inset, Inset, Cell, Cell), ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, Cell, Cell),
            AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top
        };
        ghost = new Rectangle
        {
            Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = [4, 3], Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            RadiusX = 18, RadiusY = 18, Visibility = Visibility.Collapsed
        };
        var canvas = new Canvas { Background = new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)) };
        canvas.Children.Add(new Rectangle { Width = area.Width, Height = area.Height, Fill = tile });
        canvas.Children.Add(ghost);
        Content = canvas;
        SourceInitialized += (_, _) => DesktopPin.ClickThrough(this);
    }

    // rect en coordonnées d'écran.
    internal void ShowGhost(Rect? rect)
    {
        if (rect is not { } r)
        {
            ghost.Visibility = Visibility.Collapsed;
            return;
        }
        ghost.Visibility = Visibility.Visible;
        ghost.Width = r.Width;
        ghost.Height = r.Height;
        Canvas.SetLeft(ghost, r.X - Left);
        Canvas.SetTop(ghost, r.Y - Top);
    }
}
