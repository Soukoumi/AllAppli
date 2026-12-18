using Microsoft.Win32;

namespace AllAppli.Services;

internal static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AllAppli";

    internal static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(ValueName) is string command && command.Contains(Environment.ProcessPath ?? "AllAppli", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    internal static void SetEnabled(bool enabled)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Impossible de déterminer l’emplacement d’AllAppli.");
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            ?? throw new InvalidOperationException("Windows refuse l’accès au démarrage automatique.");
        if (enabled) key.SetValue(ValueName, $"\"{executable}\" --autostart", RegistryValueKind.String);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
