using System.Diagnostics;
using AllAppli.Models;

namespace AllAppli.Services;

internal static class LaunchService
{
    internal static Process? Launch(LauncherItem item)
    {
        if (string.IsNullOrWhiteSpace(item.LaunchTarget)) throw new InvalidOperationException("Aucune cible de lancement n’est enregistrée.");
        var isUri = item.LaunchTarget.Contains("://", StringComparison.Ordinal);
        if (!isUri && !File.Exists(item.LaunchTarget))
            throw new FileNotFoundException("Le fichier de lancement est introuvable. Re-scanne la bibliothèque ou retire puis rajoute cet élément.", item.LaunchTarget);
        var startInfo = new ProcessStartInfo
        {
            FileName = item.LaunchTarget,
            Arguments = item.LaunchArguments,
            UseShellExecute = true
        };
        if (!string.IsNullOrWhiteSpace(item.WorkingDirectory) && Directory.Exists(item.WorkingDirectory))
            startInfo.WorkingDirectory = item.WorkingDirectory;
        return Process.Start(startInfo);
    }

    internal static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{path}\"", UseShellExecute = true });
    }
}
