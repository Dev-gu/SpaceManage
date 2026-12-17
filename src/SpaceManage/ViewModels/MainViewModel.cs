using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using SpaceManage.Core;

namespace SpaceManage.ViewModels;

public enum Page { Home, Cleanup, DeepClean, LargeFiles }

public sealed class MainViewModel : ObservableObject
{
    private Page _selectedPage = Page.Home;

    public DialogViewModel Dialog { get; } = new();
    public HomeViewModel Home { get; }
    public CleanupViewModel Cleanup { get; }
    public LargeFilesViewModel LargeFiles { get; }
    public DeepCleanViewModel DeepClean { get; }

    public bool IsElevated => Elevation.IsElevated;
    public bool CanElevate => Elevation.CanElevate;
    public RelayCommand RestartAsAdminCommand { get; }
    public RelayCommand NavigateCommand { get; }

    public MainViewModel()
    {
        Cleanup = new CleanupViewModel(Dialog);
        LargeFiles = new LargeFilesViewModel(Dialog);
        DeepClean = new DeepCleanViewModel(Dialog);
        Home = new HomeViewModel(this);
        RestartAsAdminCommand = RelayCommand.Async(RestartAsAdmin, () => CanElevate && !Cleanup.IsCleaning && !DeepClean.IsBusy);
        RelayCommand.ErrorHandler = msg => _ = Dialog.ShowAsync("Something went wrong", msg, "OK", "Close");
        NavigateCommand = new RelayCommand(p => { if (p is Page pg) SelectedPage = pg; else if (p is string s && Enum.TryParse<Page>(s, out var parsed)) SelectedPage = parsed; });
    }

    public Page SelectedPage
    {
        get => _selectedPage;
        set { if (Set(ref _selectedPage, value)) OnPropertyChanged(nameof(CurrentPage)); }
    }

    public object CurrentPage => SelectedPage switch
    {
        Page.Cleanup => Cleanup,
        Page.LargeFiles => LargeFiles,
        Page.DeepClean => DeepClean,
        _ => Home,
    };

    private async Task RestartAsAdmin()
    {
        if (LargeFiles.IsSearching) LargeFiles.StopCommand.Execute(null);
        if (DeepClean.IsSearching) DeepClean.StopCommand.Execute(null);
        bool ok = await Dialog.ShowAsync("Restart as administrator?",
            "Some cleanup locations, like Windows temporary files and Windows Update downloads, belong to the whole PC, and the Windows tools in Deep clean change Windows itself. " +
            "Windows will ask for permission, then SpaceManage reopens with access to them.",
            "Restart", "Not now");
        if (!ok) return;
        if (Elevation.RestartElevated() &&
            Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
            life.Shutdown();
    }

    public void Start()
    {
        Home.RefreshDrives();
        RelayCommand.Run(Cleanup.ScanAsync);
    }
}
