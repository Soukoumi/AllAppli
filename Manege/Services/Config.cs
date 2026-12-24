using System.Text.Json;

namespace Manege.Services;

internal sealed class Usage
{
    public double Minutes { get; set; }
    public double Seen { get; set; }
}

internal sealed class Config
{
    // Les applis gardées dans la barre, même fermées. Null au premier lancement : on reprend celles de Windows.
    public List<string>? Pinned { get; set; }
    // Null tant qu'on n'a pas répondu à la question du premier lancement.
    public bool? Replace { get; set; }
    // Vrai quand c'est Manège qui a demandé à la barre de Windows de se cacher : il devra la remettre.
    public bool WindowsBarChanged { get; set; }
    // Couleurs choisies à la main ; null : celles du fond d'écran et de la pochette.
    public string? BarColor { get; set; }
    public string? WaveColor { get; set; }
    public string? WaveEnd { get; set; }
    // Le temps passé dans chaque appli, pour montrer les habituelles en premier. Ça reste sur ce PC.
    public Dictionary<string, Usage> Used { get; set; } = [];
    // Celles qu'on ne veut plus voir dans le menu.
    public List<string> Unwanted { get; set; } = [];
    // Les paroles de la chanson, dans la barre.
    public bool Lyrics { get; set; } = true;
    // Les paroles recalées à la main, par morceau.
    public Dictionary<string, List<double[]>> LyricFixes { get; set; } = [];
    public bool AutoUpdate { get; set; } = true;

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Manege");
    private static readonly string FilePath = Path.Combine(Folder, "manege.json");

    // Outil de développement : barre hors écran, rien n'est enregistré ni réglé.
    internal static readonly string? CaptureFolder = Environment.GetEnvironmentVariable("MANEGE_CAPTURE");
    internal static bool Capture => !string.IsNullOrWhiteSpace(CaptureFolder);

    internal static Config Load()
    {
        try { if (!Capture && File.Exists(FilePath)) return JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config(); }
        catch { }
        return new Config();
    }

    internal void Save()
    {
        if (Capture) return;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
        }
        catch { }
    }
}
