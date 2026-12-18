using Microsoft.Win32;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AllAppli.Models;

namespace AllAppli.Services;

internal sealed record LibraryScanResult(List<LauncherItem> Items, List<string> Notes);
internal sealed record EpicInstall(string Id, string Directory, string Executable, string Namespace, string ItemId, string ArtifactId, List<string> ArtworkUrls);

internal static class GameLibraryService
{
    internal static LibraryScanResult Scan(LauncherSettings settings)
    {
        var items = new List<LauncherItem>();
        var notes = new List<string>();
        TryScan("Steam", () => items.AddRange(ScanSteam()), notes);
        TryScan("Epic", () => items.AddRange(ScanEpic()), notes);
        TryScan("GOG", () => items.AddRange(ScanGog()), notes);
        items.AddRange(settings.CustomEntries.Where(entry => entry.Kind == LauncherKind.Game).Select(FromCustom));

        var unique = items.GroupBy(item => NormalizeName(item.Name), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(item => item.IsCustom ? 1 : 0).First())
            .OrderBy(item => !item.IsFavorite).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new(unique, notes);
    }

    private static List<LauncherItem> ScanSteam()
    {
        var items = new List<LauncherItem>();
        var steam = SteamPath();
        if (string.IsNullOrWhiteSpace(steam) || !Directory.Exists(steam)) return items;
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        var libraryFile = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(libraryFile))
        {
            var text = File.ReadAllText(libraryFile);
            foreach (Match match in Regex.Matches(text, @"""path""\s+""(?<path>(?:\\.|[^""])+)"""))
                libraries.Add(UnescapeVdf(match.Groups["path"].Value));
            foreach (Match match in Regex.Matches(text, @"(?m)^\s*""\d+""\s+""(?<path>(?:\\.|[^""])+)""\s*$"))
                libraries.Add(UnescapeVdf(match.Groups["path"].Value));
        }

