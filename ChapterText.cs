using System.Globalization;
using System.Text.RegularExpressions;

namespace Kadr;

internal static class ChapterText
{
    private static readonly Regex Entry = new(@"^(?:(?<h>[0-9]{1,8}):)?(?<m>[0-9]{1,8}):(?<s>[0-5][0-9])(?:[.,](?<ms>[0-9]{1,3}))?\s+(?<name>.+)$");

    public static string Format(IEnumerable<Chapter> chapters) => string.Join(Environment.NewLine, chapters.Select(chapter =>
    {
        var (time, title) = chapter;
        var name = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (name.Length == 0) name = "Без названия";
        return FormattableString.Invariant($"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000} {name}");
    }));

    public static bool TryParse(string text, TimeSpan duration, out List<Chapter> chapters, out string error)
    {
        chapters = [];
        using var reader = new System.IO.StringReader(text);
        for (int number = 1; reader.ReadLine() is { } raw; number++)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var match = Entry.Match(line);
            var name = match.Groups["name"].Value.Trim();
            if (name.Length >= 2 && (name[0] is '-' or '–' or '—') && char.IsWhiteSpace(name[1]))
                name = name[1..].TrimStart();
            if (!match.Success || name.Length == 0)
            {
                error = $"Строка {number}. Ожидается время и название, например «1:25 Основная часть».";
                return false;
            }
            var hours = match.Groups["h"];
            var minutes = Number(match.Groups["m"].Value);
            if (hours.Success && minutes >= 60)
            {
                error = $"Строка {number}. В формате с часами минуты должны быть от 00 до 59.";
                return false;
            }
            var milliseconds = ((hours.Success ? Number(hours.Value) * 3600d : 0) +
                minutes * 60d + Number(match.Groups["s"].Value)) * 1000 +
                Number(match.Groups["ms"].Value.PadRight(3, '0'));
            if (milliseconds >= duration.TotalMilliseconds)
            {
                error = $"Строка {number}. Время выходит за пределы видео.";
                return false;
            }
            chapters.Add(new Chapter(TimeSpan.FromMilliseconds(milliseconds), name));
        }
        error = chapters.Count == 0 ? "Вставьте хотя бы один таймкод." : "";
        return chapters.Count > 0;
    }

    private static int Number(string value) => int.Parse(value, CultureInfo.InvariantCulture);
}
