using System.Globalization;

namespace Kadr;

internal static class MediaText
{
    private static readonly AsyncLocal<string?> Language = new();

    internal static string Get(string russian, string english) =>
        (Language.Value ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) == "ru" ? russian : english;

    internal static IDisposable Use(string language)
    {
        var scope = new LanguageScope(Language.Value);
        Language.Value = language;
        return scope;
    }

    private sealed class LanguageScope(string? previous) : IDisposable
    {
        public void Dispose() => Language.Value = previous;
    }
}
