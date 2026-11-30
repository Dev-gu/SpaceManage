using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SpaceManage;

public partial class App : Application
{
    public static bool IsDarkTheme { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        IsDarkTheme = SystemUsesDarkTheme();
        if (IsDarkTheme)
            Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri("Themes/Dark.xaml", UriKind.Relative) };

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            while (ex.InnerException != null) ex = ex.InnerException;
            MessageBox.Show("SpaceManage could not start:\n\n" + ex.Message, "SpaceManage", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var inner = e.Exception;
        while (inner.InnerException != null) inner = inner.InnerException;
        MessageBox.Show("Something went wrong:\n\n" + inner.Message, "SpaceManage", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
