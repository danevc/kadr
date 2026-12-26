using System.Windows;

namespace Kadr;

internal static class UiText
{
    private static readonly ResourceDictionary Dictionaries = new();
    private static string language = "ru";
    public static event Action? Changed;

    public static string Get(string russian, string english) => language == "en" ? english : russian;

    public static void Attach(ResourceDictionary resources)
    {
        Use(language);
        resources.MergedDictionaries.Add(Dictionaries);
    }

    public static void Use(string value)
    {
        value = value == "en" ? "en" : "ru";
        if (Dictionaries.MergedDictionaries.Count != 0 && language == value) return;
        var replacement = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Kadr.Player;component/Localization/{value}.xaml", UriKind.Absolute) };
        language = value;
        if (Dictionaries.MergedDictionaries.Count == 0) Dictionaries.MergedDictionaries.Add(replacement);
        else Dictionaries.MergedDictionaries[0] = replacement;
        Changed?.Invoke();
    }
}
