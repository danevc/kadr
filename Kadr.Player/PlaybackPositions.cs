using System.Globalization;
using System.IO;

namespace Kadr;

internal static class PlaybackPositions
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static string PositionPath(string path)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kadr", "Positions");
        return Path.Combine(root, MediaFiles.PathKey(path) + ".txt");
    }

    public static TimeSpan Resume(string path)
    {
        try { return TimeSpan.FromTicks(long.Parse(File.ReadAllText(PositionPath(path)), Invariant)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException) { return TimeSpan.Zero; }
    }

    public static void Remember(string path, TimeSpan time)
    {
        try
        {
            var file = PositionPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, time.Ticks.ToString(Invariant));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
