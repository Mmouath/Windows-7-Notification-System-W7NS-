using System.Configuration;
using System.Data;
using System.Windows;

namespace W7NS.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var background = e.Args.Any(arg => string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow(startHidden: background);
        MainWindow = window;
        if (!background) window.Show();
    }
}

