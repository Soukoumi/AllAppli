using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Benne;

// Les mots de la fenêtre, et les applis rangées de la vue Écran.
internal sealed partial class Fenetre
{
    private readonly Canvas cases = new();
    private readonly TextBlock total = new() { FontWeight = FontWeights.Bold, Foreground = Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly TextBlock info = new() { FontSize = 18, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, Margin = new(0, 36, 44, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private readonly StackPanel top = new() { Orientation = Orientation.Horizontal, Margin = new(44, 28, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new(44, 82, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Height = 40 };
    private readonly StackPanel choice = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly TextBlock tag = new() { Background = Brushes.White, Foreground = Brushes.Black, Padding = new(10, 3, 10, 5), FontSize = 15, IsHitTestVisible = false, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private string? note;

    internal static string Large(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.#}\u00a0Go" : bytes >= 1_000_000 ? $"{bytes / 1e6:0}\u00a0Mo" : $"{(bytes > 0 ? Math.Max(1, bytes / 1000) : 0)}\u00a0Ko";

    internal static string Ago(DateTime when)
    {
        var days = (DateTime.Today - when.Date).Days;
        return days <= 0 ? "aujourd’hui" : days == 1 ? "hier" : days < 31 ? $"il y a {days} jours" : days < 365 ? $"il y a {Math.Max(1, (int)(days / 30.4))} mois" : days < 730 ? "il y a un an" : $"il y a {days / 365} ans";
    }

    private void Say(string text) { note = text; Words(); }

    private enum Look { Title, TitleOn, Link, LinkOn, Strong, Danger }

    private static readonly ControlTemplate Bare = new(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };

    private static Button Word(string text, Look look, Action action)
    {
        var (box, title) = (look is Look.Strong or Look.Danger, look is Look.Title or Look.TitleOn);
        var words = new TextBlock { Text = text, FontSize = title ? 29 : 17, FontWeight = look == Look.Link ? FontWeights.Normal : FontWeights.SemiBold, Foreground = look == Look.Strong ? Brushes.Black : Brushes.White };
        if (look is Look.Link or Look.LinkOn) words.TextDecorations = [new TextDecoration(TextDecorationLocation.Underline, new Pen(look == Look.LinkOn ? Brushes.White : Soft, look == Look.LinkOn ? 2 : 1), 3, TextDecorationUnit.Pixel, TextDecorationUnit.Pixel)];
        var frame = new Border { Child = words, Background = look == Look.Strong ? Brushes.White : look == Look.Danger ? Red : Brushes.Transparent, Padding = box ? new(18, 5, 18, 8) : new(0, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
        var b = new Button { Template = Bare, Content = frame, Cursor = Cursors.Hand, Margin = new(0, 0, title ? 28 : 22, 0), Opacity = look == Look.Title ? 0.45 : 1 };
        b.MouseEnter += (_, _) => b.Opacity = look == Look.Title ? 0.8 : box ? 0.82 : 1;
        b.MouseLeave += (_, _) => b.Opacity = look == Look.Title ? 0.45 : 1;
        b.Click += (_, _) => action();
        return b;
    }

    private static string Many(int n, string one, string more) => $"{n} {(n > 1 ? more : one)}";
    private static string Called(Sorte s) => s switch { Sorte.Photos => "les photos", Sorte.Applis => "les applis", Sorte.Vidéos => "les vidéos", _ => "les autres fichiers" };

    private void Words()
    {
        top.Children.Clear();
        foreach (var (v, name) in new[] { (Vue.Corbeille, "Corbeille"), (Vue.Ecran, "Écran"), (Vue.Cache, "Cache") })
            top.Children.Add(Word(name, v == view ? Look.TitleOn : Look.Title, () => { (filter, note) = (null, null); _ = See(v); }));
        info.MaxWidth = Math.Max(200, Wide - 500);
        row.Children.Clear();
        total.Text = "";
        var usual = view == Vue.Corbeille ? BinWords() : view == Vue.Ecran ? ScreenWords() : CacheWords();
        info.Text = note ?? usual;
    }

    private void Add(string text, Look look, Action action) => row.Children.Add(Word(text, look, action));

    private string BinWords()
    {
        var list = Shown().ToList();
        if (asking)
        {
            row.Children.Add(new TextBlock { Text = filter is { } f ? $"Supprimer {Called(f)} ({list.Count}) pour de bon ?" : $"Supprimer {(list.Count > 1 ? $"les {list.Count} éléments" : "cet élément")} pour de bon ?", FontSize = 17, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 18, 2) });
            Add("Oui, supprimer", Look.Danger, () => _ = EmptyBin());
            Add("Non", Look.Link, () => { asking = false; Words(); });
        }
        else if (thrown.Count > 0)
        {
            Add("Tout", filter is null ? Look.LinkOn : Look.Link, () => Filter(null));
            foreach (var s in Enum.GetValues<Sorte>().Where(s => thrown.Exists(j => j.Sort == s))) Add(s.ToString(), filter == s ? Look.LinkOn : Look.Link, () => Filter(s));
            if (list.Count > 0) Add("Vider", Look.Strong, () => { LetGo(); asking = true; Words(); });
        }
        if (read && thrown.Count == 0) Huge("Vide");
        return !read ? "" : thrown.Count == 0 ? "Glisse un fichier sur la poubelle pour le jeter." : $"{Many(thrown.Count, "élément", "éléments")}, {Large(thrown.Sum(j => j.Size))}. {(list.Count > Most ? $"Voici les {Most} derniers. " : "")}Lance-les vers le haut pour les remettre à leur place.";
    }

    private void Filter(Sorte? s) { (filter, note) = (s, null); _ = See(Vue.Corbeille); }

    private string ScreenWords()
    {
        var (kept, asleep) = (icons.Count(i => i.Kept is not null), icons.Where(i => i.Kept is null && i.Asleep).ToList());
        if (asleep.Count > 0) Add(asleep.Count > 1 ? $"Faire tomber les {asleep.Count} qui ne servent pas" : "Faire tomber celle qui ne sert pas", Look.Strong, () => { note = null; _ = TakeOff(asleep); });
        if (kept > 0) Add("Tout remettre", Look.Link, () => { note = null; foreach (var b in fall.All.ToList()) PutBack(b); });
        return kept > 0 ? $"{Many(kept, "appli enlevée, gardée", "applis enlevées, gardées")} en bas. Clique dessus pour {(kept > 1 ? "les" : "la")} remettre." : "Clique sur une appli pour l’enlever de l’écran. Elle reste installée.";
    }

    private string CacheWords()
    {
        var sum = reserves.Sum(r => r.Size);
        Huge(Large(sum));
        if (sum >= Worth) Add("Tout vider", Look.Strong, () => _ = BurstAll());
        Add(config.Auto ? $"Se vide tout seul au-dessus de {config.Limit}\u00a0Go" : "Ne se vide jamais tout seul", config.Auto ? Look.LinkOn : Look.Link, () => { config.Auto = !config.Auto; save(); Words(); });
        if (config.Auto)
        {
            Add("Moins", Look.Link, () => Limit(-1));
            Add("Plus", Look.Link, () => Limit(1));
        }
        return sum < Worth ? "Tout est propre." : "Clique sur une balle pour la vider. Tes applis refont ces fichiers toutes seules.";
        void Limit(int by) { config.Limit = Math.Clamp(config.Limit + by, 2, 100); save(); Words(); }
    }

    private void Huge(string text) => (total.Text, total.FontSize, total.Margin) = (text, Math.Max(40, Math.Min(Wide * 0.19, High * 0.40)), new(0, High * 0.11, 0, 0));

    private void Choose(Jete j, Corps b, bool sure)
    {
        var folder = Path.GetFileName(Path.GetDirectoryName(j.From)) switch
        {
            "Desktop" => "Bureau", "Downloads" => "Téléchargements", "Pictures" => "Images", "Videos" => "Vidéos", "Music" => "Musique",
            "" or null => Path.GetPathRoot(j.From), var other => other
        };
        choice.Children.Clear();
        choice.Children.Add(new TextBlock { Text = j.Name, FontSize = 28, FontWeight = FontWeights.SemiBold, MaxWidth = Wide * 0.7, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
        choice.Children.Add(new TextBlock { Text = $"{Large(j.Size)}, jeté {Ago(j.When)}, venait de {folder}", Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 16, Margin = new(0, 3, 0, 16) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        buttons.Children.Add(Word("Remettre à sa place", Look.Strong, () => _ = Return(b)));
        // Deux clics pour une suppression sans retour.
        buttons.Children.Add(sure ? Word("Oui, supprimer pour de bon", Look.Danger, () => _ = Destroy(b)) : Word("Supprimer pour de bon", Look.Link, () => Choose(j, b, true)));
        ((FrameworkElement)buttons.Children[1]).Margin = default;
        choice.Children.Add(buttons);
    }

    // ——— Les applis de l'écran, rangées ———

    private sealed class Case
    {
        internal BitmapSource? Picture;
        internal double X, Y, Side;
        internal UIElement Full = null!, Hole = null!;
        internal void Set(bool there) => (Full.Visibility, Hole.Visibility) = there ? (Visibility.Visible, Visibility.Hidden) : (Visibility.Hidden, Visibility.Visible);
    }

    private void Arrange()
    {
        cases.Children.Clear();
        // Les plus oubliées d'abord ; sans date connue, après elles ; celles de tous les jours à la fin.
        icons = [.. icons.OrderBy(i => i.Last ?? DateTime.Now.AddDays(-59)).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
        var (k, across) = (1.0, 1);
        for (; k > 0.5; k -= 0.05)
        {
            across = Math.Max(1, (int)((Wide - 60) / (104 * k)));
            if (Math.Ceiling(icons.Count / (double)across) * 112 * k < High * 0.60) break;
        }
        var start = (Wide - Math.Min(across, icons.Count) * 104 * k) / 2;
        for (var n = 0; n < icons.Count; n++)
        {
            var (i, c, side, font) = (icons[n], places[icons[n]], 56 * k, Math.Max(0.85, k));
            (c.Side, c.X, c.Y) = (side, start + (n % across + 0.5) * 104 * k, 146 + n / across * 112 * k + side / 2);
            var gray = i.Asleep && c.Picture is { } p ? Images.Gray(p) : null;
            var picture = new Image { Source = gray ?? c.Picture, Width = side, Height = side, Opacity = gray is null ? 1 : 0.6 };
            var name = new TextBlock { Text = i.Name, FontSize = 13.5 * font, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new(0, 5, 0, 0) };
            var when = new TextBlock { Text = i.Last is { } l ? Ago(l).Replace("il y a ", "") : "date inconnue", FontSize = 13 * font, Foreground = Soft, TextAlignment = TextAlignment.Center };
            c.Full = new StackPanel { Children = { picture, name, when } };
            c.Hole = new System.Windows.Shapes.Rectangle { Width = side, Height = side, Stroke = Dash, StrokeThickness = 2, StrokeDashArray = [3, 3], VerticalAlignment = VerticalAlignment.Top };
            var block = new Grid { Width = 98 * k, Background = Brushes.Transparent, Cursor = Cursors.Hand, Children = { c.Hole, c.Full } };
            block.MouseEnter += (_, _) => (picture.Source, picture.Opacity, name.TextDecorations) = (c.Picture, 1, TextDecorations.Underline);
            block.MouseLeave += (_, _) => (picture.Source, picture.Opacity, name.TextDecorations) = (gray ?? c.Picture, gray is null ? 1 : 0.6, null);
            block.MouseLeftButtonUp += (_, _) => { if (i.Kept is null) { note = null; _ = TakeOff([i]); } };
            c.Set(i.Kept is null);
            Canvas.SetLeft(block, c.X - 49 * k);
            Canvas.SetTop(block, c.Y - side / 2);
            cases.Children.Add(block);
        }
    }
}
