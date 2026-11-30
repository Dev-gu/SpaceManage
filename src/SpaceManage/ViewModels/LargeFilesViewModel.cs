using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Threading;
using SpaceManage.Core;

namespace SpaceManage.ViewModels;

public sealed class OptionViewModel : ObservableObject
{
    private bool _isSelected;
    public required string Label { get; init; }
    public long Value { get; init; }
    public string? Detail { get; init; }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

public sealed class LargeFileItem : ObservableObject
{
    private bool _isSelected;

    public LargeFileItem(FileEntry e)
    {
        Path = e.FullPath;
        Name = System.IO.Path.GetFileName(e.FullPath);
        Folder = System.IO.Path.GetDirectoryName(e.FullPath) ?? "";
        Bytes = e.Length;
        Modified = e.LastWriteUtc.ToLocalTime();
        var ext = System.IO.Path.GetExtension(e.FullPath);
        TypeText = string.IsNullOrEmpty(ext) ? "File" : ext.TrimStart('.').ToUpperInvariant() + " file";
        Glyph = GlyphFor(ext);
        ProtectedReason = LargeFileScanner.ProtectionReason(e.FullPath, e.Attributes);
        ShowCommand = new RelayCommand(() => Shell.ShowInExplorer(Path));
    }

    public string Path { get; }
    public string Name { get; }
    public string Folder { get; }
    public long Bytes { get; }
    public string SizeText => Format.Size(Bytes);
    public DateTime Modified { get; }
    public string ModifiedText => Modified.ToString("d");
    public string TypeText { get; }
    public string Glyph { get; }
    public string? ProtectedReason { get; }
    public bool IsProtected => ProtectedReason != null;
    public bool CanDelete => !IsProtected;
    public RelayCommand ShowCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value && CanDelete);
    }

    private static string GlyphFor(string ext) => ext.ToLowerInvariant() switch
    {
        ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm" or ".m4v" => "",
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".psd" or ".raw" or ".heic" or ".exr" or ".hdr" => "",
        ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".m4a" => "",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".cab" => "",
        ".iso" or ".img" or ".vhd" or ".vhdx" or ".vmdk" or ".qcow2" => "",
        ".exe" or ".msi" or ".msix" or ".appx" => "",
        ".sys" or ".dll" => "",
        ".pdf" or ".doc" or ".docx" or ".txt" or ".xlsx" or ".pptx" => "",
        _ => "",
    };
}

public sealed class LargeFilesViewModel : ObservableObject
{
    private readonly DialogViewModel _dialog;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _watch = new();
    private CancellationTokenSource? _cts;
    private LargeFileScanProgress? _progress;
    private bool _isSearching;
    private string _statusText = "Choose drives and a minimum size, then search.";
    private string _filter = "";
    private bool _hasSearched;

    public ObservableCollection<OptionViewModel> Drives { get; } = new();
    public ObservableCollection<OptionViewModel> MinSizes { get; } = new();
    public ObservableCollection<LargeFileItem> Results { get; } = new();
    public ICollectionView ResultsView { get; }

