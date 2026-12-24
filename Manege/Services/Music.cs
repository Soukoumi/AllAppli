using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace Manege.Services;

// Le morceau en cours : ses couleurs, sa pochette et ses boutons.
internal static class Music
{
    internal static readonly (Color, Color) Default = (Color.FromRgb(0xF2, 0x8C, 0x5A), Color.FromRgb(0xE4, 0x57, 0x6B));
    internal sealed record Song(string Title, string Artist, bool Playing, BitmapSource? Cover, string Source, TimeSpan At = default, TimeSpan Length = default, DateTimeOffset Read = default, bool Seeks = false, bool IsMusic = false, BitmapSource? Large = null)
    {
        // Les lecteurs ne donnent leur position que de temps en temps : entre deux, on compte nous-mêmes.
        internal TimeSpan Position
        {
            get
            {
                var now = Playing ? At + (DateTimeOffset.Now - Read) : At;
                return now < TimeSpan.Zero ? TimeSpan.Zero : now > Length ? Length : now;
            }
        }
    }

    // Un lecteur ouvert. Relire son morceau à chaque fois laisserait la pochette s'entasser en mémoire : on attend qu'il annonce un changement.
    private sealed class Player
    {
        internal readonly GlobalSystemMediaTransportControlsSession Session;
        internal readonly string Source;
        internal GlobalSystemMediaTransportControlsSessionMediaProperties? Sheet;
        internal BitmapSource? Cover, Large;
        internal volatile bool Changed = true;
        internal long ReadAt;
        internal bool Again;

        internal Player(GlobalSystemMediaTransportControlsSession session)
        {
            (Session, Source) = (session, session.SourceAppUserModelId ?? "");
            session.MediaPropertiesChanged += OnChanged;
        }

