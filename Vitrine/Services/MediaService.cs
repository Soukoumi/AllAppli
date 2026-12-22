using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace Vitrine.Services;

internal sealed record NowPlaying(string Title, string Artist, bool Playing, TimeSpan At, TimeSpan Length, DateTimeOffset Read, int Edition = 0)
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

// La musique en cours dans n'importe quel lecteur (Spotify, navigateur, Deezer…), via Windows.
internal static class MediaService
{
    private static GlobalSystemMediaTransportControlsSessionManager? manager;

    private static GlobalSystemMediaTransportControlsSession? session;
    // Relire le titre à chaque fois laisserait la pochette s'entasser en mémoire : on attend que le lecteur annonce un changement.
    private static GlobalSystemMediaTransportControlsSessionMediaProperties? sheet;
    private static volatile bool moved = true, changed = true;
    private static int edition;

    private static async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync()
    {
        if (manager is null)
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            manager.CurrentSessionChanged += (_, _) => moved = true;
        }
        if (!moved && session is not null) return session;
        moved = false;
        if (session is not null) session.MediaPropertiesChanged -= OnChanged;
        session = manager.GetCurrentSession();
        if (session is not null) session.MediaPropertiesChanged += OnChanged;
        changed = true;
        return session;
    }

    private static void OnChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs e) => changed = true;

    private static async Task<GlobalSystemMediaTransportControlsSessionMediaProperties?> SheetAsync(GlobalSystemMediaTransportControlsSession session)
    {
        if (!changed && sheet is not null) return sheet;
        changed = false;
        try { sheet = await session.TryGetMediaPropertiesAsync(); }
        catch { (changed, moved) = (true, true); throw; }
        edition++;
        return sheet;
    }

    internal static async Task<NowPlaying?> GetAsync()
    {
        try
        {
            var session = await SessionAsync();
            if (session is null) return null;
            var properties = await SheetAsync(session);
            if (string.IsNullOrWhiteSpace(properties?.Title)) return null;
            var playing = session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var time = session.GetTimelineProperties();
            var read = time.LastUpdatedTime.Year > 2000 ? time.LastUpdatedTime : DateTimeOffset.Now;
            return new NowPlaying(properties.Title, properties.Artist ?? "", playing, time.Position - time.StartTime, time.EndTime - time.StartTime, read, edition);
        }
        catch { return null; }
    }

    internal static async Task<BitmapImage?> CoverAsync()
    {
        try
        {
            var session = await SessionAsync();
            if (session is null) return null;
            var properties = await SheetAsync(session);
            if (properties?.Thumbnail is null) return null;
            using var stream = await properties.Thumbnail.OpenReadAsync();
            using var source = stream.AsStream();
            var memory = new MemoryStream();
            await source.CopyToAsync(memory);
            memory.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 200;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    internal static async Task PlayPauseAsync() { try { if (await SessionAsync() is { } s) await s.TryTogglePlayPauseAsync(); } catch { } }
    internal static async Task NextAsync() { try { if (await SessionAsync() is { } s) await s.TrySkipNextAsync(); } catch { } }
    internal static async Task PreviousAsync() { try { if (await SessionAsync() is { } s) await s.TrySkipPreviousAsync(); } catch { } }
}
