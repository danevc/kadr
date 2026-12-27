using System.Globalization;

namespace Kadr;

internal static partial class MediaFiles
{
    internal static bool CanTrim(ChapterDocument? source) =>
        source is not null && ChapterContainer(source.Path) is not null && source.Info.Timing.VideoCount == 1;

    internal static bool UsesTrimEditLists(ChapterDocument source) => ChapterContainer(source.Path) is "mp4" or "mov";

    internal static async Task<(TimeSpan[] Starts, TimeSpan[] Ends)> ReadCutPoints(
        ChapterDocument source, CancellationToken token)
    {
        var edits = UsesTrimEditLists(source);
        using var packets = await Run("ffprobe", token, "-v", "error", "-select_streams", "V:0",
            "-show_entries", "packet=pts_time,flags", "-of", "csv=p=0", source.Path).ConfigureAwait(false);
        using var reader = new StreamReader(packets);
        var starts = new List<TimeSpan> { TimeSpan.Zero };
        var timestamps = new List<TimeSpan>();
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            var comma = line.IndexOf(',');
            if (comma < 0 || !double.TryParse(line.AsSpan(0, comma), NumberStyles.Float, Invariant, out var seconds))
                continue;
            var at = TimeSpan.FromSeconds(seconds) - source.Info.Timing.Start;
            var flags = line.AsSpan(comma + 1);
            if (edits && (at < TimeSpan.Zero || flags.Contains('D'))) continue;
            if (!edits && timestamps.Count > 0 && at > TimeSpan.Zero && flags.StartsWith("K"))
                starts.Add(at);
            timestamps.Add(at);
        }
        if (timestamps.Count == 0)
            throw new IOException(MediaText.Get("Не удалось определить границы кадров.", "Could not read the frame boundaries."));

        var ordered = timestamps.Order().ToArray();
        if (edits)
        {
            // Edit lists can use any visible frame. Skip the first frame as an end so
            // even a clip starting at zero contains a picture.
            var frames = ordered.Distinct().ToArray();
            return (frames[0] == TimeSpan.Zero ? frames : [TimeSpan.Zero, .. frames], frames[1..]);
        }

