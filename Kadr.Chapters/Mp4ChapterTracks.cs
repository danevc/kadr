using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Kadr;

internal static class Mp4ChapterTracks
{
    public static void RotateVideo(string path, int degrees)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var reader = new BinaryReader(file);
        var matrices = new List<long>();
        foreach (var movie in Children(reader, file.Length).Where(box => box.Type == "moov"))
        foreach (var track in Children(reader, movie.End).Where(box => box.Type == "trak"))
        {
            var video = false;
            long matrix = -1;
            foreach (var child in Children(reader, track.End))
            {
                if (child.Type == "tkhd" && child.End - child.Payload >= 84)
                {
                    var version = reader.ReadByte();
                    var offset = version == 0 ? 40 : 52;
                    if (version <= 1 && child.End - child.Payload >= offset + 44)
                        matrix = child.Payload + offset;
                }
                if (child.Type != "mdia") continue;
                foreach (var handler in Children(reader, child.End).Where(box => box.Type == "hdlr"))
                {
                    if (handler.End - handler.Payload < 12) continue;
                    file.Position = handler.Payload + 8;
                    video |= reader.ReadBytes(4).AsSpan().SequenceEqual("vide"u8);
                }
            }
            if (video) matrices.Add(matrix);
        }

        if (matrices.Count != 1 || matrices[0] < 0)
            throw new IOException(MediaText.Get("Для записи поворота нужна одна видеодорожка с поддерживаемым заголовком.",
                "Saving rotation requires one video track with a supported header."));

        file.Position = matrices[0];
        var matrixBytes = reader.ReadBytes(36);
        Span<int> matrixValues = stackalloc int[9];
        for (var index = 0; index < matrixValues.Length; index++)
            matrixValues[index] = BinaryPrimitives.ReadInt32BigEndian(matrixBytes.AsSpan(index * 4));

        if (matrixValues[2] != 0 || matrixValues[5] != 0 || matrixValues[8] != 1 << 30)
            throw new IOException(MediaText.Get("В файле уже есть неподдерживаемое преобразование видео.",
                "The file already contains an unsupported video transformation."));

