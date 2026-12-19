using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Jaquette;

internal sealed class Jeu
{
    internal required string Id, Name, Launch;
    // Où vit le programme du jeu : c'est ce qui permet de savoir qu'il est ouvert.
    internal string? Folder, Exe;
    internal string? Cover, Hero;
    // D'où tirer un logo quand aucune image n'existe.
    internal string? Icon;
    // Le temps et la date déjà notés sur ce PC.
    internal double? Minutes;
    internal DateTime? Last;
    internal bool Java;

    internal bool Owns(string exe, string title) => Java
        ? Path.GetFileName(exe).StartsWith("java", StringComparison.OrdinalIgnoreCase) && title.StartsWith("Minecraft", StringComparison.Ordinal)
        : Folder is not null && exe.StartsWith(Folder + "\\", StringComparison.OrdinalIgnoreCase) && (Exe is null || Path.GetFileName(exe).Equals(Exe, StringComparison.OrdinalIgnoreCase))
          && !Regex.IsMatch(Path.GetFileName(exe), "crash|report|unins|setup", RegexOptions.IgnoreCase);
}

// Cherche les jeux installés chez chaque lanceur. Tout est lu sur ce PC, rien ne passe par Internet.
internal static class Jeux
{
    internal static List<Jeu> Find()
    {
        var usage = Usage();
        var all = new List<Jeu>();
        // Un lanceur abîmé n'empêche pas de voir les autres.
        foreach (var source in new Func<List<(string, double, DateTime?)>, IEnumerable<Jeu>>[] { Steam, Hoyo, Epic, Gog, Roblox, Store })
            try { all.AddRange(source(usage)); } catch { }
        return all.DistinctBy(j => j.Id).ToList();
    }

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    // Le compteur de Windows : minutes passées et dernière ouverture de chaque programme.
    private static List<(string Path, double Minutes, DateTime? Last)> Usage()
    {
        var found = new List<(string, double, DateTime?)>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist");
            foreach (var id in root?.GetSubKeyNames() ?? [])
            {
                using var key = root!.OpenSubKey(id + @"\Count");
                foreach (var name in key?.GetValueNames() ?? [])
                {
                    if (key!.GetValue(name) is not byte[] { Length: >= 68 } b) continue;
                    // Windows décale les lettres de treize places.
                    var path = new string(name.Select(c => char.IsAsciiLetterUpper(c) ? (char)('A' + (c - 'A' + 13) % 26) : char.IsAsciiLetterLower(c) ? (char)('a' + (c - 'a' + 13) % 26) : c).ToArray());
                    var last = BitConverter.ToInt64(b, 60);
                    found.Add((path, BitConverter.ToInt32(b, 12) / 60000.0, last > 0 ? DateTime.FromFileTime(last) : null));
                }
            }
        }
        catch { }
        return found;
    }

    private static (double? Minutes, DateTime? Last) Seen(List<(string Path, double Minutes, DateTime? Last)> usage, Func<string, bool> mine)
    {
        var all = usage.Where(u => mine(u.Path)).ToList();
        var minutes = all.Sum(u => u.Minutes);
        return (minutes >= 1 ? minutes : null, all.Max(u => u.Last));
    }

    // Le même nom, sans tenir compte des espaces et de la ponctuation.
    private static string Plain(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static DateTime? Later(DateTime? a, DateTime? b) => a is null ? b : b is null || a > b ? a : b;

    // ——— Steam ———

    private static string Field(string text, string name) => Regex.Match(text, $"\"{name}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase).Groups[1].Value;

    private static IEnumerable<Jeu> Steam(List<(string, double, DateTime?)> usage)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (key?.GetValue("SteamPath") is not string path) return [];
        var root = Path.GetFullPath(path);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        var index = Path.Combine(root, @"steamapps\libraryfolders.vdf");
        if (File.Exists(index))
            foreach (Match m in Regex.Matches(File.ReadAllText(index), "\"path\"\\s+\"([^\"]+)\"")) folders.Add(Path.GetFullPath(m.Groups[1].Value.Replace(@"\\", @"\")));
        var accounts = new List<string>();
        if (Directory.Exists(Path.Combine(root, "userdata")))
            foreach (var account in Directory.GetDirectories(Path.Combine(root, "userdata")))
            {
                var file = Path.Combine(account, @"config\localconfig.vdf");
                try { if (File.Exists(file)) accounts.Add(ReadShared(file)); } catch { }
            }
        var games = new List<Jeu>();
        foreach (var folder in folders.Where(f => Directory.Exists(Path.Combine(f, "steamapps"))))
            foreach (var file in Directory.GetFiles(Path.Combine(folder, "steamapps"), "appmanifest_*.acf"))
            {
                var text = ReadShared(file);
                var (id, name, home) = (Field(text, "appid"), Field(text, "name"), Field(text, "installdir"));
                // Les outils de Steam et le fond d'écran animé ne sont pas des jeux.
                if (id.Length == 0 || name.Length == 0 || (int.TryParse(Field(text, "StateFlags"), out var flags) && (flags & 4) == 0)
                    || Regex.IsMatch(name, @"Redistributable|^Proton|Steam Linux|SteamVR|Wallpaper Engine|Soundtrack|Dedicated Server|^OBS Studio|^Blender$|^Aseprite$|RPG Maker|3DMark", RegexOptions.IgnoreCase)) continue;
                double? minutes = null;
                DateTime? last = null;
                foreach (var account in accounts)
                    foreach (Match m in Regex.Matches(account, $"\"{id}\"\\s*\\{{([^{{}}]*)"))
                    {
                        if (double.TryParse(Field(m.Groups[1].Value, "Playtime"), out var played) && played >= 1) minutes = Math.Max(minutes ?? 0, played);
                        if (long.TryParse(Field(m.Groups[1].Value, "LastPlayed"), out var when) && when > 86400) last = Later(last, DateTimeOffset.FromUnixTimeSeconds(when).LocalDateTime);
                    }
                if (id == "105600") minutes ??= Terraria();
                minutes ??= Seen(usage, p => p.Contains($@"\steamapps\common\{home}\", StringComparison.OrdinalIgnoreCase)).Minutes;
                var art = Path.Combine(root, "appcache", "librarycache");
                string? Art(params string[] names)
                {
                    foreach (var n in names)
                    {
                        if (Directory.Exists(Path.Combine(art, id)) && Directory.EnumerateFiles(Path.Combine(art, id), n, SearchOption.AllDirectories).FirstOrDefault() is { } found) return found;
                        if (File.Exists(Path.Combine(art, $"{id}_{n}"))) return Path.Combine(art, $"{id}_{n}");
                    }
                    return null;
                }
                games.Add(new Jeu
                {
                    Id = "steam:" + id, Name = name, Launch = "steam://rungameid/" + id, Folder = Path.Combine(folder, "steamapps", "common", home),
                    Cover = Art("library_600x900.jpg", "library_capsule.jpg"), Hero = Art("library_hero.jpg"), Minutes = minutes, Last = last
                });
            }
        return games;
    }

    private static string ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Terraria note le temps de chaque personnage dans sa sauvegarde, chiffrée avec une clé connue de tous.
    private static double? Terraria()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Terraria\Players");
        if (!Directory.Exists(folder)) return null;
        var total = 0.0;
        using var aes = Aes.Create();
        aes.Key = Encoding.Unicode.GetBytes("h3y_gUyZ");
        foreach (var file in Directory.GetFiles(folder, "*.plr"))
            try
            {
                using var reader = new BinaryReader(new MemoryStream(aes.DecryptCbc(File.ReadAllBytes(file), aes.Key, PaddingMode.None)));
                if (reader.ReadInt32() < 138) continue;
                reader.ReadBytes(20);
                reader.ReadString();
                reader.ReadByte();
                var minutes = TimeSpan.FromTicks(reader.ReadInt64()).TotalMinutes;
                if (minutes is > 0 and < 5_000_000) total += minutes;
            }
            catch { }
        return total >= 1 ? total : null;
    }

    // ——— HoYoPlay ———

    private static IEnumerable<Jeu> Hoyo(List<(string, double, DateTime?)> usage)
    {
        var games = new List<Jeu>();
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Cognosphere\HYP");
        foreach (var version in root?.GetSubKeyNames() ?? [])
        {
            using var list = root!.OpenSubKey(version);
            foreach (var biz in list!.GetSubKeyNames())
            {
                using var key = list.OpenSubKey(biz);
                if (key?.GetValue("GameInstallPath") is not string { Length: > 0 } folder) continue;
                (string Name, string Exe)? known = biz.Split('_')[0] switch
                {
                    "hkrpg" => ("Honkai: Star Rail", "StarRail.exe"), "hk4e" => ("Genshin Impact", "GenshinImpact.exe"),
                    "nap" => ("Zenless Zone Zero", "ZenlessZoneZero.exe"), "bh3" => ("Honkai Impact 3rd", "BH3.exe"), _ => null
                };
                if (known is not { } game || !File.Exists(Path.Combine(folder, game.Exe))) continue;
                var (minutes, _) = Seen(usage, p => p.EndsWith($@"\{Path.GetFileName(folder)}\{game.Exe}", StringComparison.OrdinalIgnoreCase));
                var (_, last) = Seen(usage, p => p.EndsWith(game.Exe, StringComparison.OrdinalIgnoreCase) || p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && Plain(Path.GetFileNameWithoutExtension(p)) == Plain(game.Name));
                games.Add(new Jeu { Id = "hoyo:" + biz, Name = game.Name, Launch = Path.Combine(folder, game.Exe), Folder = folder, Exe = game.Exe, Icon = Path.Combine(folder, game.Exe), Minutes = minutes, Last = last });
            }
        }
        return games;
    }

    // ——— Epic et GOG ———

    private static IEnumerable<Jeu> Epic(List<(string, double, DateTime?)> usage)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.GetFiles(folder, "*.item"))
        {
            Jeu? game = null;
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file));
                string Get(string name) => json.RootElement.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
                var (app, home, exe) = (Get("AppName"), Get("InstallLocation").Replace('/', '\\').TrimEnd('\\'), Get("LaunchExecutable").Replace('/', '\\'));
                // Un contenu en plus d'un jeu renvoie au jeu lui-même.
                if (app.Length > 0 && exe.Length > 0 && Directory.Exists(home) && (Get("MainGameAppName").Length == 0 || Get("MainGameAppName") == app))
                {
                    var (minutes, last) = Seen(usage, p => p.EndsWith($@"\{Path.GetFileName(home)}\{exe}", StringComparison.OrdinalIgnoreCase));
                    game = new Jeu { Id = "epic:" + app, Name = Get("DisplayName"), Launch = $"com.epicgames.launcher://apps/{app}?action=launch&silent=true", Folder = home, Icon = Path.Combine(home, exe), Minutes = minutes, Last = last };
                }
            }
            catch { }
            if (game is not null) yield return game;
        }
    }

    private static IEnumerable<Jeu> Gog(List<(string, double, DateTime?)> usage)
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var key = root!.OpenSubKey(id);
            if (key?.GetValue("gameName") is not string name || key.GetValue("exe") is not string exe || key.GetValue("path") is not string home || !File.Exists(exe) || key.GetValue("dependsOn") is string { Length: > 0 }) continue;
            var (minutes, last) = Seen(usage, p => p.EndsWith($@"\{Path.GetFileName(home.TrimEnd('\\'))}\{Path.GetFileName(exe)}", StringComparison.OrdinalIgnoreCase));
            yield return new Jeu { Id = "gog:" + id, Name = name, Launch = exe, Folder = home.TrimEnd('\\'), Icon = exe, Minutes = minutes, Last = last };
        }
    }

    // ——— Roblox ———

    private static IEnumerable<Jeu> Roblox(List<(string, double, DateTime?)> usage)
    {
        const string Player = "RobloxPlayerBeta.exe";
        var folder = Path.Combine(Local, @"Roblox\Versions");
        if (!Directory.Exists(folder)) yield break;
        var exe = Directory.GetDirectories(folder).Select(d => Path.Combine(d, Player)).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (exe is null) yield break;
        // Roblox change de dossier à chaque mise à jour : on additionne tout.
        var (minutes, last) = Seen(usage, p => p.EndsWith(Player, StringComparison.OrdinalIgnoreCase));
        var link = Path.Combine(Roaming, @"Microsoft\Windows\Start Menu\Programs\Roblox\Roblox Player.lnk");
        yield return new Jeu { Id = "roblox", Name = "Roblox", Launch = File.Exists(link) ? link : exe, Folder = folder, Exe = Player, Icon = exe, Minutes = minutes, Last = last };
    }

    // ——— Le Microsoft Store : chaque jeu y pose un fichier qui dit qu'il en est un ———

    private static IEnumerable<Jeu> Store(List<(string, double, DateTime?)> usage)
    {
        var games = new List<Jeu>();
        foreach (var package in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(""))
            try
            {
                if (package.IsFramework || package.IsResourcePackage || package.InstalledLocation?.Path is not { } folder || !File.Exists(Path.Combine(folder, "MicrosoftGame.config"))) continue;
                var name = package.Id.Name;
                // Minecraft Java passe par son lanceur, vu plus bas.
                if (Regex.IsMatch(name, "Gaming(Services|App|Overlay)|MinecraftJavaEdition")) continue;
                var app = package.GetAppListEntries().FirstOrDefault();
                if (app is null) continue;
                var launch = @"shell:AppsFolder\" + app.AppUserModelId;
                if (name == "Microsoft.4297127D64EC6")
                {
                    var (played, when) = Java();
                    games.Add(new Jeu { Id = "java", Name = "Minecraft Java", Launch = launch, Icon = launch, Java = true, Minutes = played, Last = when });
                    continue;
                }
                var (minutes, last) = Seen(usage, p => p.StartsWith(package.Id.FamilyName + "!", StringComparison.OrdinalIgnoreCase) || p.Contains($@"\{name}_", StringComparison.OrdinalIgnoreCase));
                games.Add(new Jeu { Id = "store:" + name, Name = app.DisplayInfo.DisplayName, Launch = launch, Folder = folder, Icon = launch, Minutes = minutes, Last = last });
            }
            catch { }
        return games;
    }

    // Chaque monde de Minecraft Java note le temps passé dedans.
    private static (double?, DateTime?) Java()
    {
        var homes = new List<string> { Path.Combine(Roaming, ".minecraft") };
        var others = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"curseforge\minecraft\Instances");
        if (Directory.Exists(others)) homes.AddRange(Directory.GetDirectories(others));
        var (total, last) = (0.0, (DateTime?)null);
        foreach (var saves in homes.Select(h => Path.Combine(h, "saves")).Where(Directory.Exists))
            foreach (var world in Directory.GetDirectories(saves))
                foreach (var stats in new[] { Path.Combine(world, "stats"), Path.Combine(world, @"players\stats") }.Where(Directory.Exists))
                    foreach (var file in Directory.GetFiles(stats, "*.json"))
                        try
                        {
                            using var json = JsonDocument.Parse(File.ReadAllText(file));
                            var custom = json.RootElement.GetProperty("stats").GetProperty("minecraft:custom");
                            // Vingt battements par seconde.
                            if (custom.TryGetProperty("minecraft:play_time", out var ticks) || custom.TryGetProperty("minecraft:play_one_minute", out ticks)) total += ticks.GetDouble() / 1200;
                            last = Later(last, File.GetLastWriteTime(file));
                        }
                        catch { }
        return (total >= 1 ? total : null, last);
    }

    internal static bool Open(string target, string? folder = null, string arguments = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(target, arguments) { UseShellExecute = true, WorkingDirectory = folder ?? (File.Exists(target) ? Path.GetDirectoryName(target)! : "") })?.Dispose();
            return true;
        }
        catch { return false; }
    }
}