        private void OnChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs e) => Changed = true;
        internal void Leave() { try { Session.MediaPropertiesChanged -= OnChanged; } catch { } }
    }

    private static GlobalSystemMediaTransportControlsSessionManager? manager;
    private static readonly SemaphoreSlim turn = new(1);
    private static List<Player> players = [];
    private static string? current;
    private static volatile bool moved = true;

    // Les lecteurs ouverts, avec le nom que Windows leur donne.
    internal static IEnumerable<string> Sources => players.Select(p => p.Source);

    // Le morceau en cours, ou null si aucun lecteur n'est ouvert.
    internal static Task<Song?> NowAsync() => ReadAsync(null);

    // Celui d'un lecteur précis.
    internal static async Task<Song?> ReadAsync(string? source)
    {
        await turn.WaitAsync();
        try
        {
            if (manager is null)
            {
                manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                manager.SessionsChanged += (_, _) => moved = true;
                manager.CurrentSessionChanged += (_, _) => moved = true;
            }
            if (moved)
            {
                moved = false;
                foreach (var old in players) old.Leave();
                players = [];
                current = manager.GetCurrentSession()?.SourceAppUserModelId;
                players = [.. manager.GetSessions().Select(s => new Player(s))];
            }
            if (Find(source) is not { } player) return null;
            if (player.Changed)
            {
                player.Changed = false;
                try { player.Sheet = await player.Session.TryGetMediaPropertiesAsync(); }
                catch { player.Changed = true; throw; }
                (player.ReadAt, player.Again) = (Environment.TickCount64, true);
                await Dress(player);
            }
            // Juste après un changement, le lecteur donne parfois encore la pochette d'avant.
            else if (player.Again && Environment.TickCount64 - player.ReadAt > 1800) { player.Again = false; await Dress(player); }
            if (string.IsNullOrWhiteSpace(player.Sheet?.Title)) return null;
            var state = player.Session.GetPlaybackInfo();
            var time = player.Session.GetTimelineProperties();
            var playing = state.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return new Song(player.Sheet.Title, player.Sheet.Artist ?? "", playing, player.Cover, player.Source,
                time.Position - time.StartTime, time.EndTime - time.StartTime, time.LastUpdatedTime.Year > 2000 ? time.LastUpdatedTime : DateTimeOffset.Now, state.Controls.IsPlaybackPositionEnabled,
                // Un navigateur dit « musique » même pour une vidéo, mais seule une vraie chanson a un album.
                state.PlaybackType == global::Windows.Media.MediaPlaybackType.Music && !string.IsNullOrWhiteSpace(player.Sheet.AlbumTitle) && !string.IsNullOrWhiteSpace(player.Sheet.Artist), player.Large);
        }
        catch { moved = true; return null; }
        finally { turn.Release(); }

        static async Task Dress(Player player) { try { (player.Cover, player.Large) = player.Sheet is { } sheet ? await CoverAsync(sheet) : (null, null); } catch { (player.Cover, player.Large) = (null, null); } }
    }

    private static Player? Find(string? source) => players.Find(p => p.Source == (source ?? current)) ?? (source is null ? players.FirstOrDefault() : null);

    internal static Task Toggle(string? source = null) => Do(source, s => s.TryTogglePlayPauseAsync().AsTask());
    internal static Task Next(string? source = null) => Do(source, s => s.TrySkipNextAsync().AsTask());
    internal static Task Previous(string? source = null) => Do(source, s => s.TrySkipPreviousAsync().AsTask());
    internal static Task Seek(string? source, TimeSpan at) => Do(source, s => s.TryChangePlaybackPositionAsync((s.GetTimelineProperties().StartTime + at).Ticks).AsTask());

    private static async Task Do(string? source, Func<GlobalSystemMediaTransportControlsSession, Task> what)
    {
        if (Config.Capture) return;
        try { if (Find(source) is { } player) await what(player.Session); } catch { }
    }

    // Une petite pour la barre, une grande pour le plein écran.
    private static async Task<(BitmapSource?, BitmapSource?)> CoverAsync(GlobalSystemMediaTransportControlsSessionMediaProperties song)
    {
        if (song.Thumbnail is null) return (null, null);
        using var stream = await song.Thumbnail.OpenReadAsync();
        using var source = stream.AsStreamForRead();
        var memory = new MemoryStream();
        await source.CopyToAsync(memory);
        return (Decode(memory, 128), Decode(memory, 320));
    }

    private static BitmapImage Decode(MemoryStream memory, int width)
    {
        memory.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = memory;
        image.EndInit();
        image.Freeze();
        return image;
    }

    internal static (Color, Color) Pick(BitmapSource image)
    {
        var flat = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = flat.PixelWidth * 4;
        var pixels = new byte[stride * flat.PixelHeight];
        flat.CopyPixels(pixels, stride, 0);
        var weight = new double[24];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var (h, s, v) = ToHsv(pixels[i + 2], pixels[i + 1], pixels[i]);
            weight[(int)(h / 15) % 24] += s * s * v;
        }
        // Pochette presque grise : nos couleurs à nous.
        if (weight.Sum() < pixels.Length / 4 * 0.02) return Default;
        var first = Array.IndexOf(weight, weight.Max());
        var second = Enumerable.Range(0, 24).Where(i => Math.Min(Math.Abs(i - first), 24 - Math.Abs(i - first)) >= 3).MaxBy(i => weight[i]);
        // Une seule couleur dans la pochette : on prend sa voisine.
        if (weight[second] < weight[first] * 0.08) second = (first + 3) % 24;
        return (FromHue(first * 15 + 7.5), FromHue(second * 15 + 7.5));
    }

    private static (double, double, double) ToHsv(byte red, byte green, byte blue)
    {
        double r = red / 255.0, g = green / 255.0, b = blue / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        if (d == 0) return (0, 0, max);
        var h = max == r ? (g - b) / d + 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60 % 360, d / max, max);
    }

    private static Color FromHue(double h)
    {
        const double s = 0.66, v = 0.92;
        byte Channel(double n) { var k = (n + h / 60) % 6; return (byte)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); }
        return Color.FromRgb(Channel(5), Channel(3), Channel(1));
    }
}