        // The track matrix uses row vectors. Compose a clockwise turn in display coordinates.
        for (var index = 0; index < matrixValues.Length; index += 3)
        {
            var x = matrixValues[index];
            var y = matrixValues[index + 1];
            (x, y) = degrees switch
            {
                90 => (checked(-y), x),
                180 => (checked(-x), checked(-y)),
                270 => (y, checked(-x)),
                _ => throw new ArgumentOutOfRangeException(nameof(degrees))
            };
            BinaryPrimitives.WriteInt32BigEndian(matrixBytes.AsSpan(index * 4), x);
            BinaryPrimitives.WriteInt32BigEndian(matrixBytes.AsSpan((index + 1) * 4), y);
        }
        file.Position = matrices[0];
        file.Write(matrixBytes);
    }

    public static void WriteWithoutRemux(string source, string destination, IReadOnlyList<Chapter> chapters)
    {
        using var input = File.OpenRead(source);
        using var reader = new BinaryReader(input);
        var boxes = Children(reader, input.Length).ToArray();
        var movies = boxes.Where(b => b.Type == "moov").ToArray();
        if (movies.Length != 1 || boxes[^1].End != input.Length || boxes.Any(b => b.Type is "moof" or "mfra"))
            throw new IOException(MediaText.Get("Не удалось безопасно обновить главы в этом MP4.", "Could not safely update the chapters in this MP4."));
        foreach (var box in boxes)
        {
            input.Position = box.Start;
            if (ReadUInt32(reader) == 0) throw new IOException(MediaText.Get("MP4 содержит блок неопределённого размера.", "The MP4 contains a box with an unspecified size."));
        }
        var movie = movies[0];
        // Reuse the original movie header and leave media bytes at their original offsets.
        using var content = new MemoryStream();
        using var userData = new MemoryStream();
        input.Position = movie.Payload;
        foreach (var child in Children(reader, movie.End))
        {
            if (child.Type == "udta")
            {
                foreach (var item in Children(reader, child.End))
                    if (item.Type != "chpl") userData.Write(ReadBox(reader, item));
            }
            else
            {
                var bytes = ReadBox(reader, child);
                if (child.Type == "trak")
                {
                    input.Position = child.Payload;
                    foreach (var reference in Children(reader, child.End).Where(b => b.Type == "tref"))
                    foreach (var entry in Children(reader, reference.End).Where(b => b.Type == "chap"))
                        "free"u8.CopyTo(bytes.AsSpan(checked((int)(entry.Start - child.Start + 4)), 4));
                }
                content.Write(bytes);
            }
        }
        if (chapters.Count > 0)
        {
            if (chapters.Count > 255) throw new IOException(MediaText.Get("Этот способ записи поддерживает до 255 таймкодов.", "This writing method supports up to 255 chapters."));
            using var chapterData = new MemoryStream();
            chapterData.Write([1, 0, 0, 0, 0, 0, 0, 0, (byte)chapters.Count]);
            var timestamp = new byte[8];
            foreach (var chapter in chapters)
            {
                var name = Encoding.UTF8.GetBytes(chapter.Name);
                if (name.Length > 255) throw new IOException(MediaText.Get("Сократите название таймкода для записи в этот MP4.", "Shorten the chapter title to save it to this MP4."));
                BinaryPrimitives.WriteInt64BigEndian(timestamp, chapter.Start.Ticks);
                chapterData.Write(timestamp);
                chapterData.WriteByte((byte)name.Length);
                chapterData.Write(name);
            }
            WriteBox(userData, "chpl", chapterData.ToArray());
        }
        if (userData.Length > 0) WriteBox(content, "udta", userData.ToArray());
        using var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write);
        input.Position = 0;
        input.CopyTo(output);
        if (movie.End == input.Length) output.SetLength(movie.Start);
        else
        {
            output.Position = movie.Start + 4;
            output.Write("free"u8);
        }
        output.Position = output.Length;
        WriteBox(output, "moov", content.ToArray());
    }

    private static byte[] ReadBox(BinaryReader reader, (string Type, long Start, long Payload, long End) box)
    {
        reader.BaseStream.Position = box.Start;
        return reader.ReadBytes(checked((int)(box.End - box.Start)));
    }

    private static void WriteBox(Stream stream, string type, byte[] payload)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, checked((uint)payload.Length + 8));
        stream.Write(size);
        stream.Write(Encoding.ASCII.GetBytes(type));
        stream.Write(payload);
    }

    // Track references distinguish chapter text from unrelated data and subtitle streams.
    public static HashSet<uint> Read(string path)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new BinaryReader(file);
        var tracks = new HashSet<uint>();
        foreach (var movie in Children(reader, file.Length).Where(box => box.Type == "moov"))
        foreach (var track in Children(reader, movie.End).Where(box => box.Type == "trak"))
        foreach (var reference in Children(reader, track.End).Where(box => box.Type == "tref"))
        foreach (var chapters in Children(reader, reference.End).Where(box => box.Type == "chap"))
            while (file.Position + 4 <= chapters.End) tracks.Add(ReadUInt32(reader));
        return tracks;
    }

    private static IEnumerable<(string Type, long Start, long Payload, long End)> Children(BinaryReader reader, long end)
    {
        var file = reader.BaseStream;
        while (file.Position <= end - 8)
        {
            var start = file.Position;
            long size = ReadUInt32(reader);
            var type = Encoding.ASCII.GetString(reader.ReadBytes(4));
            if (size == 1 && file.Position <= end - 8)
                size = BinaryPrimitives.ReadInt64BigEndian(reader.ReadBytes(8));
            if (size == 0) size = end - start;
            if (size < file.Position - start || size > end - start) yield break;
            yield return (type, start, file.Position, start + size);
            file.Position = start + size;
        }
    }

    private static uint ReadUInt32(BinaryReader reader) => BinaryPrimitives.ReadUInt32BigEndian(reader.ReadBytes(4));

    // FFmpeg stops stream copy in decoding order. Keep the references for B-frames but
    // limit presentation of each track in the newly muxed file to the selected duration.
    internal static TimeSpan LimitPresentation(string temporary, TimeSpan duration)
    {
        using var file = File.Open(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var reader = new BinaryReader(file);
        var movie = Children(reader, file.Length).Single(box => box.Type == "moov");
        file.Position = movie.Payload;
        var children = Children(reader, movie.End).ToArray();
        var header = children.Single(box => box.Type == "mvhd");
        file.Position = header.Payload;
        var wide = reader.ReadByte() == 1;
        file.Position = header.Payload + (wide ? 20 : 12);
        var timescale = ReadUInt32(reader);
        var limit = checked((long)Math.Round(duration.TotalSeconds * timescale));
        if (limit <= 0) throw new InvalidDataException();
        var movieDuration = LimitDuration(reader, wide, limit, header.End);

        foreach (var track in children.Where(box => box.Type == "trak"))
        {
            file.Position = track.Payload;
            foreach (var box in Children(reader, track.End))
            {
                if (box.Type == "tkhd")
                {
                    wide = reader.ReadByte() == 1;
                    file.Position = box.Payload + (wide ? 28 : 20);
                    LimitDuration(reader, wide, limit, box.End);
                }
                if (box.Type != "edts") continue;
                foreach (var edits in Children(reader, box.End).Where(item => item.Type == "elst"))
                {
                    wide = reader.ReadByte() == 1;
                    file.Position = edits.Payload + 4;
                    var count = ReadUInt32(reader);
                    var remaining = limit;
                    for (int i = 0; i < count; i++)
                    {
                        remaining -= LimitDuration(reader, wide, remaining, edits.End);
                        file.Position += wide ? 12 : 8; // media_time and playback rate
                    }
                }
            }
        }
        return TimeSpan.FromSeconds((double)movieDuration / timescale);
    }

    private static long LimitDuration(BinaryReader reader, bool wide, long limit, long end)
    {
        var stream = reader.BaseStream;
        var size = wide ? 8 : 4;
        if (stream.Position + size > end) throw new InvalidDataException();
        var original = wide ? BinaryPrimitives.ReadInt64BigEndian(reader.ReadBytes(8)) : ReadUInt32(reader);
        if (original < 0 || limit <= 0) throw new InvalidDataException();
        if (original <= limit) return original;
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, limit);
        stream.Position -= size;
        stream.Write(bytes[^size..]);
        return limit;
    }
}
