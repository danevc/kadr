namespace Kadr;

public sealed class ChapterDocument
{
    internal ChapterDocument(string path, MediaInfo info)
    {
        Path = path;
        Info = info;
        Chapters = info.Chapters.AsReadOnly();
    }

    public string Path { get; }
    public IReadOnlyList<Chapter> Chapters { get; }
    internal MediaInfo Info { get; }
}

public static class ChapterStore
{
    public static bool CanWrite(string? path) => MediaFiles.CanWriteChapters(path);

    public static async Task<ChapterDocument> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        path = System.IO.Path.GetFullPath(path);
        var info = await MediaFiles.Read(path, cancellationToken).ConfigureAwait(false);
        return new ChapterDocument(path, info);
    }

    public static async Task<ChapterDocument> WriteAsync(ChapterDocument original, IReadOnlyList<Chapter> chapters,
        TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(chapters);
        var snapshot = chapters.OrderBy(chapter => chapter.Start).ToArray();
        var updated = await MediaFiles.Write(original.Path, original.Info, snapshot, duration, cancellationToken)
            .ConfigureAwait(false);
        return new ChapterDocument(original.Path, updated);
    }
}
