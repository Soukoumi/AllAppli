using System.Security.Cryptography;
using System.Text;
using AllAppli.Models;

namespace AllAppli.Services;

internal static class ArtworkService
{
    private static readonly HttpClient Client = CreateClient();
    private static string ArtworkFolder => Path.Combine(SettingsService.DataFolder, "Artwork");

    internal static void ApplyStoredArtwork(IEnumerable<LauncherItem> items, LauncherSettings settings)
    {
        foreach (var item in items)
        {
            if (settings.CustomArtwork.TryGetValue(item.Id, out var custom) && File.Exists(custom))
            {
                item.Artwork = IconService.FromArtwork(custom);
                item.UsesCustomArtwork = true;
                continue;
            }
            item.UsesCustomArtwork = false;
            if (item.Artwork is not null) continue;
            var cached = CachePath(item);
            if (File.Exists(cached)) item.Artwork = IconService.FromArtwork(cached);
        }
    }

    internal static async Task<int> DownloadMissingAsync(IEnumerable<LauncherItem> source, LauncherSettings settings,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(ArtworkFolder);
        var items = source.Where(item => !item.UsesCustomArtwork && item.Artwork is null && item.ArtworkUrls.Count > 0)
            .Take(40).ToList();
        var downloaded = 0;
        await Parallel.ForEachAsync(items, new ParallelOptions
        {
            MaxDegreeOfParallelism = 4,
            CancellationToken = cancellationToken
        }, async (item, token) =>
        {
            progress?.Report(item.Name);
            var path = await DownloadOneAsync(item, token);
            if (path is null) return;
            Interlocked.Increment(ref downloaded);
        });
        ApplyStoredArtwork(source, settings);
        return downloaded;
    }

    internal static string SaveCustomArtwork(LauncherItem item, string sourceFile)
    {
        Directory.CreateDirectory(ArtworkFolder);
        var extension = Path.GetExtension(sourceFile).ToLowerInvariant();
        if (extension is not ".png" and not ".jpg" and not ".jpeg" and not ".bmp")
            throw new InvalidOperationException("Choisis une image PNG, JPG ou BMP.");
        if (IconService.FromArtwork(sourceFile) is null)
            throw new InvalidOperationException("Cette image ne peut pas être lue.");
        var destination = Path.Combine(ArtworkFolder, "custom-" + StableHash(item.Id) + extension);
        File.Copy(sourceFile, destination, overwrite: true);
        return destination;
    }

    private static async Task<string?> DownloadOneAsync(LauncherItem item, CancellationToken cancellationToken)
    {
        var finalPath = CachePath(item);
        var temporary = finalPath + ".download";
        foreach (var url in item.ArtworkUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsAllowedUrl(url)) continue;
            try
            {
                using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode) continue;
                var length = response.Content.Headers.ContentLength;
                if (length is > 6_000_000) continue;
                var type = response.Content.Headers.ContentType?.MediaType;
                if (type is not null && !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) continue;
                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    while (true)
                    {
                        var read = await input.ReadAsync(buffer, cancellationToken);
                        if (read == 0) break;
                        total += read;
                        if (total > 6_000_000) throw new InvalidDataException("Image trop volumineuse.");
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }
                }
                if (IconService.FromArtwork(temporary) is null) continue;
                File.Move(temporary, finalPath, overwrite: true);
                return finalPath;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            }
        }
        try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        return null;
    }

    private static bool IsAllowedUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.Host.EndsWith("steamstatic.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("epicgames.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("gog.com", StringComparison.OrdinalIgnoreCase);
    }

    private static string CachePath(LauncherItem item) => Path.Combine(ArtworkFolder, StableHash(item.Id) + ".img");

    private static string StableHash(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash)[..20].ToLowerInvariant();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AllAppli/1.1");
        return client;
    }
}
