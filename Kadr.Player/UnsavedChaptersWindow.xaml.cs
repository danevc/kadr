using System.Windows;

namespace Kadr;

public partial class UnsavedChaptersWindow : Window
{
    internal MessageBoxResult Choice { get; private set; } = MessageBoxResult.Cancel;

    internal UnsavedChaptersWindow(Window? owner, bool confirmWrite = false, string heading = "ConfirmChapterWrite")
    {
        InitializeComponent();
        UiText.Attach(Resources);
        if (owner is not null) Owner = owner;
        if (confirmWrite)
        {
            Heading.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, heading);
            Title = Heading.Text;
            Question.Visibility = Visibility.Collapsed;
            DiscardButton.Visibility = Visibility.Collapsed;
            SaveChoice.SetResourceReference(System.Windows.Controls.ContentControl.ContentProperty, "Yes");
        }
    }

    private void Discard(object sender, RoutedEventArgs e)
    {
        Choice = MessageBoxResult.No;
        DialogResult = true;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        Choice = MessageBoxResult.Yes;
        DialogResult = true;
    }
}
