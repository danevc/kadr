using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kadr;

public sealed record Chapter(TimeSpan Start, string Name);
internal sealed record MediaInfo(List<Chapter> Chapters, List<string> Streams, List<int> ChapterTracks,
    Dictionary<string, string> Tags, string Version, VideoTiming Timing);

internal static partial class MediaFiles
{
    private const string LeadIn = "До первой главы";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static bool CanWriteChapters(string? path) => ChapterContainer(path) is not null;
    public static bool CanWriteRotation(string? path) => ChapterContainer(path) is "mp4" or "mov";

    private static string? ChapterContainer(string? path) => Path.GetExtension(path)?.ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" => "mp4",
        ".mov" => "mov",
        ".mkv" => "matroska",
        ".webm" => "webm",
        ".wmv" or ".asf" => "asf",
        _ => null
    };

    public static string Version(string path)
    {
        var file = new FileInfo(path);
        return $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
    }

    internal static async Task<MemoryStream> Run(string executable, CancellationToken token, params string[] arguments)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException(MediaText.Get($"Не удалось запустить {executable}.", $"Could not launch {executable}."));
        using var cancel = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var output = new MemoryStream();
        try
        {
            var errors = process.StandardError.ReadToEndAsync();
            await process.StandardOutput.BaseStream.CopyToAsync(output, token);
            await process.WaitForExitAsync(token);
            var error = await errors;
            if (process.ExitCode != 0) throw new IOException(error.Trim());
            output.Position = 0;
            return output;
        }
        catch
        {
            output.Dispose();
            if (token.IsCancellationRequested)
            {
                await process.WaitForExitAsync(CancellationToken.None);
                token.ThrowIfCancellationRequested();
            }
            throw;
        }
    }

    public static async Task<MediaInfo> Read(string path, CancellationToken token, bool includeChapterTracks = false)
    {
        var version = Version(path);
        using var data = await Run("ffprobe", token, "-v", "error", "-show_chapters", "-show_streams", "-show_format", "-of", "json", path);
        using var json = await JsonDocument.ParseAsync(data, cancellationToken: token);
        var root = json.RootElement;
        var chapters = root.GetProperty("chapters").EnumerateArray().Select(c =>
            new Chapter(TimeSpan.FromSeconds(double.Parse(c.GetProperty("start_time").GetString()!, Invariant)),
                Tag(c, "title") ?? "")).OrderBy(c => c.Start).ToList();
        if ((ChapterContainer(path) is "mp4" or "mov") &&
            chapters.Count > 1 && chapters[0] == new Chapter(TimeSpan.Zero, LeadIn)) chapters.RemoveAt(0);
        var streams = new List<string>();
        var chapterTracks = new List<int>();
        var referenced = ChapterContainer(path) is "mp4" or "mov"
            ? Mp4ChapterTracks.Read(path) : [];
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            if (stream.TryGetProperty("id", out var id) && id.GetString() is { } hex &&
                hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                uint.TryParse(hex.AsSpan(2), NumberStyles.HexNumber, Invariant, out var track) && referenced.Contains(track))
            {
                chapterTracks.Add(stream.GetProperty("index").GetInt32());
                if (!includeChapterTracks) continue;
            }
            var properties = new[] { "codec_name", "codec_type", "width", "height", "channels", "sample_rate" };
            streams.Add(string.Join("|", properties.Select(p => stream.TryGetProperty(p, out var value) ? value.ToString() : "")
                .Concat([Tag(stream, "language"), Tag(stream, "title")])));
        }
        var format = root.GetProperty("format");
        var tags = format.TryGetProperty("tags", out var tagList)
            ? tagList.EnumerateObject().Where(t => t.Name.ToLowerInvariant() is not ("major_brand" or "minor_version" or "compatible_brands" or "encoder"))
                                       .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                                       .ToDictionary(g => g.Key, g => g.First().Value.ToString(), StringComparer.OrdinalIgnoreCase)
            : [];
        return version == Version(path) ? new(chapters, streams, chapterTracks, tags, version, VideoTiming.Read(root))
            : throw new IOException(MediaText.Get("Видео изменилось. Откройте его заново.", "The video has changed. Open it again."));
    }

    private static string? Tag(JsonElement element, string key) =>
        element.TryGetProperty("tags", out var tags) && tags.TryGetProperty(key, out var value) ? value.GetString() : null;

    public static async Task<MediaInfo> Write(string path, MediaInfo original, IReadOnlyList<Chapter> chapters, TimeSpan duration, CancellationToken token)
    {
        var stem = Path.Combine(Path.GetDirectoryName(path)!, $".kadr-{Guid.NewGuid():N}");
        var container = ChapterContainer(path) ?? throw new IOException(
            MediaText.Get("Этот формат не поддерживает запись глав в Кадре.", "Kadr cannot write chapters in this format."));
        var temporary = stem + Path.GetExtension(path);
        var metadata = stem + ".txt";
        try
        {
            if (original.Version != Version(path)) throw new IOException(MediaText.Get("Этот файл уже изменился. Откройте его заново.", "This file has changed. Open it again."));
            if (container == "asf")
            {
                await using (var source = File.OpenRead(path))
                await using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await source.CopyToAsync(destination, token);

                await Task.Run(() => AsfChapterMarkers.Write(temporary, chapters, token), token);
                var updated = await Read(temporary, token);
                if (VerificationError(updated, original, chapters) is { } asfError)
                    throw new IOException(asfError);

                token.ThrowIfCancellationRequested();
                ReplaceVerified(temporary, path, original.Version);
                return updated with { Version = Version(path) };
            }

            await WriteChapterMetadata(metadata, container, chapters, duration, token);
            var args = new List<string> { "-v", "error", "-nostdin", "-n", "-i", path };
            MapStreams(args, original, metadata, container);
            args.AddRange(["-f", container, temporary]);
            MediaInfo? check = null;
            try
            {
                using var result = await Run("ffmpeg", token, args.ToArray());
                check = await Read(temporary, token);
            }
            catch (IOException e) when (container == "mp4" && e.Message.Contains("Could not find tag for codec none", StringComparison.OrdinalIgnoreCase))
            {
            }
            var verificationError = check is null ? null : VerificationError(check, original, chapters);
            if (container != "mp4" && verificationError is not null)
                throw new IOException(verificationError);

            if (check is null || verificationError is not null)
            {
                token.ThrowIfCancellationRequested();
                File.Delete(temporary);
                var allOriginal = await Read(path, token, includeChapterTracks: true);
                await Task.Run(() => Mp4ChapterTracks.WriteWithoutRemux(path, temporary, chapters), token);
                var allUpdated = await Read(temporary, token, includeChapterTracks: true);
                if (VerificationError(allUpdated, allOriginal, chapters) is { } error)
                    throw new IOException(MediaText.Get($"{error} Исходный MP4 сохранён.", $"{error} The original MP4 was preserved."));
                check = await Read(temporary, token);
            }
            token.ThrowIfCancellationRequested();
            ReplaceVerified(temporary, path, original.Version);
            return check with { Version = Version(path) };
        }
        finally
        {
            foreach (var file in new[] { metadata, temporary })
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    private static Task WriteChapterMetadata(string file, string container, IReadOnlyList<Chapter> chapters,
        TimeSpan duration, CancellationToken token)
    {
        var embedded = chapters.ToList();
        if ((container is "mp4" or "mov") && embedded.Count > 0 && embedded[0].Start > TimeSpan.Zero)
            embedded.Insert(0, new(TimeSpan.Zero, LeadIn));
        var content = new StringBuilder(";FFMETADATA1\n");
        for (int i = 0; i < embedded.Count; i++)
        {
            var (at, title) = embedded[i];
            var end = i + 1 == embedded.Count ? duration : embedded[i + 1].Start;
            content.Append(CultureInfo.InvariantCulture,
                $"[CHAPTER]\nTIMEBASE=1/1000000\nSTART={at.Ticks / 10}\nEND={end.Ticks / 10}\ntitle={Escape(title)}\n");
        }
        return File.WriteAllTextAsync(file, content.ToString(), token);
    }

    private static void MapStreams(List<string> args, MediaInfo original, string metadata, string container)
    {
        args.AddRange(["-f", "ffmetadata", "-i", metadata, "-map", "0"]);
        foreach (var track in original.ChapterTracks) args.AddRange(["-map", $"-0:{track}"]);
        args.AddRange(["-map_metadata", "0", "-map_chapters", container == "asf" ? "-1" : "1", "-c", "copy"]);
        if (container is "mp4" or "mov") args.AddRange(["-movflags", "+faststart+use_metadata_tags"]);
    }

    private static string? VerificationError(MediaInfo updated, MediaInfo original, IReadOnlyList<Chapter> chapters)
    {
        if (!updated.Streams.SequenceEqual(original.Streams))
            return MediaText.Get("После записи изменился список дорожек.", "The track list changed after writing.");
        if (original.Tags.Any(tag => !updated.Tags.TryGetValue(tag.Key, out var value) ||
            (tag.Key.Equals("creation_time", StringComparison.OrdinalIgnoreCase)
                ? !CreationTimesMatch(tag.Value, value)
                : value != tag.Value)))
            return MediaText.Get("После записи изменились метаданные видео.", "The video metadata changed after writing.");
        if (updated.Chapters.Count != chapters.Count)
            return MediaText.Get($"Не совпало число таймкодов. Ожидалось {chapters.Count}, записано {updated.Chapters.Count}.", $"Chapter count mismatch. Expected {chapters.Count}, wrote {updated.Chapters.Count}.");
        for (var i = 0; i < chapters.Count; i++)
            if (updated.Chapters[i].Name != chapters[i].Name ||
                (updated.Chapters[i].Start - chapters[i].Start).Duration() > TimeSpan.FromMilliseconds(1))
                return MediaText.Get($"Не совпало время или название таймкода №{i + 1}.", $"The time or name of chapter {i + 1} did not match.");
        return null;
    }

    // FFprobe can report the same MP4 creation time from both the movie header and a metadata tag.
    private static bool CreationTimesMatch(string original, string updated) =>
        original.Split(';').ToHashSet(StringComparer.Ordinal).SetEquals(updated.Split(';'));

    public static async Task<string> WriteRotation(string path, string version, int degrees, CancellationToken token)
    {
        if (!CanWriteRotation(path)) throw new ArgumentException(nameof(path));
        if (version != Version(path)) throw new IOException(MediaText.Get("Этот файл уже изменился. Откройте его заново.", "This file has changed. Open it again."));
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous))
            await using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                await source.CopyToAsync(destination, token);
            Mp4ChapterTracks.RotateVideo(temporary, degrees);
            token.ThrowIfCancellationRequested();
            ReplaceVerified(temporary, path, version);
            return Version(path);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void ReplaceVerified(string temporary, string path, string version)
    {
        using var guard = new Mutex(false, "Kadr.Save." + PathKey(path));
        try
        {
            if (!guard.WaitOne(0)) throw new IOException(MediaText.Get("Этот файл сейчас сохраняется из другого окна.", "Another window is saving this file."));
        }
        catch (AbandonedMutexException) { }
        try
        {
            if (version != Version(path)) throw new IOException(MediaText.Get("Этот файл уже изменился. Откройте его заново.", "This file has changed. Open it again."));
            File.Replace(temporary, path, null);
        }
        finally { guard.ReleaseMutex(); }
    }

    private static string Escape(string title) => title.Replace("\\", "\\\\").Replace("=", "\\=")
        .Replace("#", "\\#").Replace(";", "\\;");

    internal static string PathKey(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
}
