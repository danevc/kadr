using System.IO;
using System.Text.Json;

namespace Kadr;

internal sealed record PlayerSettings(bool RememberPosition = true, int SeekSeconds = 5, bool StartMuted = false)
{
    public bool ShowAmbientGlow { get; init; } = true;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kadr", "settings.json");

    public static PlayerSettings Load(string? path = null)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<PlayerSettings>(File.ReadAllText(path ?? SettingsPath)) ?? new();
            return settings.SeekSeconds is 1 or 5 or 30 ? settings : settings with { SeekSeconds = 5 };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save(string? path = null)
    {
        path ??= SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