    public RelayCommand SearchCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand DeleteSelectedCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }

    public LargeFilesViewModel(DialogViewModel dialog)
    {
        _dialog = dialog;
        ResultsView = CollectionViewSource.GetDefaultView(Results);
        ResultsView.Filter = o => o is LargeFileItem f && (Filter.Length == 0 ||
            f.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
            f.Folder.Contains(Filter, StringComparison.OrdinalIgnoreCase));

        foreach (var d in HomeViewModel.GetFixedDrives())
        {
            string label;
            try { label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel; } catch { label = "Local Disk"; }
            Drives.Add(new OptionViewModel { Label = d.Name.TrimEnd('\\'), Detail = label, IsSelected = true });
        }

        MinSizes.Add(new OptionViewModel { Label = "50 MB", Value = 50L << 20 });
        MinSizes.Add(new OptionViewModel { Label = "100 MB", Value = 100L << 20, IsSelected = true });
        MinSizes.Add(new OptionViewModel { Label = "500 MB", Value = 500L << 20 });
        MinSizes.Add(new OptionViewModel { Label = "1 GB", Value = 1L << 30 });
        MinSizes.Add(new OptionViewModel { Label = "5 GB", Value = 5L << 30 });

        SearchCommand = RelayCommand.Async(SearchAsync, () => !IsSearching && Drives.Any(d => d.IsSelected));
        StopCommand = new RelayCommand(() => _cts?.Cancel(), () => IsSearching);
        DeleteSelectedCommand = RelayCommand.Async(DeleteSelectedAsync, () => !IsSearching && SelectedCount > 0);
        ClearSelectionCommand = new RelayCommand(() => { foreach (var r in Results) r.IsSelected = false; });

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => UpdateProgress();
    }

    public bool IsSearching { get => _isSearching; private set { if (Set(ref _isSearching, value)) RelayCommand.Refresh(); } }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public bool HasSearched { get => _hasSearched; private set { Set(ref _hasSearched, value); OnPropertyChanged(nameof(ShowEmptyState)); } }
    public bool HasResults => Results.Count > 0;
    public bool ShowEmptyState => !HasResults && !IsSearching;

    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value ?? "")) ResultsView.Refresh(); }
    }

    public int SelectedCount => Results.Count(r => r.IsSelected);
    public long SelectedBytes => Results.Where(r => r.IsSelected).Sum(r => r.Bytes);
    public string SelectionText => SelectedCount == 0
        ? (HasResults ? $"{Format.Count(Results.Count, "file", "files")} · {Format.Size(Results.Sum(r => r.Bytes))} in total" : "")
        : $"{Format.Count(SelectedCount, "file", "files")} selected · {Format.Size(SelectedBytes)}";
    public bool HasSelection => SelectedCount > 0;

    private const int MaxResults = 500;

    private async Task SearchAsync()
    {
        var roots = Drives.Where(d => d.IsSelected).Select(d => d.Label + "\\").ToList();
        if (roots.Count == 0) return;
        long min = MinSizes.FirstOrDefault(m => m.IsSelected)?.Value ?? 100L << 20;

        ClearResults();
        _cts = new CancellationTokenSource();
        _progress = new LargeFileScanProgress();
        IsSearching = true;
        OnPropertyChanged(nameof(ShowEmptyState));
        _watch.Restart();
        _timer.Start();

        List<FileEntry> found;
        bool cancelled = false;
        try
        {
            found = await LargeFileScanner.FindAsync(roots, min, MaxResults, _progress, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            found = new();
            cancelled = true;
        }
        finally
        {
            _timer.Stop();
            _watch.Stop();
        }

        foreach (var f in found)
        {
            var item = new LargeFileItem(f);
            item.PropertyChanged += OnItemChanged;
            Results.Add(item);
        }
        IsSearching = false;
        HasSearched = true;
        var seen = _progress.FilesSeen;
        StatusText = cancelled
            ? "Search stopped."
            : $"Checked {seen:N0} files in {_watch.Elapsed.TotalSeconds:0.#} seconds. " +
              (found.Count == 0 ? "No files matched that size." :
               found.Count >= MaxResults ? $"Showing the {MaxResults} largest." : $"Found {Format.Count(found.Count, "file", "files")}.");
        SelectionChanged();
    }

    private void UpdateProgress()
    {
        if (_progress == null) return;
        var folder = _progress.CurrentFolder;
        StatusText = $"Checked {_progress.FilesSeen:N0} files…" + (string.IsNullOrEmpty(folder) ? "" : $"  {folder}");
    }

    private void ClearResults()
    {
        foreach (var r in Results) r.PropertyChanged -= OnItemChanged;
        Results.Clear();
        SelectionChanged();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LargeFileItem.IsSelected)) SelectionChanged();
    }

    private void SelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowEmptyState));
        RelayCommand.Refresh();
    }

    private async Task DeleteSelectedAsync()
    {
        var items = Results.Where(r => r.IsSelected && r.CanDelete).ToList();
        if (items.Count == 0) return;

        var lines = items.Take(8).Select(i => new DialogLine(i.Name, i.SizeText)).ToList();
        if (items.Count > 8) lines.Add(new DialogLine($"…and {items.Count - 8} more", ""));
        bool ok = await _dialog.ShowAsync(
            "Move to the Recycle Bin?",
            "These files will be moved to the Recycle Bin, so you can still restore them.",
            "Move to Recycle Bin", "Cancel", lines,
            new DialogLine("Total", Format.Size(items.Sum(i => i.Bytes))),
            "The space is freed when you empty the Recycle Bin (you can do that on the Cleanup page). " +
            "If a file is too big for the Recycle Bin, Windows asks before deleting it permanently.",
            destructive: true);
        if (!ok) return;

        var owner = Application.Current.MainWindow is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero;
        var paths = items.Select(i => i.Path).ToList();
        // Shell file operations can show Windows prompts, so they run on the UI (STA) thread.
        Shell.SendToRecycleBin(paths, owner);
        await Task.Yield();

        int removed = 0;
        foreach (var i in items)
        {
            if (!File.Exists(i.Path))
            {
                i.PropertyChanged -= OnItemChanged;
                Results.Remove(i);
                removed++;
            }
        }
        StatusText = removed == items.Count
            ? $"Moved {Format.Count(removed, "file", "files")} to the Recycle Bin."
            : $"Moved {removed} of {items.Count} files. The rest are in use or were kept.";
        SelectionChanged();
    }
}
