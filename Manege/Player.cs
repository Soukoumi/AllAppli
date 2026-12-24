using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Manege.Services;

namespace Manege;

// La musique ou la vidéo d'un lecteur, avec ses boutons. Dans l'aperçu d'une appli et dans les réglages rapides.
internal sealed class Player : StackPanel
{
    internal const double High = 96;
    private readonly Brush ink, hover;
    private readonly Image cover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock title, artist, play, note, at, length;
    private readonly Slide line;
    private readonly DockPanel time;
    private readonly Action? pressed;
    private Music.Song? song;

    // pressed : pour relire tout de suite après un clic.
    // big : pour le plein écran, qui montre la pochette à part.
    internal Player(Brush ink, Action? pressed = null, bool big = false)
    {
        (this.ink, this.pressed) = (ink, pressed);
        var c = ((SolidColorBrush)ink).Color;
        hover = Panel2.Solid(0x2A, c.R, c.G, c.B);
        var dim = Panel2.Solid(0xB4, c.R, c.G, c.B);
        (title, artist, at, length) = big ? (Say(29, ink), Say(17, dim), Say(13, dim), Say(13, dim)) : (Say(14, ink), Say(12.5, dim), Say(11.5, dim), Say(11.5, dim));
        title.FontWeight = FontWeights.SemiBold;
        (play, note) = (Glyph("\uE768", big ? 24 : 18), Glyph("\uE8D6", 20));
        cover.Clip = new RectangleGeometry(new Rect(0, 0, 52, 52), 7, 7);
        var art = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(7), Background = hover, Margin = new Thickness(0, 0, 12, 0), Child = new Grid { Children = { note, cover } } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(Key(Glyph("\uE892", big ? 20 : 15), "Précédent", () => Music.Previous(song?.Source)));
        buttons.Children.Add(Key(play, "Lecture ou pause", () => Music.Toggle(song?.Source)));
        buttons.Children.Add(Key(Glyph("\uE893", big ? 20 : 15), "Suivant", () => Music.Next(song?.Source)));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, artist } };
        if (!big) Children.Add(Dock((art, System.Windows.Controls.Dock.Left), (buttons, System.Windows.Controls.Dock.Right), (words, System.Windows.Controls.Dock.Left)));
        line = new Slide(v => at.Text = Clock(v * (song?.Length ?? default))) { Height = 24, Color = ink };
        line.Released = async v => { if (song is not { } s) return; await Music.Seek(s.Source, v * s.Length); await Later(); };
        (at.Width, length.Width, length.TextAlignment) = (big ? 52 : 38, big ? 52 : 38, TextAlignment.Right);
        time = Dock((at, System.Windows.Controls.Dock.Left), (length, System.Windows.Controls.Dock.Right), (line, System.Windows.Controls.Dock.Left));
        time.Margin = new Thickness(0, 8, 0, 0);
        if (big)
        {
            // Un long titre passe sur deux lignes plutôt que d'être coupé.
            (title.TextWrapping, title.MaxHeight) = (TextWrapping.Wrap, 80);
            foreach (Border key in buttons.Children) (key.Width, key.Height) = (50, 50);
            (time.Margin, buttons.Margin) = (new Thickness(0, 18, 0, 6), new Thickness(-12, 0, 0, 0));
            Children.Add(words);
        }
        Children.Add(time);
        if (big) Children.Add(buttons);
    }

    internal bool Timed => song is { } s && s.Length > TimeSpan.Zero;

    internal void Show(Music.Song now)
    {
        song = now;
        (title.Text, artist.Text, cover.Source, play.Text) = (now.Title, now.Artist, now.Cover, now.Playing ? "\uE769" : "\uE768");
        artist.Visibility = now.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Un direct n'a pas de durée.
        time.Visibility = Timed ? Visibility.Visible : Visibility.Collapsed;
        if (!Timed || line.IsMouseCaptured) return;
        line.IsEnabled = now.Seeks;
        line.At = now.Position / now.Length;
        (at.Text, length.Text) = (Clock(now.Position), Clock(now.Length));
    }

    internal static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    private async Task Later() { await Task.Delay(300); pressed?.Invoke(); }

    private Border Key(TextBlock glyph, string tip, Func<Task> click)
    {
        var key = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, ToolTip = tip, Cursor = Cursors.Hand, Child = glyph };
        key.MouseEnter += (_, _) => key.Background = hover;
        key.MouseLeave += (_, _) => key.Background = Brushes.Transparent;
        key.MouseLeftButtonUp += async (_, e) => { e.Handled = true; await click(); await Later(); };
        return key;
    }

    private static TextBlock Say(double size, Brush color) => new() { FontSize = size, Foreground = color, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private TextBlock Glyph(string code, double size) => new() { Text = code, FontFamily = Panel2.Glyphs, FontSize = size, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    private static DockPanel Dock(params (UIElement Item, Dock Side)[] items)
    {
        var row = new DockPanel();
        foreach (var (item, side) in items) { DockPanel.SetDock(item, side); row.Children.Add(item); }
        return row;
    }
}
