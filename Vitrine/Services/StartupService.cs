using Microsoft.Win32;

namespace Vitrine.Services;

internal static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Vitrine";
    private const string OldName = "AllAppli";

    private static string Command => $"\"{Environment.ProcessPath}\" --autostart";

    internal static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    // L'appli s'appelait AllAppli avant : on reprend son lancement au démarrage sous le nom Vitrine.
    internal static void MigrateOldEntry()
    {
        if (Store.Capture) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(OldName) is not null) SetEnabled(true);
    }

    internal static void SetEnabled(bool enabled)
    {
        if (Store.Capture) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.DeleteValue(OldName, throwOnMissingValue: false);
        if (enabled) key.SetValue(Name, Command);
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
