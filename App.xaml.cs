using System;
using System.Windows;

namespace AIPanel;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool startup = false;
        if (e.Args != null)
        {
            foreach (string arg in e.Args)
            {
                if (string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase))
                {
                    startup = true;
                    break;
                }
            }
        }

        var window = new MainWindow(startup);
        MainWindow = window;
        if (startup)
        {
            window.ShowInTaskbar = false;
            window.WindowState = WindowState.Minimized;
        }
        window.Show();
    }
}
