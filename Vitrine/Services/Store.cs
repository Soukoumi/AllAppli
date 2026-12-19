using System.Text.Json;
using Vitrine.Models;

namespace Vitrine.Services;

internal static class Store
{
    internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vitrine");
    private static readonly string OldFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllAppli", "widgets.json");
    private static readonly string FilePath = Path.Combine(Folder, "widgets.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // Mode capture (outil de développement) : affiche les widgets hors écran, enregistre une image, ne sauvegarde rien.
    internal static readonly string? CaptureFolder = Environment.GetEnvironmentVariable("VITRINE_CAPTURE");
    internal static bool Capture => !string.IsNullOrWhiteSpace(CaptureFolder);

    internal static WidgetBoard Load()
    {
        try
        {
            // Reprend les widgets créés quand l'appli s'appelait encore AllAppli.
            if (!File.Exists(FilePath) && File.Exists(OldFile) && !Capture)
            {
                Directory.CreateDirectory(Folder);
                File.Copy(OldFile, FilePath);
            }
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
