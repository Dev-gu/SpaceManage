using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using SpaceManage.Core;
using SpaceManage.ViewModels;

namespace SpaceManage;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        if (Elevation.IsElevated) Title = "SpaceManage (Administrator)";
        SourceInitialized += (_, _) => ApplyWindowChrome();
        Loaded += (_, _) => _vm.Start();
        _vm.Dialog.PropertyChanged += OnDialogChanged;
    }

    private void OnDialogChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Safe default: focus "Cancel" so pressing Enter never deletes anything by accident.
        if (e.PropertyName == nameof(DialogViewModel.IsOpen) && _vm.Dialog.IsOpen)
            Dispatcher.BeginInvoke(() => CloseButton.Focus());
    }

    /// <summary>Dark title bar to match the theme, and Mica on Windows 11 22H2+.</summary>
    private void ApplyWindowChrome()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        try
        {
            int dark = App.IsDarkTheme ? 1 : 0;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            if (Environment.OSVersion.Version.Build >= 22621)
            {
                int backdrop = Native.DWMSBT_MAINWINDOW;
                if (Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) == 0)
                {
                    var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                    Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
                    if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
                        target.BackgroundColor = Colors.Transparent;
                    Background = Brushes.Transparent;
                }
            }
        }
        catch
        {
            // Older Windows: keep the solid background.
        }
    }
}
