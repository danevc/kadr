using System.Windows;

namespace Kadr;

public partial class ImportChaptersWindow : Window
{
    private readonly TimeSpan duration;
    internal List<Chapter> Chapters { get; private set; } = [];

    public ImportChaptersWindow(Window? owner, TimeSpan duration)
    {
        InitializeComponent();
        UiText.Attach(Resources);
        if (owner is not null) Owner = owner;
        this.duration = duration;
        Loaded += (_, _) => Input.Focus();
    }

    private void Import(object sender, RoutedEventArgs e)
    {
        if (ChapterText.TryParse(Input.Text, duration, out var chapters, out var error))
        {
            Chapters = chapters;
            DialogResult = true;
            return;
        }
        Error.Text = error;
        Error.Visibility = Visibility.Visible;
    }
}
