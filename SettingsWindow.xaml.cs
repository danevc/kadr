using System.IO;
using System.Windows;

namespace Kadr;

public partial class SettingsWindow : Window
{
    internal PlayerSettings Settings { get; private set; }

    internal SettingsWindow(Window owner, PlayerSettings settings)
    {
        InitializeComponent();
        Owner = owner;
        Settings = settings;
        RememberPosition.IsChecked = settings.RememberPosition;
        StartMuted.IsChecked = settings.StartMuted;
        ShowAmbientGlow.IsChecked = settings.ShowAmbientGlow;
        SeekOne.IsChecked = settings.SeekSeconds == 1;
        SeekFive.IsChecked = settings.SeekSeconds == 5;
        SeekThirty.IsChecked = settings.SeekSeconds == 30;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        var settings = new PlayerSettings(RememberPosition.IsChecked == true,
            SeekOne.IsChecked == true ? 1 : SeekThirty.IsChecked == true ? 30 : 5, StartMuted.IsChecked == true)
        {
            ShowAmbientGlow = ShowAmbientGlow.IsChecked == true
        };
        try
        {
            settings.Save();
            Settings = settings;
            DialogResult = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error.Text = "Не удалось записать настройки. Проверьте доступ к папке профиля.";
            Error.Visibility = Visibility.Visible;
        }
    }
}
