using System.Windows;

namespace Kadr;

public partial class App : Application
{
    private void Start(object sender, StartupEventArgs e)
    {
        var paths = e.Args.Where(System.IO.File.Exists).ToArray();
        if (paths.Length == 0) new MainWindow().Show();
        foreach (var path in paths) new MainWindow(path).Show();
    }
}
