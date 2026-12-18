using System.Text.Json;
using AllAppli.Models;

namespace AllAppli.Services;

internal static class Store
{
    internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllAppli");
    private static readonly string FilePath = Path.Combine(Folder, "widgets.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // Mode capture (outil de développement) : affiche les widgets hors écran, enregistre une image, ne sauvegarde rien.
    internal static readonly string? CaptureFolder = Environment.GetEnvironmentVariable("ALLAPPLI_CAPTURE");
    internal static bool Capture => !string.IsNullOrWhiteSpace(CaptureFolder);

    internal static WidgetBoard Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<WidgetBoard>(File.ReadAllText(FilePath)) ?? new WidgetBoard();
        }
        catch { }
        return new WidgetBoard();
    }

    internal static void Save(WidgetBoard board)
    {
        if (Capture) return;
        try
        {
            Directory.CreateDirectory(Folder);
            var temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(board, Options));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch { }
    }
}
