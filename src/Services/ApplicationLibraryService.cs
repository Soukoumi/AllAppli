using System.Runtime.InteropServices;
using System.Windows.Media;
using AllAppli.Models;

namespace AllAppli.Services;

internal sealed record ShortcutInfo(string Target, string Arguments, string WorkingDirectory);

internal static class ApplicationLibraryService
{
    internal static LibraryScanResult Scan(LauncherSettings settings)
    {
        var items = new List<LauncherItem>();
        var notes = new List<string>();
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs")
        }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
        {
            IEnumerable<string> shortcuts;
            try
            {
                shortcuts = Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                });
            }
            catch (Exception ex) { notes.Add(ex.Message); continue; }

            foreach (var shortcut in shortcuts)
            {
                try
                {
                    var name = Path.GetFileNameWithoutExtension(shortcut);
                    if (ShouldSkip(name)) continue;
                    var info = ResolveShortcut(shortcut);
                    if (info is null || !File.Exists(info.Target) || !info.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    items.Add(new LauncherItem
                    {
                        Id = "app|" + info.Target.ToLowerInvariant(),
                        Name = name,
                        Source = "Menu Démarrer",
                        Kind = LauncherKind.Application,
                        LaunchTarget = info.Target,
                        LaunchArguments = info.Arguments,
                        WorkingDirectory = info.WorkingDirectory,
                        InstallPath = Path.GetDirectoryName(info.Target) ?? "",
                        Icon = IconService.FromFile(info.Target),
                        Accent = MakeBrush(Color.FromRgb(142, 169, 211))
                    });
                }
                catch { }
            }
        }

        items.AddRange(settings.CustomEntries.Where(entry => entry.Kind == LauncherKind.Application).Select(FromCustom));
        var unique = items.GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
            .OrderBy(item => !item.IsFavorite).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new(unique, notes);
    }

    internal static ShortcutInfo? ResolveShortcut(string path)
    {
        object? shell = null;
        object? shortcut = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;
            shell = Activator.CreateInstance(type);
            if (shell is null) return null;
            dynamic dynamicShell = shell;
            shortcut = dynamicShell.CreateShortcut(path);
            dynamic dynamicShortcut = shortcut;
            var target = Environment.ExpandEnvironmentVariables(Convert.ToString(dynamicShortcut.TargetPath) ?? "").Trim('"');
            var arguments = Convert.ToString(dynamicShortcut.Arguments) ?? "";
            var working = Convert.ToString(dynamicShortcut.WorkingDirectory) ?? "";
            if (working.Length == 0 && target.Length > 0) working = Path.GetDirectoryName(target) ?? "";
            return new ShortcutInfo(target, arguments, working);
        }
        catch { return null; }
        finally
        {
            if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static LauncherItem FromCustom(CustomLauncherEntry entry) => new()
    {
        Id = "custom|app|" + entry.LaunchTarget.ToLowerInvariant(),
        Name = entry.Name,
        Source = "Ajout manuel",
        Kind = LauncherKind.Application,
        LaunchTarget = entry.LaunchTarget,
        LaunchArguments = entry.LaunchArguments,
        WorkingDirectory = entry.WorkingDirectory,
        InstallPath = entry.WorkingDirectory,
        IsCustom = true,
        Icon = IconService.FromFile(entry.LaunchTarget),
        Accent = MakeBrush(Color.FromRgb(98, 230, 212))
    };

    private static bool ShouldSkip(string name)
    {
        var blocked = new[] { "uninstall", "désinstall", "desinstall", "unins", "setup", "installation" };
        return blocked.Any(word => name.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    private static Brush MakeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
