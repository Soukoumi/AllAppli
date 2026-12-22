using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Vitrine.Services;

namespace Vitrine;

// Le grand panneau d'un groupe. Il reste prêt, déjà dessiné hors de l'écran, et grandit depuis le petit groupe en fondu :
// à chaque instant on voit l'un ou l'autre, jamais un trou.
internal sealed class GroupPanel
{
    private static readonly Duration Grow = TimeSpan.FromMilliseconds(170), Fade = TimeSpan.FromMilliseconds(90);
    private readonly Window popup;
    private readonly WidgetWindow group;
    private readonly FrameworkElement back, content;
    private readonly ScaleTransform zoom = new(1, 1);
    private readonly TranslateTransform shift = new();
    private bool closing;

    // Pas tout à fait zéro : sinon Windows jette le dessin, et l'ouverture commence par une pause.
    private const double Unseen = 0.01;
    private const double Away = -30000;

    // Le contenu a changé pendant qu'il était ouvert.
    internal bool Stale { get; set; }

    internal bool IsOpen { get; private set; }
    internal Window Popup => popup;

    internal GroupPanel(WidgetWindow group, Window popup, FrameworkElement back, FrameworkElement content, double dpi)
    {
        (this.group, this.popup, this.back, this.content) = (group, popup, back, content);
        // Dessinés une seule fois, ombre comprise, puis juste étirés.
        back.CacheMode = new BitmapCache(dpi);
        content.CacheMode = new BitmapCache(dpi);
        // Étirement rapide pendant le mouvement ; à l'arrivée l'échelle vaut 1 et tout est net.
        RenderOptions.SetBitmapScalingMode(back, BitmapScalingMode.LowQuality);
        RenderOptions.SetBitmapScalingMode(content, BitmapScalingMode.LowQuality);
        back.RenderTransform = content.RenderTransform = new TransformGroup { Children = { zoom, shift } };
        back.Opacity = content.Opacity = Unseen;
        popup.ShowActivated = false;
        popup.WindowStartupLocation = WindowStartupLocation.Manual;
        popup.Left = Away;
        popup.Top = 0;
        popup.SourceInitialized += (_, _) => DesktopPin.HideFromAltTab(popup);
        popup.Deactivated += (_, _) => { if (IsOpen && !closing && Mouse.Captured is null) Close(); };
        popup.KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        popup.Show();
    }

    internal void Open(Rect from)
    {
        if (IsOpen) return;
        IsOpen = true;
        closing = false;
        var area = SystemParameters.WorkArea;
        popup.Left = Math.Clamp(from.X + from.Width / 2 - popup.ActualWidth / 2, area.Left, Math.Max(area.Left, area.Right - popup.ActualWidth));
        popup.Top = Math.Clamp(from.Y + from.Height / 2 - popup.ActualHeight / 2, area.Top, Math.Max(area.Top, area.Bottom - popup.ActualHeight));
        // Au départ, le panneau a exactement la place du petit groupe.
        var (width, height) = (popup.ActualWidth - 36, popup.ActualHeight - 36);
        zoom.ScaleX = Math.Min(1, from.Width / width);
        zoom.ScaleY = Math.Min(1, from.Height / height);
        shift.X = from.X - popup.Left - 18 * zoom.ScaleX;
        shift.Y = from.Y - popup.Top - 18 * zoom.ScaleY;
        popup.Activate();
        // L'animation part une fois la première image prête, sinon son début serait sauté.
        popup.Dispatcher.InvokeAsync(() =>
        {
            if (!IsOpen || closing) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Animate(zoom, ScaleTransform.ScaleXProperty, 1, Grow, ease);
            Animate(zoom, ScaleTransform.ScaleYProperty, 1, Grow, ease);
            Animate(shift, TranslateTransform.XProperty, 0, Grow, ease);
            Animate(shift, TranslateTransform.YProperty, 0, Grow, ease);
            Animate(back, UIElement.OpacityProperty, 1, Fade);
            Animate(content, UIElement.OpacityProperty, 1, Grow);
            // Le petit groupe ne s'efface qu'une fois recouvert.
            Animate(group, UIElement.OpacityProperty, 0, Fade, delay: Fade);
        }, DispatcherPriority.Loaded);
    }

    internal void Close()
    {
        if (!IsOpen || closing) return;
        closing = true;
        Animate(content, UIElement.OpacityProperty, 0, Fade);
        Animate(group, UIElement.OpacityProperty, 1, Fade);
        Animate(back, UIElement.OpacityProperty, 0, Fade, delay: Fade, then: CloseNow);
    }

    // Sans fondu : quand on sort une appli du groupe.
    internal void CloseNow()
    {
        if (!IsOpen) return;
        IsOpen = closing = false;
        // Rend la main à la fenêtre d'avant (touche Échap par exemple).
        var active = popup.IsActive;
        if (active) popup.Hide();
        popup.Left = Away;
        foreach (var (target, property) in new (IAnimatable, DependencyProperty)[]
        {
            (zoom, ScaleTransform.ScaleXProperty), (zoom, ScaleTransform.ScaleYProperty), (shift, TranslateTransform.XProperty), (shift, TranslateTransform.YProperty),
            (back, UIElement.OpacityProperty), (content, UIElement.OpacityProperty), (group, UIElement.OpacityProperty)
        }) target.BeginAnimation(property, null);
        (zoom.ScaleX, zoom.ScaleY, shift.X, shift.Y) = (1, 1, 0, 0);
        back.Opacity = content.Opacity = Unseen;
        group.Opacity = 1;
        if (active) popup.Show();
        if (Stale) Widgets.DropPanel(group);
        group.RestPanel();
    }

    internal void Dispose()
    {
        IsOpen = false;
        popup.Close();
    }

    private static void Animate(IAnimatable target, DependencyProperty property, double to, Duration duration, IEasingFunction? ease = null, Duration? delay = null, Action? then = null)
    {
        var animation = new DoubleAnimation(to, duration) { EasingFunction = ease, BeginTime = delay?.TimeSpan ?? TimeSpan.Zero };
        if (then is not null) animation.Completed += (_, _) => then();
        target.BeginAnimation(property, animation);
    }
}
