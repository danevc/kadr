using System.IO;
using System.Text.Json;

namespace Kadr;

internal sealed record PlayerSettings(bool RememberPosition = true, int SeekSeconds = 5, bool StartMuted = false)
{
    public string Language { get; init; } = "ru";

    public bool ShowAmbientGlow { get; init; } = true;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kadr", "settings.json");

    public static PlayerSettings Load(string? path = null)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<PlayerSettings>(File.ReadAllText(path ?? SettingsPath)) ?? new();
            return settings with
            {
                SeekSeconds = settings.SeekSeconds == 1 || (settings.SeekSeconds is >= 5 and <= 60 && settings.SeekSeconds % 5 == 0)
                    ? settings.SeekSeconds : 5,
                Language = settings.Language == "en" ? "en" : "ru"
            };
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
