// dotnet run --project tests/TrimRegression
using Kadr;

var token = CancellationToken.None;
var folder = Directory.CreateTempSubdirectory("KadrTrim-");
try
{
    var input = Path.Combine(folder.FullName, "input.mp4");
    await Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=128x96:r=30000/1001:d=6",
        "-f", "lavfi", "-i", "sine=d=6", "-c:v", "libx264", "-g", "60", "-c:a", "aac", input);
    foreach (var extension in new[] { "mp4", "mov" })
    {
        // A prior cut between frames leaves a longer edit than the visible samples.
        var path = Path.Combine(folder.FullName, $"source.{extension}");
        await Ffmpeg("-ss", "0.72", "-i", input, "-t", "4.65", "-c", "copy", path);
        var source = await ChapterStore.ReadAsync(path);
        var (starts, _) = await MediaFiles.ReadCutPoints(source, token);
        var frames = await Frames(path);
        var duration = source.Info.Timing.Duration;
        var first = extension == "mp4" ? 33 : 63;
        foreach (var stop in new[] { frames.Length, frames.Length - 1, 100 })
        {
            var copy = Path.Combine(folder.FullName, $"clip-{stop}.{extension}");
            File.Copy(path, copy);
            var end = stop == frames.Length ? duration : starts[stop];
            var saved = await MediaFiles.Trim(await ChapterStore.ReadAsync(copy), starts[first], end, duration, token);
            if (!(await Frames(copy)).SequenceEqual(frames[first..stop]))
                throw new Exception($"Decoded frames differ for {copy}");
            var complete = await MediaFiles.MatchesMediaTail(source, starts[first], copy, saved.Info.Timing, token);
            if (complete != (stop == frames.Length))
                throw new Exception($"Incorrect tail verification for {copy}");
            Console.WriteLine($"{extension} [{first}, {stop}) OK");
        }
    }
}
finally
{
    folder.Delete(recursive: true);
}

async Task<string> Ffmpeg(params string[] args)
{
    using var result = await MediaFiles.Run("ffmpeg", token, ["-v", "error", "-xerror", "-nostdin", .. args]);
    using var reader = new StreamReader(result);
    return await reader.ReadToEndAsync();
}

async Task<string[]> Frames(string path) =>
    (await Ffmpeg("-i", path, "-map", "0:V:0", "-fps_mode", "passthrough", "-f", "framemd5", "-"))
        .Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => !line.StartsWith('#'))
        .Select(line => line.Split(',')[^1].Trim()).ToArray();
