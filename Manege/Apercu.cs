using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Manege.Services;

namespace Manege;

// Les fenêtres d'une appli, en direct au-dessus d'elle, quand la souris reste dessus. L'image est dessinée par Windows.
internal sealed class Apercu : Window
{
    internal const double High = 132, Wide = 236, Narrow = 112, Head = 30, Pad = 8, Above = 70;
    private const int Wait = 300, Change = 110, Grace = 260;

    private sealed record Tile(IntPtr Window, Border Box, TextBlock Title, Border Place, Image Logo) { internal IntPtr Thumb; internal (int X, int Y) Size; }

    private readonly App owner;
    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(Pad / 2) };
    private readonly List<Tile> tiles = [];
    private readonly DispatcherTimer timer;
    private readonly IntPtr handle;
    private AppEntry? over, quiet;
    private long overSince, leftAt;

    internal AppEntry? Shown { get; private set; }

    internal Apercu(App owner)
    {
        this.owner = owner;
        (Title, WindowStyle, ResizeMode, ShowInTaskbar, ShowActivated, Topmost) = ("Manège", WindowStyle.None, ResizeMode.NoResize, false, false, true);
        (FontFamily, FontSize, SizeToContent, Content) = (Panel2.Letters, 12.5, SizeToContent.Manual, row);
        handle = new WindowInteropHelper(this).EnsureHandle();
        Windows32.MakeBar(handle);
        var round = 2;
        DwmSetWindowAttribute(handle, 33, ref round, 4);
        // Cliquer dessus ne prend pas la main à la fenêtre ouverte.
        HwndSource.FromHwnd(handle).AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool handled) => { if (message != 0x0021) return IntPtr.Zero; handled = true; return 3; });
        timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) => Step(Environment.TickCount64, Inside());
    }

    // L'appli sous la souris, ou rien.
    internal void Hover(AppEntry? app)
    {
        if (app != over) (over, overSince) = (app, Environment.TickCount64);
        if (app != quiet) quiet = null;
        if (app is { Windows.Count: > 0 } && !timer.IsEnabled) timer.Start();
    }

    // On vient de cliquer : il s'en va, et ne revient que si la souris repasse sur l'appli.
    internal void Dismiss() { quiet = over; Leave(); }

    internal void Step(long now, bool inside)
    {
        if (owner.NoPreview) { Leave(); if (over is null) timer.Stop(); return; }
        if (over is { Windows.Count: > 0 } app && app != quiet)
        {
            if (app == Shown) leftAt = now;
            else if (now - overSince >= (Shown is null ? Wait : Change)) { Come(app); leftAt = now; }
        }
        else if (inside) leftAt = now;
        if (Shown is null) { if (over is null) timer.Stop(); return; }
        if (now - leftAt > Grace) { Leave(); return; }
        Sync();
    }

    // Dans l'aperçu, ou entre lui et la barre.
    private bool Inside()
    {
        if (Shown is null) return false;
        var (scale, mouse) = (VisualTreeHelper.GetDpi(this).DpiScaleX, Windows32.Cursor());
        return mouse.X >= Left * scale && mouse.X < (Left + Width) * scale && mouse.Y >= Top * scale && mouse.Y < (Top + Height + Above - BarView.High) * scale;
    }

    private void Come(AppEntry app)
    {
        Empty();
        Shown = app;
        var tone = owner.View.BarTone;
        var light = 0.299 * tone.R + 0.587 * tone.G + 0.114 * tone.B > 150;
        Background = Panel2.Solid(255, tone.R, tone.G, tone.B);
        // Sans ça, il s'ouvrirait en noir le temps d'une image.
        HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = tone;
        Foreground = light ? Panel2.Solid(255, 0x1C, 0x17, 0x1A) : Brushes.White;
        Sync();
        if (Shown is null) return;
        // Voilé jusqu'à ce qu'il soit dessiné, sinon une image noire passe à l'ouverture.
        Veil(1);
        Show();
        Windows32.KeepOnTop(handle);
        Dispatcher.BeginInvoke(() => Veil(0), DispatcherPriority.Loaded);
        owner.View.Wake();
    }

    private void Veil(int on) => DwmSetWindowAttribute(handle, 13, ref on, 4);

    internal void Leave()
    {
        if (Shown is null) return;
        Shown = null;
        Hide();
        Empty();
        owner.View.Wake();
    }

    private void Empty() { foreach (var tile in tiles) Free(tile); tiles.Clear(); row.Children.Clear(); }
    private static void Free(Tile tile) { if (tile.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(tile.Thumb); tile.Thumb = IntPtr.Zero; }

    // Suit les fenêtres qui s'ouvrent, se ferment, changent de nom ou de taille.
    private void Sync()
    {
        var open = Shown!.Windows.Where(IsWindow).OrderBy(h => h.ToInt64()).ToList();
        if (open.Count == 0) { Leave(); return; }
        // Plus de fenêtres que de place : les images rétrécissent, puis les dernières attendent dans le menu du clic droit.
        var room = SystemParameters.PrimaryScreenWidth - 24;
        open = [.. open.Take((int)(room / (Narrow * 0.6 + Pad * 2)))];
        var changed = false;
        foreach (var gone in tiles.Where(t => !open.Contains(t.Window)).ToList()) { Free(gone); tiles.Remove(gone); row.Children.Remove(gone.Box); changed = true; }
        foreach (var hwnd in open.Where(h => !tiles.Exists(t => t.Window == h))) { var tile = Make(hwnd); tiles.Add(tile); row.Children.Add(tile.Box); changed = true; }
        foreach (var tile in tiles)
        {
            var title = Windows32.TitleOf(tile.Window);
            if (tile.Title.Text != title) tile.Title.Text = title;
            var size = DwmQueryThumbnailSourceSize(tile.Thumb, out var s) == 0 && s.X > 40 && s.Y > 60 ? (s.X, s.Y) : (0, 0);
            if (size == tile.Size) continue;
            tile.Size = size;
            changed = true;
        }
        if (changed) Lay(room);
    }

    private void Lay(double room)
    {
        var wides = tiles.Select(t => t.Size.Y == 0 ? 180 : Math.Clamp(High * t.Size.X / t.Size.Y, Narrow, Wide)).ToArray();
        var small = Math.Min(1, (room - Pad - tiles.Count * Pad * 2) / wides.Sum());
        var high = Math.Round(High * Math.Max(0.6, small));
        for (var i = 0; i < tiles.Count; i++)
        {
            (tiles[i].Place.Width, tiles[i].Place.Height) = (Math.Floor(wides[i] * small), high);
            tiles[i].Box.Width = tiles[i].Place.Width + Pad * 2;
        }
        Width = tiles.Sum(t => t.Place.Width + Pad * 2) + Pad;
        Height = high + Head + Pad * 2;
        Left = Math.Clamp(Shown!.X - Width / 2, 8, Math.Max(8, SystemParameters.PrimaryScreenWidth - Width - 8));
        Top = (Config.Capture ? -5000 : SystemParameters.PrimaryScreenHeight) - Above - Height;
        row.Measure(new Size(Width, Height));
        row.Arrange(new Rect(0, 0, Width, Height));
        row.UpdateLayout();
        foreach (var tile in tiles) Draw(tile);
    }

    private void Draw(Tile tile)
    {
        tile.Logo.Visibility = tile.Size.Y == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (tile.Thumb == IntPtr.Zero) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var corner = tile.Place.TranslatePoint(new Point(), row);
        corner.Offset(row.Margin.Left, row.Margin.Top);
        var box = new Rect(corner.X * scale, corner.Y * scale, tile.Place.Width * scale, tile.Place.Height * scale);
        var fit = tile.Size.Y == 0 ? 0 : Math.Min(1, Math.Min(box.Width / tile.Size.X, box.Height / tile.Size.Y));
        var (w, h) = (tile.Size.X * fit, tile.Size.Y * fit);
        var (x, y) = (box.Left + (box.Width - w) / 2, box.Top + (box.Height - h) / 2);
        var p = new Properties { Flags = 0xD, Opacity = 255, Visible = fit > 0 ? 1 : 0, Target = new Zone { Left = (int)Math.Round(x), Top = (int)Math.Round(y), Right = (int)Math.Round(x + w), Bottom = (int)Math.Round(y + h) } };
        DwmUpdateThumbnailProperties(tile.Thumb, ref p);
    }

    private Tile Make(IntPtr hwnd)
    {
        var ink = Foreground;
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 4, 0), Foreground = ink };
        var cross = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(5), Background = Brushes.Transparent, ToolTip = "Fermer",
            Child = new TextBlock { Text = "\uE8BB", FontFamily = Panel2.Glyphs, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = ink }
        };
        cross.MouseEnter += (_, _) => cross.Background = Panel2.Solid(255, 0xE0, 0x30, 0x1E);
        cross.MouseLeave += (_, _) => cross.Background = Brushes.Transparent;
        cross.MouseLeftButtonUp += (_, e) => { e.Handled = true; Windows32.Close(hwnd); };
        var head = new DockPanel { Height = Head };
        DockPanel.SetDock(cross, Dock.Right);
        head.Children.Add(cross);
        head.Children.Add(title);
        // Une fenêtre réduite dont Windows n'a plus l'image : le logo de l'appli.
        var logo = new Image { Source = Shown!.Icon, Width = 48, Height = 48, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var place = new Border { Child = logo };
        var rest = Brushes.Transparent;
        var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(Pad, 0, Pad, Pad), Background = rest, Child = new StackPanel { Children = { head, place } } };
        box.MouseEnter += (_, _) => box.Background = Panel2.Solid(0x2A, ((SolidColorBrush)ink).Color.R, ((SolidColorBrush)ink).Color.G, ((SolidColorBrush)ink).Color.B);
        box.MouseLeave += (_, _) => box.Background = rest;
        box.MouseLeftButtonUp += (_, _) => { Leave(); Windows32.Show(hwnd); };
        box.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) Windows32.Close(hwnd); };
        var tile = new Tile(hwnd, box, title, place, logo) { Size = (-1, 0) };
        if (DwmRegisterThumbnail(handle, hwnd, out tile.Thumb) != 0) tile.Thumb = IntPtr.Zero;
        return tile;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Size32 { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Zone { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct Properties { public int Flags; public Zone Target, Source; public byte Opacity; public int Visible, ClientOnly; }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr target, IntPtr source, out IntPtr id);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr id);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr id, out Size32 size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr id, ref Properties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
}
