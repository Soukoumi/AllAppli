using System.Text.Json;
using AllAppli.Models;

namespace AllAppli.Services;

internal static class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    internal static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllAppli");
    private static string SettingsPath => Path.Combine(DataFolder, "settings.json");

    internal static LauncherSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new LauncherSettings();
            var settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(SettingsPath), JsonOptions);
            return settings ?? new LauncherSettings();
        }
        catch
        {
            var backup = SettingsPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try { if (File.Exists(SettingsPath)) File.Copy(SettingsPath, backup); } catch { }
            return new LauncherSettings();
        }
    }

    internal static void Save(LauncherSettings settings)
    {
        Directory.CreateDirectory(DataFolder);
        var temporary = SettingsPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temporary, SettingsPath, overwrite: true);
    }
}
