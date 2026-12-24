using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Manege.Services;

// Les paroles, ligne par ligne, prises sur lrclib.net, une base ouverte, puis sur lyrics.ovh. On n'y envoie que le titre et l'artiste, et rien n'est gardé sur le PC.
internal static partial class Lyrics
{
    // Next : la ligne d'après, montrée aussi quand le moment n'est qu'estimé.
    internal sealed record Line(TimeSpan At, string Text, string? Next = null);

    // Ce qu'on a trouvé pour un morceau : ses versions minutées, sinon seulement le texte, réparti sur la durée du morceau.
    private sealed class Found
    {
        internal readonly List<(double Length, Line[] Lines)> Timed = [];
        internal string[]? Text;
        internal (double Length, Line[] Lines) Spread;
    }

    private static readonly HttpClient http = MakeHttp();
    private static readonly Dictionary<string, Found> known = [];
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
        var length = song.Length.TotalSeconds;
        if (Best(found, length) is { } timed) return timed;
        if (found.Text is null || length < 20) return null;
        if (found.Spread.Lines is null || Math.Abs(found.Spread.Length - length) > 1) found.Spread = (length, Spread(found.Text, length));
        return found.Spread.Lines;
    }

    // Un même titre existe en plusieurs versions : celle qui dure pareil est la bonne, sinon les paroles seraient décalées.
    private static Line[]? Best(Found found, double length) => found.Timed.Where(f => Math.Abs(f.Length - length) < 3).OrderBy(f => Math.Abs(f.Length - length)).FirstOrDefault().Lines;

    internal static async Task FindAsync(Music.Song? song)
    {
        if (song is not { IsMusic: true } || known.ContainsKey(Key(song)) || Environment.TickCount64 < quietUntil) return;
        if (known.Count > 30) known.Clear();
        var found = known[Key(song)] = new Found();
        var (title, artist, length) = (Plain(song.Title), First(song.Artist), song.Length.TotalSeconds);
        try
        {
            await Ask($"track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}", false);
            // Rien à la bonne durée : on cherche plus large, en vérifiant que c'est bien la même chanson.
            if (Best(found, length) is null) await Ask("q=" + Uri.EscapeDataString(title + " " + artist), true);
        }
        // Pas d'Internet : la barre montre le titre, et on redemande un peu plus tard.
        catch { known.Remove(Key(song)); quietUntil = Environment.TickCount64 + 30000; return; }
        if (found.Text is not null || Best(found, length) is not null) return;
        try
        {
            using var answer = JsonDocument.Parse(await http.GetStringAsync($"https://api.lyrics.ovh/v1/{Uri.EscapeDataString(artist)}/{Uri.EscapeDataString(title)}"));
            found.Text = Clean(answer.RootElement.GetProperty("lyrics").GetString());
        }
        catch { } // Elle répond par une erreur quand elle ne connaît pas la chanson.

        async Task Ask(string what, bool check)
        {
            using var answer = JsonDocument.Parse(await http.GetStringAsync("https://lrclib.net/api/search?" + what));
            foreach (var item in answer.RootElement.EnumerateArray())
            {
                var same = Same(title, Plain(item.GetProperty("trackName").GetString() ?? "")) && Near(song.Artist, item.GetProperty("artistName").GetString() ?? "");
                if (check && !same) continue;
                var lines = item.GetProperty("syncedLyrics").GetString() is { Length: > 0 } text ? Read(text) : [];
                if (lines.Length > 0) found.Timed.Add((item.GetProperty("duration").GetDouble(), lines));
                if (same) found.Text ??= Clean(item.GetProperty("plainLyrics").GetString());
            }
        }
    }

    private static string Letters(string s) => new([.. s.Normalize(System.Text.NormalizationForm.FormD).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
    internal static bool Same(string a, string b) => Letters(a) is { Length: > 0 } x && x == Letters(b);
    internal static bool Near(string a, string b) => (Letters(a), Letters(b)) is ({ Length: > 0 } x, { Length: > 0 } y) && (x.Contains(y) || y.Contains(x));

    // Sans les « [Refrain] » ni la ligne de présentation.
    internal static string[]? Clean(string? text)
    {
        var lines = (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !(l[0] == '[' && l[^1] == ']') && !l.StartsWith("Paroles de la chanson", StringComparison.OrdinalIgnoreCase)).ToArray();
        return lines.Length > 3 ? lines : null;
    }

    // shortcut: sans minutage, chaque ligne dure selon sa longueur, après une courte intro. Ça dérive sur un long passage sans voix ; seul un vrai minutage ferait mieux.
    internal static Line[] Spread(string[] text, double length)
    {
        var (start, end) = (Math.Min(12, length * 0.07), length * 0.96);
        var whole = text.Sum(Weight);
        var made = new Line[text.Length];
        var done = 0.0;
        for (var i = 0; i < text.Length; i++)
        {
            made[i] = new(TimeSpan.FromSeconds(start + (end - start) * done / whole), text[i], i + 1 < text.Length ? text[i + 1] : "");
            done += Weight(text[i]);
        }
        return made;
        static double Weight(string line) => line.Length + 8;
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
