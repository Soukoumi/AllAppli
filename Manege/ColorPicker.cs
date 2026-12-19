using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Manege;

// La palette de Manège. Chaque couleur se voit tout de suite sur la barre ; Annuler remet comme avant.
internal sealed class ColorPicker : Window
{
    // Une chose à colorer : son nom, sa couleur actuelle, et quoi faire de la nouvelle (null = automatique). Shown : ce qu'on voit en ce moment.
    internal sealed record Part(string Name, string? Current, Action<string?> Set, Func<Color> Shown);

    private const double AreaWidth = 280, AreaHeight = 170, Knob = 20;
    private static readonly string[] Swatches =
    [
        "#FFFFFF", "#17131F", "#FF4D5E", "#FF8A3D", "#FFC76B", "#FFE45C", "#7ED957",
        "#22B573", "#27C2C0", "#3FA9F5", "#4F6BFF", "#8B5CFF", "#D45CFF", "#FF6FA5"
    ];
    private static readonly Brush Ink = Frozen("#FFFFFF"), Soft = Frozen("#BDB7BA"), Field = Frozen("#383236"), Line = Frozen("#554D52"), Main = Frozen("#FFFFFF");

    private readonly Part[] parts;
    private readonly string?[] chosen;
    private readonly Border area = new() { Width = AreaWidth, Height = AreaHeight, CornerRadius = new CornerRadius(14), Cursor = Cursors.Cross };
    private readonly Ellipse areaKnob = KnobOf(), hueKnob = KnobOf();
    private readonly TextBox hex = new()
    {
        Width = 96, Padding = new Thickness(8, 6, 8, 6), FontSize = 14, Background = Field, Foreground = Ink, BorderBrush = Line,
        CaretBrush = Ink, MaxLength = 7, VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly Border sample = new() { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), BorderBrush = Ink, BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 10, 0) };
    private readonly List<Border> tabs = [];
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private int part;
    private double hue, saturation, value;
    private bool typing, accepted;

    internal ColorPicker(string title, Part[] parts, Action changed, Action done)
    {
        this.parts = parts;
        chosen = parts.Select(p => p.Current).ToArray();
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        refresh.Tick += (_, _) => { refresh.Stop(); changed(); };

        var stack = new StackPanel { Width = AreaWidth };
        stack.Children.Add(new TextBlock { Text = title, Foreground = Ink, FontSize = 19, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 14) });
        if (parts.Length > 1) stack.Children.Add(Tabs());
        stack.Children.Add(Area());
        stack.Children.Add(HueBar());
        stack.Children.Add(Palette());
        stack.Children.Add(Values());
        stack.Children.Add(Buttons());
        Content = new Border
        {
            Background = Frozen("#201C1F"), BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(22),
            Margin = new Thickness(18), Child = stack, Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = 0.4 }
        };
        MouseLeftButtonDown += (_, e) => { if (!e.Handled) try { DragMove(); } catch (InvalidOperationException) { } };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Enter) { accepted = true; Close(); }
        };
        Closed += (_, _) =>
        {
            refresh.Stop();
            if (!accepted) foreach (var p in parts) p.Set(p.Current);
            done();
        };
        Select(0);
    }

    // Juste au-dessus de la barre, pour la voir changer.
    internal void ShowAbove(double bar)
    {
        SizeChanged += (_, _) =>
        {
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
            Top = Services.Config.Capture ? -5000 : Math.Max(0, SystemParameters.PrimaryScreenHeight - bar - ActualHeight);
        };
        Show();
        Activate();
    }

    private static Brush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static Ellipse KnobOf() => new()
    {
        Width = Knob, Height = Knob, Stroke = Brushes.White, StrokeThickness = 3, IsHitTestVisible = false,
        Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = 0.5 }
    };

    private UIElement Tabs()
    {
        var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        for (var i = 0; i < parts.Length; i++)
        {
            var index = i;
            var tab = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(4, 7, 4, 7), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = parts[i].Name, Foreground = Ink, FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }
            };
            OnTap(tab, () => Select(index));
            tabs.Add(tab);
            row.Children.Add(tab);
        }
        return new Border { Background = Field, CornerRadius = new CornerRadius(13), Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 14), Child = row };
    }

    private UIElement Area()
    {
        var canvas = new Canvas();
        canvas.Children.Add(areaKnob);
        area.Child = new Border
        {
            CornerRadius = area.CornerRadius, Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0),
            Child = new Border { CornerRadius = area.CornerRadius, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), Child = canvas }
        };
        OnSlide(area, p =>
        {
            saturation = p.X / AreaWidth;
            value = 1 - p.Y / AreaHeight;
            Apply();
        });
        return area;
    }

    private UIElement HueBar()
    {
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(FromHsv(i * 60 % 360, 1, 1), i / 6.0));
        var canvas = new Canvas { Width = AreaWidth, Height = Knob, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 14, 0, 14) };
        var bar = new Border { Width = AreaWidth, Height = 14, CornerRadius = new CornerRadius(7), Background = rainbow };
        Canvas.SetTop(bar, 3);
        canvas.Children.Add(bar);
        canvas.Children.Add(hueKnob);
        OnSlide(canvas, p =>
        {
            hue = Math.Min(359.9, p.X / AreaWidth * 360);
            // Depuis du gris, changer la teinte ne se verrait pas.
            if (saturation < 0.05) (saturation, value) = (0.7, Math.Max(value, 0.9));
            Apply();
        });
        return canvas;
    }

    private UIElement Palette()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7 };
        foreach (var color in Swatches)
        {
            var dot = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Frozen(color), BorderBrush = Line, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 10), Cursor = Cursors.Hand };
            dot.MouseEnter += (_, _) => dot.BorderBrush = Ink;
            dot.MouseLeave += (_, _) => dot.BorderBrush = Line;
            OnTap(dot, () => { Read(color); Apply(); });
            grid.Children.Add(dot);
        }
        return grid;
    }

    private UIElement Values()
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 18) };
        row.Children.Add(sample);
        row.Children.Add(hex);
        hex.TextChanged += (_, _) =>
        {
            if (typing || !Read(hex.Text)) return;
            Apply(fromText: true);
        };
        var reset = new TextBlock { Text = "Automatique", Foreground = Soft, FontSize = 13, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Transparent };
        reset.MouseEnter += (_, _) => reset.Foreground = Ink;
        reset.MouseLeave += (_, _) => reset.Foreground = Soft;
        OnTap(reset, () =>
        {
            chosen[part] = null;
            parts[part].Set(null);
            refresh.Start();
            Select(part);
        });
        row.Children.Add(reset);
        return row;
    }

    private UIElement Buttons()
    {
        var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        Border Button(string text, Brush back, Brush front, Thickness margin, Action action)
        {
            var button = new Border
            {
                Background = back, CornerRadius = new CornerRadius(12), Padding = new Thickness(0, 10, 0, 10), Margin = margin, Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, Foreground = front, FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }
            };
            button.MouseEnter += (_, _) => button.Opacity = 0.85;
            button.MouseLeave += (_, _) => button.Opacity = 1;
            OnTap(button, action);
            return button;
        }
        row.Children.Add(Button("Annuler", Field, Ink, new Thickness(0, 0, 5, 0), Close));
        row.Children.Add(Button("C’est bon", Main, Frozen("#201C1F"), new Thickness(5, 0, 0, 0), () => { accepted = true; Close(); }));
        return row;
    }

    private static void OnTap(UIElement element, Action action)
    {
        element.MouseLeftButtonDown += (_, e) => e.Handled = true;
        element.MouseLeftButtonUp += (_, e) => { e.Handled = true; action(); };
    }

    private static void OnSlide(FrameworkElement element, Action<Point> moved)
    {
        void Move(MouseEventArgs e)
        {
            var p = e.GetPosition(element);
            moved(new Point(Math.Clamp(p.X, 0, element.ActualWidth), Math.Clamp(p.Y, 0, element.ActualHeight)));
        }
        element.MouseLeftButtonDown += (_, e) => { e.Handled = true; element.CaptureMouse(); Move(e); };
        element.MouseMove += (_, e) => { if (element.IsMouseCaptured) Move(e); };
        element.MouseLeftButtonUp += (_, e) => { e.Handled = true; element.ReleaseMouseCapture(); };
    }

    private void Select(int index)
    {
        part = index;
        for (var i = 0; i < tabs.Count; i++) tabs[i].Background = i == index ? Line : Brushes.Transparent;
        var now = parts[index].Shown();
        Read(chosen[index] ?? $"#{now.R:X2}{now.G:X2}{now.B:X2}");
        Draw(false);
    }

    private void Apply(bool fromText = false)
    {
        var color = FromHsv(hue, saturation, value);
        chosen[part] = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        parts[part].Set(chosen[part]);
        Draw(fromText);
        if (!refresh.IsEnabled) refresh.Start();
    }

    private void Draw(bool fromText)
    {
        var color = FromHsv(hue, saturation, value);
        area.Background = new SolidColorBrush(FromHsv(hue, 1, 1));
        areaKnob.Fill = sample.Background = new SolidColorBrush(color);
        hueKnob.Fill = new SolidColorBrush(FromHsv(hue, 1, 1));
        Canvas.SetLeft(areaKnob, Math.Clamp(saturation * AreaWidth - Knob / 2, 0, AreaWidth - Knob));
        Canvas.SetTop(areaKnob, Math.Clamp((1 - value) * AreaHeight - Knob / 2, 0, AreaHeight - Knob));
        Canvas.SetLeft(hueKnob, Math.Clamp(hue / 360 * AreaWidth - Knob / 2, 0, AreaWidth - Knob));
        if (fromText) return;
        typing = true;
        hex.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        typing = false;
    }

    private bool Read(string text)
    {
        text = text.Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return false;
        double r = (rgb >> 16 & 255) / 255.0, g = (rgb >> 8 & 255) / 255.0, b = (rgb & 255) / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var delta = max - Math.Min(r, Math.Min(g, b));
        value = max;
        saturation = max == 0 ? 0 : delta / max;
        if (delta > 0)
            hue = (max == r ? (g - b) / delta + 6 : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4) * 60 % 360;
        return true;
    }

    private static Color FromHsv(double h, double s, double v)
    {
        double Channel(double n)
        {
            var k = (n + h / 60) % 6;
            return v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k)));
        }
        return Color.FromRgb((byte)Math.Round(Channel(5) * 255), (byte)Math.Round(Channel(3) * 255), (byte)Math.Round(Channel(1) * 255));
    }
}
