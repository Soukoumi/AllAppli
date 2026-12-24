using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Manege.Services;

// Les paroles, ligne par ligne, prises sur lrclib.net, une base ouverte. On n'y envoie que le titre et l'artiste, et rien n'est gardé sur le PC.
internal static partial class Lyrics
{
    internal sealed record Line(TimeSpan At, string Text);

    private static readonly HttpClient http = MakeHttp();
    private static readonly Dictionary<string, List<(double Length, Line[] Lines)>> known = [];

    private static long quietUntil;

    private static HttpClient MakeHttp()
    {
        var made = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        made.DefaultRequestHeaders.UserAgent.ParseAdd("Manege");
        return made;
    }

    // Null tant qu'on ne les a pas, ou si personne ne les a écrites.
    internal static Line[]? Of(Music.Song? song)
    {
        if (song is not { IsMusic: true } || !known.TryGetValue(Key(song), out var found)) return null;
        // Un même titre existe en plusieurs versions : celle qui dure pareil est la bonne, sinon les paroles seraient décalées.
        var best = found.Where(f => Math.Abs(f.Length - song.Length.TotalSeconds) < 3).OrderBy(f => Math.Abs(f.Length - song.Length.TotalSeconds)).FirstOrDefault();
        return best.Lines;
    }

    internal static async Task FindAsync(Music.Song? song)
    {
        if (song is not { IsMusic: true } || known.ContainsKey(Key(song)) || Environment.TickCount64 < quietUntil) return;
        if (known.Count > 30) known.Clear();
        var found = known[Key(song)] = [];
        try
        {
            var ask = $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(Plain(song.Title))}&artist_name={Uri.EscapeDataString(First(song.Artist))}";
            using var answer = JsonDocument.Parse(await http.GetStringAsync(ask));
            foreach (var item in answer.RootElement.EnumerateArray())
                if (item.GetProperty("syncedLyrics").GetString() is { Length: > 0 } text && Read(text) is { Length: > 0 } lines) found.Add((item.GetProperty("duration").GetDouble(), lines));
        }
        // Pas d'Internet : la barre montre le titre, et on redemande un peu plus tard.
        catch { known.Remove(Key(song)); quietUntil = Environment.TickCount64 + 30000; }
    }

    private static string Key(Music.Song song) => song.Title + "\n" + song.Artist;

    // « Titre (feat. Untel) - Remastered 2011 » : la base ne connaît souvent que « Titre ».
    internal static string Plain(string title) => Extra().Replace(title, "").Trim() is { Length: > 0 } plain ? plain : title;
    internal static string First(string artist) => artist.Split([", ", " & ", "; ", " feat", " ft."], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? artist;

    internal static Line[] Read(string text)
    {
        var lines = new List<Line>();
        foreach (var row in text.Split('\n'))
        {
            var words = Stamp().Replace(row, "").Trim();
            // Un refrain porte parfois plusieurs temps pour la même ligne.
            foreach (Match m in Stamp().Matches(row)) lines.Add(new(TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)), words));
        }
        return [.. lines.OrderBy(l => l.At)];
    }

    // La ligne qu'on chante à ce moment. Null avant la première, et vide pendant un passage sans voix.
    internal static Line? At(Line[] lines, TimeSpan time)
    {
        var (low, high) = (0, lines.Length);
        while (low < high) { var middle = (low + high) / 2; if (lines[middle].At <= time) low = middle + 1; else high = middle; }
        return low == 0 ? null : lines[low - 1];
    }

    [GeneratedRegex(@"\[(\d+):(\d+(?:\.\d+)?)\]")] private static partial Regex Stamp();
    [GeneratedRegex(@"\s*[\(\[](feat|ft|with|avec)\b[^\)\]]*[\)\]]|\s+-\s+(.*\b(remaster(ed)?|version|edit|mix|live|mono|stereo)\b.*)$", RegexOptions.IgnoreCase)] private static partial Regex Extra();
}
