using System.Globalization;
using System.Text.Json;

namespace Kadr;

internal sealed record VideoTiming(TimeSpan Duration, TimeSpan Start, int VideoCount, double FrameRate, int Rotation)
{
    public TimeSpan FrameDuration => TimeSpan.FromSeconds(1 / FrameRate);

    public static VideoTiming Read(JsonElement root)
    {
        var format = root.GetProperty("format");
        var videos = root.GetProperty("streams").EnumerateArray()
            .Where(s => s.TryGetProperty("codec_type", out var type) && type.GetString() == "video" &&
                !(s.TryGetProperty("disposition", out var flags) && flags.TryGetProperty("attached_pic", out var pic)
                  && pic.GetInt32() != 0)).ToArray();
        var rate = 30d;
        var rotation = 0;
        if (videos.Length > 0)
        {
            var video = videos[0];
            if (video.TryGetProperty("avg_frame_rate", out var average) && average.GetString()?.Split('/') is [var n, var d]
                && int.TryParse(n, out var numerator) && int.TryParse(d, out var denominator) && denominator > 0
                && (double)numerator / denominator is >= 1 and <= 1000)
                rate = (double)numerator / denominator;
            if (video.TryGetProperty("side_data_list", out var sideData))
                foreach (var entry in sideData.EnumerateArray())
                    if (entry.TryGetProperty("rotation", out var angle)) rotation = angle.GetInt32();
        }
        return new VideoTiming(Seconds(format, "duration"), Seconds(format, "start_time"), videos.Length, rate, rotation);
    }

    private static TimeSpan Seconds(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) &&
        double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
        Math.Abs(seconds) < TimeSpan.MaxValue.TotalSeconds ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
}