        // A safe end includes a complete prefix in both decoding and display order.
        // Otherwise dropping a later reference frame could break the last few pictures.
        var latest = TimeSpan.MinValue;
        var ends = new List<TimeSpan>();
        for (int i = 0; i + 1 < ordered.Length; i++)
        {
            if (timestamps[i] > latest) latest = timestamps[i];
            if (latest < ordered[i + 1] && ordered[i + 1] > TimeSpan.Zero) ends.Add(ordered[i + 1]);
        }
        return (starts.Distinct().Order().ToArray(), ends.ToArray());
    }

    private static async Task<TimeSpan> ReadDecodeStart(ChapterDocument source, TimeSpan start, CancellationToken token)
    {
        var origin = source.Info.Timing.Start;
        var presentation = Seconds(start + origin) + ",";
        using var packets = await Run("ffprobe", token, "-v", "error", "-select_streams", "V:0",
            "-show_entries", "packet=pts_time,dts_time", "-of", "csv=p=0", source.Path).ConfigureAwait(false);
        using var reader = new StreamReader(packets);
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if (!line.StartsWith(presentation, StringComparison.Ordinal)) continue;
            if (!double.TryParse(line.AsSpan(presentation.Length), NumberStyles.Float, Invariant, out var seconds))
                continue;
            var decodeTime = TimeSpan.FromSeconds(seconds) - origin;
            return TimeSpan.FromTicks(Math.Clamp(decodeTime.Ticks, 0, start.Ticks));
        }
        return start;
    }

    internal static async Task<ChapterDocument> Trim(ChapterDocument source, TimeSpan start, TimeSpan end,
        TimeSpan duration, CancellationToken token)
    {
        if (!CanTrim(source) || start < TimeSpan.Zero || end > duration || start >= end ||
            (start == TimeSpan.Zero && end == duration))
            throw new ArgumentOutOfRangeException(nameof(start));
        token.ThrowIfCancellationRequested();
        var path = source.Path;
        var original = source.Info;
        if (original.Version != Version(path))
            throw new IOException(MediaText.Get("Видео изменилось. Откройте его заново.", "The video has changed. Open it again."));
        var length = end - start;
        var chapters = new List<Chapter>();
        if (source.Chapters.LastOrDefault(c => c.Start <= start) is { } first)
            chapters.Add(first with { Start = TimeSpan.Zero });
        foreach (var chapter in source.Chapters.Where(c => c.Start > start && c.Start < end))
            chapters.Add(chapter with { Start = chapter.Start - start });

        var container = ChapterContainer(path)!;
        var edits = UsesTrimEditLists(source);
        var stem = Path.Combine(Path.GetDirectoryName(path)!, $".kadr-{Guid.NewGuid():N}");
        var temporary = stem + Path.GetExtension(path);
        var metadata = stem + ".txt";
        try
        {
            await WriteChapterMetadata(metadata, container, chapters, length, token);
            var args = new List<string> { "-v", "error", "-xerror", "-nostdin", "-n" };
            var seek = edits && start > TimeSpan.Zero ? await ReadDecodeStart(source, start, token) : start;
            if (seek > TimeSpan.Zero) args.AddRange(["-ss", Seconds(seek)]);
            // Seeking uses decode order. Shift presentation by the full selected start
            // so any earlier reference pictures stay hidden by the edit list.
            if (seek < start) args.AddRange(["-itsoffset", Seconds(seek - start)]);
            args.AddRange(["-i", path]);
            MapStreams(args, original, metadata, container);
            if (edits)
            {
                args.AddRange(["-use_editlist", "1"]);
                // Allow the decoder to finish reordered pictures at the right boundary.
                if (end < duration) args.AddRange(["-t", Seconds(length + original.Timing.FrameDuration * 4)]);
            }
            else
            {
                // Input seeking may return an earlier keyframe. Drop complete packets
                // outside the selection without altering any compressed payload.
                var drop = $"noise=drop='lt(pts,0)+gte(pts*tb,{Seconds(length)}-0.000001)'";
                args.AddRange(["-t", Seconds(length), "-bsf:V:0", drop, "-bsf:a", drop, "-avoid_negative_ts", "disabled"]);
            }
            args.AddRange(["-f", container, temporary]);
            using var result = await Run("ffmpeg", token, args.ToArray());
            // Stream copy can expose trailing reordered samples even when keeping the
            // original right boundary.
            TimeSpan? presentationDuration = edits
                ? Mp4ChapterTracks.LimitPresentation(temporary, length) : null;
            if (container == "asf")
                await Task.Run(() => AsfChapterMarkers.Write(temporary, chapters, token), token);

            var updated = await Read(temporary, token);
            // FFprobe can count a track's leading empty edit twice in the format duration.
            if (presentationDuration is { } presentation)
                updated = updated with { Timing = updated.Timing with { Duration = presentation } };
            if (VerificationError(updated, original, chapters) is { } error) throw new IOException(error);
            var tolerance = edits ? TimeSpan.FromMilliseconds(5) : TimeSpan.FromMilliseconds(120);
            if (updated.Timing.VideoCount != 1 || updated.Timing.Rotation != original.Timing.Rotation)
                throw new IOException(MediaText.Get("После обрезки изменилось число видеодорожек или поворот видео.",
                    "Trimming changed the video track count or rotation."));
            var actual = updated.Timing.Duration;
            var matches = actual > TimeSpan.Zero && (actual - length).Duration() <= tolerance;
            if (!matches && edits && end == duration && actual > TimeSpan.Zero && actual < length)
                matches = await MatchesMediaTail(source, start, temporary, updated.Timing, token);
            if (!matches)
                throw new IOException(MediaText.Get(
                    $"Не удалось подтвердить границы фрагмента. Выбрано {length.TotalSeconds:F3} с, записано {actual.TotalSeconds:F3} с. Исходный файл сохранён.",
                    $"Could not verify clip boundaries. Selected {length.TotalSeconds:F3} s, wrote {actual.TotalSeconds:F3} s. The original is unchanged."));
            // Read a frame before committing. A container can be readable even if its first GOP is broken.
            using var check = await Run("ffmpeg", token, "-v", "error", "-xerror", "-nostdin", "-abort_on",
                "empty_output", "-i", temporary, "-map", "0:V:0", "-frames:v", "1", "-f", "null", "-");
            token.ThrowIfCancellationRequested();
            ReplaceVerified(temporary, path, original.Version);
            return new ChapterDocument(path, updated with { Version = Version(path) });
        }
        finally
        {
            foreach (var file in new[] { metadata, temporary })
                try { File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    // An existing edit list can outlast the last sample. Only for an untouched
    // right edge, prove that remuxing removed empty time and no selected media.
    internal static async Task<bool> MatchesMediaTail(ChapterDocument source, TimeSpan start,
        string temporary, VideoTiming output, CancellationToken token)
    {
        var expected = await ReadMediaTail(source.Path, source.Info.Timing.Start + start, token);
        var saved = await ReadMediaTail(temporary, output.Start, token);
        var tolerance = TimeSpan.FromMilliseconds(1);
        if (expected.Video.Count == 0 || expected.Video.Count != saved.Video.Count ||
            expected.Ends.Count != saved.Ends.Count) return false;
        for (int i = 0; i < expected.Video.Count; i++)
        {
            var frame = expected.Video[i];
            var copy = saved.Video[i];
            if (frame.Size != copy.Size || (frame.Time - copy.Time).Duration() > tolerance) return false;
        }
        // Audio can be repacketized (e.g. PCM in MOV). Compare each track's
        // actual end, including the duration of its last packet.
        return expected.Ends.Values.Zip(saved.Ends.Values).All(pair =>
            (pair.First - pair.Second).Duration() <= tolerance && pair.First <= output.Duration + tolerance);
    }

    private static async Task<(List<(TimeSpan Time, int Size)> Video, SortedDictionary<int, TimeSpan> Ends)>
        ReadMediaTail(string path, TimeSpan origin, CancellationToken token)
    {
        using var packets = await Run("ffprobe", token, "-v", "error", "-show_entries",
            "packet=codec_type,stream_index,pts_time,duration_time,size,flags", "-of", "csv=p=0", path)
            .ConfigureAwait(false);
        using var reader = new StreamReader(packets);
        var video = new List<(TimeSpan, int)>();
        var ends = new SortedDictionary<int, TimeSpan>();
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            var fields = line.Split(',');
            if (fields[0] is not ("video" or "audio")) continue;
            if (fields.Length < 6) return ([], new());
            if (fields[5].Contains('D')) continue;
            if (!int.TryParse(fields[1], out var track) ||
                !double.TryParse(fields[2], NumberStyles.Float, Invariant, out var pts) ||
                !double.TryParse(fields[3], NumberStyles.Float, Invariant, out var duration) ||
                !int.TryParse(fields[4], out var size)) return ([], new());
            var time = TimeSpan.FromSeconds(pts) - origin;
            if (time < TimeSpan.Zero) continue;
            if (fields[0] == "video") video.Add((time, size));
            var end = time + TimeSpan.FromSeconds(duration);
            if (end > ends.GetValueOrDefault(track)) ends[track] = end;
        }
        return (video, ends);
    }

    private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("F6", Invariant);
}
