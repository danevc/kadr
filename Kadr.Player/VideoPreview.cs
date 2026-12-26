using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;

namespace Kadr;

internal static class VideoPreview
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static async Task<BitmapImage> Frame(string path, TimeSpan at, int width, CancellationToken token)
    {
        // WPF displays bitmaps with square pixels, so bake the video's pixel aspect ratio into the size.
        const string pixelAspect = "if(gt(sar,0),sar,1)";
        var scale = $"scale=w='max(2,trunc(min(iw*{pixelAspect},{width})/2)*2)':" +
                    $"h='max(2,round(ow*ih/(iw*{pixelAspect})/2)*2)',setsar=1";
        using var data = await MediaFiles.Run("ffmpeg", token, "-v", "error", "-nostdin", "-ss",
            Math.Max(0, at.TotalSeconds).ToString("F6", Invariant), "-i", path, "-map", "0:v:0",
            "-frames:v", "1", "-vf", scale, "-f", "image2pipe", "-vcodec", "mjpeg", "-threads", "1", "pipe:1");
        if (data.Length == 0) throw new IOException(UiText.Get("Кадр недоступен.", "The frame is unavailable."));
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = data;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
