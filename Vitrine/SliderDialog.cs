using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Vitrine;

// Des curseurs dont l'effet se voit tout de suite sur le widget.
internal static class SliderDialog
{
    internal static void Show(string title, (string Label, double Min, double Max, double Value, string Unit, Action<double> Set)[] sliders, Action changed, Action done)
    {
        var panel = new StackPanel { Margin = new Thickness(20), Width = 320 };
        // Regroupe les mouvements rapides : reconstruire un widget à chaque pixel le ferait saccader.
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        refresh.Tick += (_, _) => { refresh.Stop(); changed(); };
        foreach (var (label, min, max, value, unit, set) in sliders)
        {
            var text = new TextBlock { FontSize = 14, Text = $"{label} : {value:0}{unit}" };
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, Margin = new Thickness(0, 4, 0, 14), IsMoveToPointEnabled = true, SmallChange = 1, LargeChange = 5 };
            slider.ValueChanged += (_, e) =>
            {
                text.Text = $"{label} : {e.NewValue:0}{unit}";
                set(e.NewValue);
                if (!refresh.IsEnabled) refresh.Start();
            };
            panel.Children.Add(text);
            panel.Children.Add(slider);
        }
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(ok);
        var window = new Window
        {
            Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ShowInTaskbar = false
        };
        ok.Click += (_, _) => window.Close();
        window.Closed += (_, _) => { refresh.Stop(); changed(); done(); };
        window.Show();
        window.Activate();
    }
}
