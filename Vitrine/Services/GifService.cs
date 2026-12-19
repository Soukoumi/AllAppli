using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Vitrine.Services;

// WPF n'anime pas les GIF tout seul : on recompose chaque image du GIF et on les fait défiler.
internal static class GifService
{
    private const int MaxFrames = 300;

    internal static ObjectAnimationUsingKeyFrames? Animation(string path, int maxSize)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count < 2) return null;
            var first = decoder.Frames[0];
            var width = (double)Read<ushort>(decoder.Metadata, "/logscrdesc/Width", (ushort)first.PixelWidth);
            var height = (double)Read<ushort>(decoder.Metadata, "/logscrdesc/Height", (ushort)first.PixelHeight);
            if (width < 1 || height < 1) return null;
            var scale = Math.Min(1, maxSize / Math.Max(width, height));
            var outWidth = Math.Max(1, (int)(width * scale));
            var outHeight = Math.Max(1, (int)(height * scale));
            var animation = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            var time = TimeSpan.Zero;
            BitmapSource? canvas = null;
            foreach (var frame in decoder.Frames.Take(MaxFrames))
            {
                var metadata = frame.Metadata as BitmapMetadata;
                double left = Read<ushort>(metadata, "/imgdesc/Left", 0);
                double top = Read<ushort>(metadata, "/imgdesc/Top", 0);
                var delay = Read<ushort>(metadata, "/grctlext/Delay", 10) * 10;
                var disposal = Read<byte>(metadata, "/grctlext/Disposal", 0);
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.PushTransform(new ScaleTransform(scale, scale));
                    if (canvas is not null) context.DrawImage(canvas, new Rect(0, 0, width, height));
                    context.DrawImage(frame, new Rect(left, top, frame.PixelWidth, frame.PixelHeight));
                }
                var composed = new RenderTargetBitmap(outWidth, outHeight, 96, 96, PixelFormats.Pbgra32);
                composed.Render(visual);
                composed.Freeze();
                animation.KeyFrames.Add(new DiscreteObjectKeyFrame(composed, KeyTime.FromTimeSpan(time)));
                time += TimeSpan.FromMilliseconds(delay < 20 ? 100 : delay);
                canvas = disposal switch { 2 => null, 3 => canvas, _ => composed };
            }
            animation.Duration = time;
            return animation;
        }
        catch { return null; }
    }

    private static T Read<T>(BitmapMetadata? metadata, string query, T fallback)
    {
        try { return metadata is not null && metadata.ContainsQuery(query) && metadata.GetQuery(query) is T value ? value : fallback; }
        catch { return fallback; }
    }
}
