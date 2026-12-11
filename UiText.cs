using System.Windows;

namespace Kadr;

internal static class UiText
{
    private static ResourceDictionary? dictionary;
    private static string language = "ru";
    public static event Action? Changed;

    public static string Get(string russian, string english) => language == "en" ? english : russian;

    public static void Use(string value)
    {
        if (dictionary is not null && language == value) return;
        var replacement = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Kadr;component/Localization/{value}.xaml", UriKind.Absolute) };
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (dictionary is not null) dictionaries.Remove(dictionary);
        dictionaries.Add(replacement);
        dictionary = replacement;
        language = value;
        Changed?.Invoke();
    }
}
