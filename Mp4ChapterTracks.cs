using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Kadr;

internal static class Mp4ChapterTracks
{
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

    private static IEnumerable<(string Type, long End)> Children(BinaryReader reader, long end)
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
            yield return (type, start + size);
            file.Position = start + size;
        }
    }

    private static uint ReadUInt32(BinaryReader reader) => BinaryPrimitives.ReadUInt32BigEndian(reader.ReadBytes(4));
}
