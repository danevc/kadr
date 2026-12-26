using System.IO;
using System.Windows;

namespace Kadr;

public partial class SettingsWindow : Window
{
    internal PlayerSettings Settings { get; private set; }

    internal SettingsWindow(Window owner, PlayerSettings settings)
    {
        InitializeComponent();
        UiText.Attach(Resources);
        Owner = owner;
        Settings = settings;
        RememberPosition.IsChecked = settings.RememberPosition;
        StartMuted.IsChecked = settings.StartMuted;
        ShowAmbientGlow.IsChecked = settings.ShowAmbientGlow;
        Russian.IsChecked = settings.Language == "ru";
        English.IsChecked = settings.Language == "en";
        SeekMin.Text = Seconds(1);
        SeekMax.Text = Seconds(60);
        SeekStep.Value = settings.SeekSeconds;
        SeekValue.Text = Seconds(settings.SeekSeconds);
    }

    private static string Seconds(int value) => $"{value} {UiText.Get("с", "s")}";

    private void SeekStepChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SeekValue is not null) SeekValue.Text = Seconds((int)e.NewValue);
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        var settings = new PlayerSettings(RememberPosition.IsChecked == true,
            (int)SeekStep.Value, StartMuted.IsChecked == true)
        {
            ShowAmbientGlow = ShowAmbientGlow.IsChecked == true,
            Language = English.IsChecked == true ? "en" : "ru"
        };
        try
        {
            settings.Save();
            Settings = settings;
            DialogResult = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error.Text = UiText.Get("Не удалось записать настройки. Проверьте доступ к папке профиля.",
                "Could not save settings. Check access to your profile folder.");
            Error.Visibility = Visibility.Visible;
        }
    }
}
