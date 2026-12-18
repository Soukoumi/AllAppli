using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AllAppli.Models;

public enum LauncherKind { Game, Application }

public sealed class LauncherItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string LaunchTarget { get; init; }
    public string LaunchArguments { get; init; } = "";
    public string WorkingDirectory { get; init; } = "";
    public string InstallPath { get; init; } = "";
    public required string Source { get; init; }
    public required LauncherKind Kind { get; init; }
    public bool IsCustom { get; init; }
    public bool IsFavorite { get; set; }
    public BitmapSource? Artwork { get; set; }
    public BitmapSource? Icon { get; init; }
    public List<string> ArtworkUrls { get; init; } = [];
    public bool UsesCustomArtwork { get; set; }
    public Brush Accent { get; init; } = Brushes.SlateBlue;

    public string Initials
    {
        get
        {
            var words = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return words.Length switch
            {
                0 => "?",
                1 => words[0][..Math.Min(2, words[0].Length)].ToUpperInvariant(),
                _ => string.Concat(words[0][0], words[1][0]).ToUpperInvariant()
            };
        }
    }

    public string FavoriteLabel => IsFavorite ? "★ Favori" : "☆ Ajouter aux favoris";
    public string KindLabel => Kind == LauncherKind.Game ? "JEU" : "APPLICATION";
}
