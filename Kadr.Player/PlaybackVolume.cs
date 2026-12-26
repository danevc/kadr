using System.Globalization;
using System.IO;

namespace Kadr;

internal static class PlaybackVolume
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kadr", "volume.txt");

    public static double Load()
    {
        try
        {
            if (double.TryParse(File.ReadAllText(SettingsPath), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                && value is >= 0 and <= 1)
                return value;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return .7;
    }

    public static void Save(double value)
    {
        var temporary = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(temporary, value.ToString("R", CultureInfo.InvariantCulture));
            File.Move(temporary, SettingsPath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