        foreach (var library in libraries.Where(Directory.Exists))
        {
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps)) continue;
            foreach (var manifest in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var text = File.ReadAllText(manifest);
                    var appId = VdfValue(text, "appid");
                    var name = VdfValue(text, "name");
                    var installDir = VdfValue(text, "installdir");
                    if (appId.Length == 0 || name.Length == 0) continue;
                    var install = installDir.Length > 0 ? Path.Combine(steamApps, "common", installDir) : "";
                    items.Add(new LauncherItem
                    {
                        Id = "steam|" + appId,
                        Name = name,
                        Source = "Steam",
                        Kind = LauncherKind.Game,
                        LaunchTarget = "steam://rungameid/" + appId,
                        InstallPath = install,
                        WorkingDirectory = install,
                        Artwork = SteamArtwork(steam, appId),
                        ArtworkUrls =
                        [
                            $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900.jpg",
                            $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg",
                            $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_hero.jpg"
                        ],
                        Accent = MakeBrush(Color.FromRgb(68, 190, 216))
                    });
                }
                catch { }
            }
        }
        return items;
    }

    private static string SteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var path = Convert.ToString(key?.GetValue("SteamPath")) ?? "";
            if (path.Length > 0) return path;
        }
        catch { }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(fallback) ? fallback : "";
    }

    private static BitmapSource? SteamArtwork(string steam, string appId)
    {
        var root = Path.Combine(steam, "appcache", "librarycache");
        var candidates = new[]
        {
            Path.Combine(root, appId, "library_600x900.jpg"),
            Path.Combine(root, appId, "header.jpg"),
            Path.Combine(root, appId, "library_hero.jpg"),
            Path.Combine(root, $"library_600x900_{appId}.jpg"),
            Path.Combine(root, $"header_{appId}.jpg"),
            Path.Combine(root, $"{appId}_600x900.jpg"),
            Path.Combine(root, $"{appId}_header.jpg")
        };
        return candidates.Select(path => IconService.FromArtwork(path)).FirstOrDefault(image => image is not null);
    }

    private static List<LauncherItem> ScanEpic()
    {
        var items = new List<LauncherItem>();
        items.AddRange(ScanEpicManifests());
        items.AddRange(ScanEpicJsonLines());
        return items;
    }

    private static List<LauncherItem> ScanEpicManifests()
    {
        var items = new List<LauncherItem>();
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        roots.Add(Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests"));
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher");
            var data = Convert.ToString(key?.GetValue("AppDataPath")) ?? "";
            if (data.Length > 0) roots.Add(Path.Combine(data, "Manifests"));
        }
        catch { }

        foreach (var root in roots.Where(Directory.Exists))
        foreach (var file in Directory.EnumerateFiles(root, "*.item", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file));
                var data = json.RootElement;
                if (JsonBool(data, "bIsIncompleteInstall")) continue;
                var name = JsonString(data, "DisplayName");
                var appName = JsonString(data, "AppName");
                if (name.Length == 0 || appName.Length == 0) continue;
                var install = JsonString(data, "InstallLocation");
                var executable = JsonString(data, "LaunchExecutable");
                var direct = executable.Length > 0 && install.Length > 0 ? Path.Combine(install, executable) : "";
                var target = EpicUri(appName, JsonString(data, "CatalogNamespace"), JsonString(data, "CatalogItemId"));
                if (target.Length == 0 && File.Exists(direct)) target = direct;
                if (target.Length == 0) continue;
                items.Add(new LauncherItem
                {
                    Id = "epic|" + appName,
                    Name = name,
                    Source = "Epic Games",
                    Kind = LauncherKind.Game,
                    LaunchTarget = target,
                    InstallPath = install,
                    WorkingDirectory = install,
                    ArtworkUrls = EpicArtworkUrls(data),
                    Accent = MakeBrush(Color.FromRgb(230, 181, 104))
                });
            }
            catch { }
        }
        return items;
    }

    private static List<LauncherItem> ScanEpicJsonLines()
    {
        var items = new List<LauncherItem>();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        files.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "com.epicgames.eglv2", "installations.jsonl"));
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Epic Games\EpicGamesLauncher");
            var data = Convert.ToString(key?.GetValue("AppDataPath")) ?? "";
            if (data.Length > 0) files.Add(Path.Combine(data, "installations.jsonl"));
        }
        catch { }

        foreach (var file in files.Where(File.Exists))
        {
            var installations = new Dictionary<string, EpicInstall>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var json = JsonDocument.Parse(line);
                    var data = json.RootElement;
                    if (!JsonBool(data, "complete")) continue;
                    var id = JsonString(data, "installationId");
                    var directory = JsonString(data, "dir");
                    var artifact = JsonString(data, "artifactId");
                    if (id.Length == 0 || directory.Length == 0 || artifact.Length == 0) continue;
                    installations[id] = new(id, directory, JsonString(data, "launchExecutable"),
                        JsonString(data, "namespace"), JsonString(data, "itemId"), artifact, EpicArtworkUrls(data));
                }
                catch { }
            }

            foreach (var install in installations.Values)
            {
                var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(install.Directory));
                if (string.IsNullOrWhiteSpace(name)) name = install.ArtifactId;
                var direct = install.Executable.Length > 0 ? Path.Combine(install.Directory, install.Executable) : "";
                var target = EpicUri(install.ArtifactId, install.Namespace, install.ItemId);
                if (target.Length == 0 && File.Exists(direct)) target = direct;
                if (target.Length == 0) continue;
                items.Add(new LauncherItem
                {
                    Id = "epic|" + install.Id,
                    Name = name,
                    Source = "Epic Games",
                    Kind = LauncherKind.Game,
                    LaunchTarget = target,
                    InstallPath = install.Directory,
                    WorkingDirectory = install.Directory,
                    ArtworkUrls = install.ArtworkUrls,
                    Accent = MakeBrush(Color.FromRgb(230, 181, 104))
                });
            }
        }
        return items;
    }

    private static List<LauncherItem> ScanGog()
    {
        var items = new List<LauncherItem>();
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var games = root.OpenSubKey(@"SOFTWARE\GOG.com\Games", writable: false);
                if (games is null) continue;
                foreach (var id in games.GetSubKeyNames())
                {
                    try
                    {
                        using var game = games.OpenSubKey(id);
                        var name = Convert.ToString(game?.GetValue("gameName")) ?? "";
                        var path = Convert.ToString(game?.GetValue("path")) ?? "";
                        var executable = Convert.ToString(game?.GetValue("exe")) ?? "";
                        if (name.Length == 0 || executable.Length == 0) continue;
                        var target = Path.IsPathRooted(executable) ? executable : Path.Combine(path, executable);
                        if (!File.Exists(target)) continue;
                        items.Add(new LauncherItem
                        {
                            Id = "gog|" + id,
                            Name = name,
                            Source = "GOG",
                            Kind = LauncherKind.Game,
                            LaunchTarget = target,
                            InstallPath = path,
                            WorkingDirectory = path,
                            Accent = MakeBrush(Color.FromRgb(216, 137, 203))
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }
        return items;
    }

    private static LauncherItem FromCustom(CustomLauncherEntry entry) => new()
    {
        Id = "custom|game|" + entry.LaunchTarget.ToLowerInvariant(),
        Name = entry.Name,
        Source = "Ajout manuel",
        Kind = LauncherKind.Game,
        LaunchTarget = entry.LaunchTarget,
        LaunchArguments = entry.LaunchArguments,
        WorkingDirectory = entry.WorkingDirectory,
        InstallPath = entry.WorkingDirectory,
        IsCustom = true,
        Icon = IconService.FromFile(entry.LaunchTarget),
        Accent = MakeBrush(Color.FromRgb(98, 230, 212))
    };

    private static string EpicUri(string appName, string catalogNamespace, string catalogItemId)
    {
        if (appName.Length == 0) return "";
        var id = catalogNamespace.Length > 0 && catalogItemId.Length > 0
            ? catalogNamespace + ":" + catalogItemId + ":" + appName
            : appName;
        return "com.epicgames.launcher://apps/" + Uri.EscapeDataString(id) + "?action=launch&silent=true";
    }

    private static List<string> EpicArtworkUrls(JsonElement data)
    {
        var urls = new List<string>();
        foreach (var property in new[] { "VaultThumbnailUrl", "headerImageUrl", "tileImageUrl", "footerImageUrl" })
        {
            var url = JsonString(data, property);
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) urls.Add(url);
        }
        return urls;
    }

    private static string VdfValue(string text, string key)
    {
        var match = Regex.Match(text, $@"""{Regex.Escape(key)}""\s+""(?<value>(?:\\.|[^""])*)""", RegexOptions.IgnoreCase);
        return match.Success ? UnescapeVdf(match.Groups["value"].Value) : "";
    }

    private static string UnescapeVdf(string value) => Regex.Replace(value, @"\\(.)", "$1");

    private static string NormalizeName(string name) => new(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string JsonString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static bool JsonBool(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static Brush MakeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static void TryScan(string source, Action scan, List<string> notes)
    {
        try { scan(); }
        catch (Exception ex) { notes.Add(source + " : " + ex.Message); }
    }
}
