using System.Diagnostics;
using Microsoft.Win32;
using AllAppli.Models;

namespace AllAppli.Services;

internal static class ShellService
{
    private const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string ShellValue = "Shell";

    private static string ExecutablePath => Environment.ProcessPath
        ?? throw new InvalidOperationException("Impossible de déterminer l’emplacement d’AllAppli.");

    private static string ShellCommand => $"\"{ExecutablePath}\" --shell";

    internal static bool IsConfigured()
    {
        using var key = Registry.CurrentUser.OpenSubKey(WinlogonKey, writable: false);
        return IsAllAppliCommand(ReadShell(key));
    }

    internal static void Synchronize(LauncherSettings settings)
    {
        var configured = IsConfigured();
        if (!configured && settings.PcShellEnabled)
        {
            Restore(settings);
            return;
        }
        if (!configured) return;

        settings.ShellBackup ??= new ShellBackup { AutoStart = settings.AutoStart };
        settings.PcShellEnabled = true;
        settings.AutoStart = false;
        StartupService.SetEnabled(false);
        RefreshExecutablePath();
        SettingsService.Save(settings);
    }

    internal static void Enable(LauncherSettings settings)
    {
        if (IsConfigured())
        {
            Synchronize(settings);
            return;
        }

        var executable = ExecutablePath;
        if (!File.Exists(executable))
            throw new InvalidOperationException("L’exécutable AllAppli est introuvable. Replace-le dans un dossier stable puis réessaie.");

        using var key = Registry.CurrentUser.CreateSubKey(WinlogonKey, writable: true)
            ?? throw new InvalidOperationException("Windows refuse l’accès à la configuration du shell utilisateur.");
        var rawPrevious = key.GetValue(ShellValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (rawPrevious is not null and not string)
            throw new InvalidOperationException("La valeur Shell existante n’est pas textuelle ; elle n’a pas été modifiée.");
        var previous = rawPrevious as string;
        var backup = new ShellBackup
        {
            ValueExists = previous is not null,
            Value = previous,
            ValueKind = previous is null ? (int)RegistryValueKind.String : (int)key.GetValueKind(ShellValue),
            AutoStart = StartupService.IsEnabled()
        };
        settings.ShellBackup = backup;
        settings.PcShellEnabled = false;
        SettingsService.Save(settings);

        try
        {
            key.SetValue(ShellValue, ShellCommand, RegistryValueKind.String);
            StartupService.SetEnabled(false);
            settings.PcShellEnabled = true;
            settings.AutoStart = false;
            SettingsService.Save(settings);
        }
        catch
        {
            try { RestoreValue(key, backup); } catch { }
            try { StartupService.SetEnabled(backup.AutoStart); } catch { }
            settings.PcShellEnabled = false;
            settings.AutoStart = backup.AutoStart;
            settings.ShellBackup = null;
            try { SettingsService.Save(settings); } catch { }
            throw;
        }
    }

    internal static void Restore(LauncherSettings settings)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(WinlogonKey, writable: true))
        {
            if (key is not null && IsAllAppliCommand(ReadShell(key)))
                RestoreValue(key, settings.ShellBackup);
        }

        var autoStart = settings.ShellBackup?.AutoStart ?? settings.AutoStart;
        StartupService.SetEnabled(autoStart);
        settings.AutoStart = autoStart;
        settings.PcShellEnabled = false;
        settings.ShellBackup = null;
        SettingsService.Save(settings);
    }

    internal static void StartWindowsExplorer()
    {
        var windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var explorer = Path.Combine(windowsFolder, "explorer.exe");
        if (!File.Exists(explorer))
            throw new FileNotFoundException("L’explorateur Windows est introuvable.", explorer);
        _ = Process.Start(new ProcessStartInfo(explorer)
        {
            UseShellExecute = true,
            WorkingDirectory = windowsFolder
        }) ?? throw new InvalidOperationException("Windows n’a pas pu ouvrir le bureau.");
    }

    private static void RefreshExecutablePath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(WinlogonKey, writable: true);
        if (key is null || !IsAllAppliCommand(ReadShell(key))) return;
        var current = ReadShell(key);
        if (!string.Equals(current, ShellCommand, StringComparison.OrdinalIgnoreCase))
            key.SetValue(ShellValue, ShellCommand, RegistryValueKind.String);
    }

    private static string? ReadShell(RegistryKey? key) =>
        key?.GetValue(ShellValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;

    private static bool IsAllAppliCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        var executableName = Path.GetFileName(Environment.ProcessPath) ?? "AllAppli.exe";
        return command.Contains("--shell", StringComparison.OrdinalIgnoreCase)
            && command.Contains(executableName, StringComparison.OrdinalIgnoreCase);
    }

    private static void RestoreValue(RegistryKey key, ShellBackup? backup)
    {
        if (backup?.ValueExists == true && backup.Value is not null)
        {
            var kind = Enum.IsDefined(typeof(RegistryValueKind), backup.ValueKind)
                ? (RegistryValueKind)backup.ValueKind
                : RegistryValueKind.String;
            key.SetValue(ShellValue, backup.Value, kind);
        }
        else key.DeleteValue(ShellValue, throwOnMissingValue: false);
    }
}
