using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Jaquette;

// Une petite question : un nom, ou des heures et des minutes.
internal sealed class Saisie : Window
{
    private readonly TextBox first = Box(), second = Box();
    internal string Text => first.Text.Trim();
    internal double Minutes => Number(first.Text) * 60 + Number(second.Text);

    private static double Number(string text) => double.TryParse(text.Trim(), out var n) && n is >= 0 and < 1_000_000 ? Math.Floor(n) : 0;
    private static TextBox Box() => new() { FontSize = 20, Padding = new Thickness(6, 4, 6, 4), BorderBrush = Brushes.Black, BorderThickness = new Thickness(2), Background = Brushes.White, Foreground = Brushes.Black };

    private Saisie(string title)
    {
        (Title, WindowStyle, ResizeMode, SizeToContent, ShowInTaskbar, Topmost) = (title, WindowStyle.None, ResizeMode.NoResize, SizeToContent.WidthAndHeight, false, true);
        (Background, FontFamily, FontSize, WindowStartupLocation) = (Brushes.White, new FontFamily("Segoe UI"), 18, WindowStartupLocation.CenterOwner);
        Loaded += (_, _) => { first.Focus(); first.SelectAll(); };
    }

    internal Saisie(string title, string text) : this(title)
    {
        (first.Text, first.Width, first.MaxLength) = (text, 360, 80);
        Build(title, first);
    }

    internal Saisie(string title, string hours, string minutes, double now) : this(title)
    {
        (first.Text, second.Text, first.Width, second.Width, first.MaxLength, second.MaxLength) = (((int)now / 60).ToString(), ((int)now % 60).ToString(), 90, 70, 6, 2);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in new UIElement[] { first, Word(hours), second, Word(minutes) }) row.Children.Add(part);
        Build(title, row);
        static TextBlock Word(string text) => new() { Text = text, Margin = new Thickness(8, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    private void Build(string title, UIElement field)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
        buttons.Children.Add(Key("OK", true));
        buttons.Children.Add(Key("Annuler", false));
        var all = new StackPanel { Margin = new Thickness(28, 22, 28, 26) };
        all.Children.Add(new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
        all.Children.Add(field);
        all.Children.Add(buttons);
        Content = all;
    }

    private Button Key(string text, bool yes)
    {
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, yes ? Brushes.Black : Brushes.White);
        frame.SetValue(Border.PaddingProperty, new Thickness(yes ? 26 : 18, 6, yes ? 26 : 18, 8));
        frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var button = new Button { Content = text, IsDefault = yes, IsCancel = !yes, Foreground = yes ? Brushes.White : Brushes.Black, FontWeight = FontWeights.SemiBold, Template = new ControlTemplate(typeof(Button)) { VisualTree = frame } };
        if (yes) button.Click += (_, _) => DialogResult = true;
        return button;
    }
}
