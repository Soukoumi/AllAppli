using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace Commun;

// Au démarrage, cherche une version publiée plus récente sur GitHub et prend sa place.
internal static class UpdateService
{
    internal const string Argument = "--maj";
    private const string Releases = "https://api.github.com/repos/Soukoumi/AllAppli/releases?per_page=100";
    private const string Downloads = "https://github.com/Soukoumi/AllAppli/releases/download/";
    private static readonly string Tag = Soi.Name + "-v";
    private static readonly string FileName = Soi.Name + ".exe";

    internal static Version Current => Normalize(typeof(UpdateService).Assembly.GetName().Version ?? new Version(1, 0, 0));

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    // Efface l'ancienne version, gardée le temps du remplacement.
    internal static void CleanUp()
    {
        if (Environment.ProcessPath is not { } exe) return;
        try { File.Delete(exe + ".old"); } catch { }
        try { File.Delete(exe + ".new"); } catch { }
    }

    // Vrai si la nouvelle version est lancée : celle-ci doit alors se fermer.
    internal static async Task<bool> RunAsync()
    {
        // Pendant le développement, l'appli n'est pas en un seul fichier : on n'y touche pas.
        if (Soi.Capture || Environment.ProcessPath is not { } exe || File.Exists(Path.ChangeExtension(exe, ".dll"))) return false;
        // Au démarrage du PC, Internet met parfois un moment à arriver.
        foreach (var wait in new[] { 10, 60, 300 })
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
            try { return await TryAsync(exe); }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }
            catch { return false; }
        }
        return false;
    }

    private static async Task<bool> TryAsync(string exe)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AllAppli");
        using var list = JsonDocument.Parse(await http.GetStringAsync(Releases));
        if (Latest(list.RootElement) is not { } found || found.Version <= Current) return false;

        var fresh = exe + ".new";
        await using (var source = await http.GetStreamAsync(found.Url))
        await using (var file = File.Create(fresh))
            await source.CopyToAsync(file);
        // L'empreinte donnée par GitHub garantit que le fichier est entier et que c'est bien le bon.
        string hash;
        await using (var file = File.OpenRead(fresh)) hash = Convert.ToHexString(await SHA256.HashDataAsync(file));
        if (!hash.Equals(found.Hash, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(fresh);
            return false;
        }

        // Windows interdit d'écraser un programme ouvert, mais pas de le renommer.
        var old = exe + ".old";
        File.Delete(old);
        File.Move(exe, old);
        try
        {
            File.Move(fresh, exe);
            Process.Start(new ProcessStartInfo(exe, $"--autostart {Argument}") { UseShellExecute = false });
            return true;
        }
        catch
        {
            File.Delete(exe);
            File.Move(old, exe);
            return false;
        }
    }

    internal static (Version Version, string Url, string Hash)? Latest(JsonElement releases)
    {
        (Version Version, string Url, string Hash)? best = null;
        foreach (var release in releases.EnumerateArray())
        {
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) continue;
            if (!tag.StartsWith(Tag, StringComparison.Ordinal) || !Version.TryParse(tag[Tag.Length..], out var version)) continue;
            version = Normalize(version);
            if (best is not null && version <= best.Value.Version) continue;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                if (asset.GetProperty("name").GetString() != FileName || !url.StartsWith(Downloads, StringComparison.Ordinal)) continue;
                if (asset.TryGetProperty("digest", out var digest) && digest.GetString() is { } value && value.StartsWith("sha256:"))
                    best = (version, url, value[7..]);
            }
        }
        return best;
    }
}
