using System.Windows;

namespace Kadr;

public partial class ConfirmDeleteWindow : Window
{
    public ConfirmDeleteWindow(Window owner, string details)
    {
        InitializeComponent();
        Owner = owner;
        Details.Text = details;
    }

    private void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
