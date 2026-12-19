using System.Diagnostics;

namespace Benne;

// Une réserve de fichiers qu'une appli sait refaire toute seule.
internal sealed class Reserve
{
    internal required string Name, Tone;
    internal string[] Folders = [], Programs = [];
    // Les fichiers temporaires : seulement ceux qui dorment depuis une semaine.
    internal bool Old;
    internal long Size;
    internal bool Busy => Programs.Length > 0 && Programs.Any(p => Process.GetProcessesByName(p).Length > 0);
}

internal static class Cache
{
    internal static string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    // Ce que les navigateurs, et les applis bâties dessus, appellent leurs caches. Jamais les mots de passe, l'historique ou les sessions.
    private static readonly string[] Web = ["Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GraphiteDawnCache", "GrShaderCache", "ShaderCache", "System Cache"];

    // Une liste précise : rien n'est deviné.
    internal static List<Reserve> All()
    {
        string L(string p) => Path.Combine(Local, p);
        string R(string p) => Path.Combine(Roaming, p);
        var all = new List<Reserve>
        {
            new() { Name = "Carte graphique", Tone = "#76B900", Folders = [L(@"NVIDIA\DXCache"), L(@"NVIDIA\GLCache"), L(@"AMD\DxCache"), L(@"AMD\DxcCache"), L(@"AMD\VkCache"), L(@"Intel\ShaderCache"), L("D3DSCache")] },
            Browser("Opera GX", "#FFFFFF", "opera", L(@"Opera Software\Opera GX Stable"), R(@"Opera Software\Opera GX Stable")),
            Browser("Opera", "#FFFFFF", "opera", L(@"Opera Software\Opera Stable"), R(@"Opera Software\Opera Stable")),
            Browser("Chrome", "#FFFFFF", "chrome", L(@"Google\Chrome\User Data")),
            Browser("Edge", "#FFFFFF", "msedge", L(@"Microsoft\Edge\User Data")),
            Browser("Brave", "#FFFFFF", "brave", L(@"BraveSoftware\Brave-Browser\User Data")),
            new() { Name = "Firefox", Tone = "#FFFFFF", Programs = ["firefox"], Folders = [.. Under(L(@"Mozilla\Firefox\Profiles")).Select(p => Path.Combine(p, "cache2"))] },
            new() { Name = "Spotify", Tone = "#1ED760", Programs = ["Spotify"], Folders = [L(@"Spotify\Data"), L(@"Spotify\Browser\Cache"), .. Under(L(@"Spotify\Browser")).SelectMany(p => Web.Select(w => Path.Combine(p, w)))] },
            // CapCut range aussi des brouillons et des voix dans son cache : on ne prend que ses aperçus.
            new() { Name = "CapCut", Tone = "#F2F2F2", Programs = ["CapCut"], Folders = [.. new[] { "frameThumbnail", "audioWave", "prerender", "segmentPrerenderCache", "VENetworkPlayer" }.Select(f => L(@"CapCut\User Data\Cache\" + f))] },
            new() { Name = "Roblox", Tone = "#335FFF", Programs = ["RobloxPlayerBeta", "RobloxStudioBeta", "RobloxPlayerInstaller", "RobloxStudioInstaller"], Folders = [L(@"Roblox\Downloads")] },
            Browser("Steam", "#2A6DB5", "steam", L(@"Steam\htmlcache")),
            Browser("Discord", "#FFFFFF", "Discord", R("discord")),
            new() { Name = "Temporaire", Tone = "#F0A030", Old = true, Folders = [L("Temp")] },
        };
        foreach (var r in all) r.Folders = [.. r.Folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Allowed)];
        return all;
    }

    private static Reserve Browser(string name, string tone, string program, params string[] roots) => new()
    {
        Name = name, Tone = tone, Programs = [program],
        Folders = [.. roots.SelectMany(r => Under(r).Prepend(r)).SelectMany(p => Web.Select(w => Path.Combine(p, w)))]
    };

    private static IEnumerable<string> Under(string folder) { try { return Directory.Exists(folder) ? Directory.GetDirectories(folder) : []; } catch { return []; } }

    // Toujours au fond des données des applis, et jamais par un raccourci de dossier qui mènerait ailleurs.
    internal static bool Allowed(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (!new[] { Local, Roaming }.Any(r => full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase))) return false;
        if (!Directory.Exists(full)) return false;
        for (var d = new DirectoryInfo(full); d is not null && d.FullName.Length > Math.Min(Local.Length, Roaming.Length); d = d.Parent)
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    private static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static IEnumerable<FileInfo> Files(Reserve r)
    {
        foreach (var folder in r.Folders)
        {
            var root = new DirectoryInfo(folder);
            if (!r.Old) { foreach (var f in root.EnumerateFiles("*", Deep)) yield return f; continue; }
            // Un dossier temporaire part en entier ou pas du tout : un seul fichier récent le protège.
            foreach (var f in root.EnumerateFiles("*", Flat)) if (Sleeps(f)) yield return f;
            foreach (var d in root.EnumerateDirectories("*", Flat))
            {
                // .NET y garde des morceaux d'applis ouvertes.
                if (d.Name.Equals(".net", StringComparison.OrdinalIgnoreCase)) continue;
                var inside = d.EnumerateFiles("*", Deep).ToList();
                if (inside.TrueForAll(Sleeps)) foreach (var f in inside) yield return f;
            }
        }
    }

    private static bool Sleeps(FileInfo f) => DateTime.UtcNow - (f.LastWriteTimeUtc > f.CreationTimeUtc ? f.LastWriteTimeUtc : f.CreationTimeUtc) > Week;

    internal static void Measure(Reserve r)
    {
        long size = 0;
        try { foreach (var f in Files(r)) try { size += f.Length; } catch { } } catch { }
        r.Size = size;
    }

    // Rend la place gagnée. Un fichier encore utilisé reste là.
    internal static long Empty(Reserve r)
    {
        if (r.Busy) return 0;
        long won = 0;
        var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Files(r).ToList())
            try
            {
                var size = f.Length;
                if (f.IsReadOnly) f.IsReadOnly = false;
                f.Delete();
                won += size;
                if (f.DirectoryName is { } d) touched.Add(d);
            }
            catch { }
        // Les dossiers devenus vides, en remontant, sans jamais enlever celui de départ.
        foreach (var d in touched)
            for (var up = new DirectoryInfo(d); up is not null && !r.Folders.Contains(up.FullName, StringComparer.OrdinalIgnoreCase) && r.Folders.Any(f => up.FullName.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)); up = up.Parent)
                try { up.Delete(); } catch { break; }
        Measure(r);
        return won;
    }
}
