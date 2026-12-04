using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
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
        Opened += (_, _) =>
        {
            // Mica (Windows 11) / Acrylic (macOS) when available, solid colour otherwise.
            SolidBackground.IsVisible = ActualTransparencyLevel == WindowTransparencyLevel.None;
            _vm.Start();
        };
        _vm.Dialog.PropertyChanged += OnDialogChanged;
    }

    private void OnDialogChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Safe default: focus "Cancel" so pressing Enter never deletes anything by accident.
        if (e.PropertyName == nameof(DialogViewModel.IsOpen) && _vm.Dialog.IsOpen)
            Dispatcher.UIThread.Post(() => CloseButton.Focus());
    }
}
