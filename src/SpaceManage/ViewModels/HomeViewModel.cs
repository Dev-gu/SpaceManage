using System.Collections.ObjectModel;
using System.ComponentModel;
using SpaceManage.Core;

namespace SpaceManage.ViewModels;

public sealed class DriveViewModel
{
    public required string Root { get; init; }
    public required string Title { get; init; }
    public long Total { get; init; }
    public long Free { get; init; }
    public long Used => Total - Free;
    public double PercentUsed => Total == 0 ? 0 : Used * 100.0 / Total;
    public bool IsLow => Total > 0 && Free < Total * 0.1;
    public string Summary => $"{Format.Size(Free)} free of {Format.Size(Total)}";
    public string UsedText => $"{Format.Size(Used)} used";
}

public sealed class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    public ObservableCollection<DriveViewModel> Drives { get; } = new();
    public CleanupViewModel Cleanup => _main.Cleanup;
    public RelayCommand ReviewCommand { get; }
    public RelayCommand LargeFilesCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public HomeViewModel(MainViewModel main)
    {
        _main = main;
        ReviewCommand = new RelayCommand(() => _main.SelectedPage = Page.Cleanup);
        LargeFilesCommand = new RelayCommand(() => _main.SelectedPage = Page.LargeFiles);
        RefreshCommand = new RelayCommand(async () => { RefreshDrives(); await _main.Cleanup.ScanAsync(); }, () => !_main.Cleanup.IsBusy);
        _main.Cleanup.PropertyChanged += OnCleanupChanged;
    }

    private void OnCleanupChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Free space changes after a cleanup.
        if (e.PropertyName == nameof(CleanupViewModel.IsCleaning) && !_main.Cleanup.IsCleaning) RefreshDrives();
    }

    public void RefreshDrives()
    {
        Drives.Clear();
        foreach (var d in GetFixedDrives())
        {
            Drives.Add(new DriveViewModel
            {
                Root = d.Name,
                Title = $"{SafeLabel(d)} ({d.Name.TrimEnd('\\')})",
                Total = d.TotalSize,
                Free = d.AvailableFreeSpace,
            });
        }
    }

    private static string SafeLabel(DriveInfo d)
    {
        try { return string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel; }
        catch { return "Local Disk"; }
    }

    public static List<DriveInfo> GetFixedDrives()
    {
        var result = new List<DriveInfo>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0) result.Add(d);
            }
            catch { }
        }
        return result;
    }
}
