using System.Collections.ObjectModel;
using System.ComponentModel;
using SpaceManage.Core;

namespace SpaceManage.ViewModels;

public sealed class LocationViewModel
{
    public required string Path { get; init; }
    public required string Folder { get; init; }
    public required string Detail { get; init; }
    public bool Blocked { get; init; }
    public RelayCommand OpenCommand { get; }
    public LocationViewModel() => OpenCommand = new RelayCommand(() => Shell.OpenFolder(Folder!));
}

public enum CategoryState { Scanning, Ready, Cleaning, Cleaned }

public sealed class CategoryViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isExpanded;
    private long _bytes;
    private long _files;
    private CategoryState _state = CategoryState.Scanning;
    private bool _allBlocked;
    private bool _someBlocked;
    private bool _noAccess;
    private string? _resultText;

    public CleanupDefinition Definition { get; }
    public string Name => Definition.Name;
    public string Description => Definition.Description;
    public string Glyph => Definition.Glyph;
    public string? Note => Definition.Note;
    public bool HasNote => !string.IsNullOrEmpty(Note);
    public ObservableCollection<LocationViewModel> Locations { get; } = new();
    public bool HasLocations => Locations.Count > 0;

    public CategoryViewModel(CleanupDefinition def, bool selected)
    {
        Definition = def;
        _isSelected = selected;
    }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }

    public long Bytes { get => _bytes; private set { Set(ref _bytes, value); OnPropertyChanged(nameof(SizeText)); OnPropertyChanged(nameof(CanSelect)); OnPropertyChanged(nameof(CannotSelect)); } }
    public long Files { get => _files; private set => Set(ref _files, value); }

    public CategoryState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            OnPropertyChanged(nameof(IsScanning));
            OnPropertyChanged(nameof(IsWorking));
            OnPropertyChanged(nameof(SizeText));
            OnPropertyChanged(nameof(CanSelect));
            OnPropertyChanged(nameof(CannotSelect));
            OnPropertyChanged(nameof(SubText));
        }
    }

    public bool IsScanning => State == CategoryState.Scanning;
    public bool IsWorking => State is CategoryState.Scanning or CategoryState.Cleaning;
    public bool NeedsAdmin => _allBlocked && !_noAccess;
    public bool PartlyNeedsAdmin => _someBlocked && !_allBlocked;

    /// <summary>Selectable only when there is something to clean that we are allowed to clean.</summary>
    public bool CanSelect => State == CategoryState.Ready && Bytes > 0 && !_allBlocked;
    public bool CannotSelect => !CanSelect;
    public bool WillClean => CanSelect && IsSelected;

    public string SizeText => State switch
    {
        CategoryState.Scanning => "Scanning…",
        CategoryState.Cleaning => "Cleaning…",
        _ when _noAccess => "No access",
        _ when _allBlocked => "Needs admin",
        _ => Bytes == 0 ? "Clean" : Format.Size(Bytes),
    };

    public string SubText
    {
        get
        {
            if (_resultText != null) return _resultText;
            if (State == CategoryState.Scanning) return "";
            if (Definition.Kind == CleanupKind.RecycleBin) return Format.Count(Files, "item", "items");
            if (_noAccess) return Platform.IsMac ? "Allow Full Disk Access to include this" : "Can't read this folder";
            if (_allBlocked) return "Restart as administrator to scan this";
            if (Files == 0) return "Nothing to clean";
            return Format.Count(Files, "file", "files") + (PartlyNeedsAdmin ? " · some locations need admin" : "");
        }
    }

    public void Apply(CategoryMeasurement m, bool keepResult = false)
    {
        Locations.Clear();
        foreach (var l in m.Locations)
        {
            Locations.Add(new LocationViewModel
            {
                Path = l.Location.Pattern == "*" ? l.Location.Path : System.IO.Path.Combine(l.Location.Path, l.Location.Pattern),
                Folder = l.Location.Path,
                Detail = l.Block switch { BlockReason.NeedsAdmin => "Needs admin", BlockReason.NoAccess => "No access", _ => Format.Size(l.Bytes) },
                Blocked = l.Blocked,
            });
        }
        _allBlocked = m.Locations.Count > 0 && m.Locations.All(l => l.Blocked);
        _noAccess = m.Locations.Count > 0 && m.Locations.All(l => l.Block == BlockReason.NoAccess);
        _someBlocked = m.Locations.Any(l => l.Blocked);
        if (!keepResult) _resultText = null;
        Files = m.Files;
        Bytes = m.Bytes;
        State = CategoryState.Ready;
        OnPropertyChanged(nameof(HasLocations));
        OnPropertyChanged(nameof(NeedsAdmin));
        OnPropertyChanged(nameof(PartlyNeedsAdmin));
        OnPropertyChanged(nameof(SubText));
        OnPropertyChanged(nameof(CanSelect));
        OnPropertyChanged(nameof(CannotSelect));
    }

    public void SetResult(CleanResult r)
    {
        _resultText = r.FilesSkipped > 0
            ? $"Freed {Format.Size(r.BytesFreed)} · {Format.Count(r.FilesSkipped, "file was", "files were")} in use and skipped"
            : $"Freed {Format.Size(r.BytesFreed)}";
        OnPropertyChanged(nameof(SubText));
    }
}

public sealed class CategoryGroupViewModel
{
    public required string Name { get; init; }
    public ObservableCollection<CategoryViewModel> Items { get; } = new();
}

public sealed class CleanupViewModel : ObservableObject
{
    private readonly DialogViewModel _dialog;
    private readonly Dictionary<string, bool> _userSelections = new();
    private bool _isScanning;
    private bool _isCleaning;
    private string _statusText = "Not scanned yet";
    private string? _resultText;
    private bool _resultIsWarning;
    private CancellationTokenSource? _cts;

    public ObservableCollection<CategoryGroupViewModel> Groups { get; } = new();
    private IEnumerable<CategoryViewModel> All => Groups.SelectMany(g => g.Items);

    public RelayCommand ScanCommand { get; }
    public RelayCommand CleanCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }
    public RelayCommand DismissResultCommand { get; }

    public CleanupViewModel(DialogViewModel dialog)
    {
        _dialog = dialog;
        ScanCommand = RelayCommand.Async(ScanAsync, () => !IsBusy);
        CleanCommand = RelayCommand.Async(CleanAsync, () => !IsBusy && SelectedBytes > 0);
        SelectAllCommand = new RelayCommand(() => SetAll(true), () => !IsBusy);
        SelectNoneCommand = new RelayCommand(() => SetAll(false), () => !IsBusy);
        DismissResultCommand = new RelayCommand(() => ResultText = null);
    }

    public bool IsScanning { get => _isScanning; private set { if (Set(ref _isScanning, value)) BusyChanged(); } }
    public bool IsCleaning { get => _isCleaning; private set { if (Set(ref _isCleaning, value)) BusyChanged(); } }
    public bool IsBusy => IsScanning || IsCleaning;
    public bool HasScanned { get; private set; }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string? ResultText { get => _resultText; private set { Set(ref _resultText, value); OnPropertyChanged(nameof(HasResult)); } }
    public bool HasResult => !string.IsNullOrEmpty(ResultText);
    public bool ResultIsWarning { get => _resultIsWarning; private set => Set(ref _resultIsWarning, value); }

    public long TotalBytes => All.Where(c => c.State == CategoryState.Ready && !c.NeedsAdmin).Sum(c => c.Bytes);
    public long SelectedBytes => All.Where(c => c.WillClean).Sum(c => c.Bytes);
    public int SelectedCount => All.Count(c => c.WillClean);
    public string TotalText => HasScanned ? Format.Size(TotalBytes) : "—";
    public string SelectedText => SelectedCount == 0 ? "Nothing selected" : $"{Format.Size(SelectedBytes)} selected in {Format.Count(SelectedCount, "category", "categories")}";
    public string CleanButtonText => SelectedBytes > 0 ? $"Clean up {Format.Size(SelectedBytes)}" : "Clean up";

    private void BusyChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        RelayCommand.Refresh();
    }

    private void Totals()
    {
        OnPropertyChanged(nameof(TotalBytes));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(CleanButtonText));
        RelayCommand.Refresh();
    }

    private void SetAll(bool value)
    {
        foreach (var c in All) if (c.CanSelect) c.IsSelected = value;
    }

    public Task ScanAsync() => ScanAsync(rebuild: true);

    /// <param name="rebuild">True to re-detect installed apps; false to just re-measure the current list (after a cleanup).</param>
    private async Task ScanAsync(bool rebuild)
    {
        if (IsBusy) return;
        IsScanning = true;
        StatusText = rebuild ? "Scanning your PC…" : "Checking what's left…";
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        if (!rebuild && Groups.Count > 0)
        {
            foreach (var c in All) c.State = CategoryState.Scanning;
        }
        else
        {
            rebuild = true;
            foreach (var c in All) c.PropertyChanged -= OnCategoryChanged;
            Groups.Clear();
        }

        var defs = rebuild ? await Task.Run(CleanupCatalog.Build) : Array.Empty<CleanupDefinition>();
        foreach (var group in defs.GroupBy(d => d.Group))
        {
            var g = new CategoryGroupViewModel { Name = group.Key };
            foreach (var d in group)
            {
                var selected = _userSelections.TryGetValue(d.Id, out var s) ? s : d.SelectedByDefault;
                var vm = new CategoryViewModel(d, selected);
                vm.PropertyChanged += OnCategoryChanged;
                g.Items.Add(vm);
            }
            Groups.Add(g);
        }
        Totals();

        bool elevated = Elevation.IsElevated;
        using var gate = new SemaphoreSlim(4);
        var tasks = All.ToList().Select(async vm =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var m = await Task.Run(() => CleanupScanner.Measure(vm.Definition, elevated, ct), ct);
                vm.Apply(m, keepResult: !rebuild); // back on the UI thread
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                vm.Apply(new CategoryMeasurement(0, 0, Array.Empty<LocationMeasurement>()));
            }
            finally { gate.Release(); }
            Totals();
        });
        await Task.WhenAll(tasks);

        HasScanned = true;
        IsScanning = false;
        StatusText = $"Last scanned {DateTime.Now:t}";
        Totals();
    }

    private void OnCategoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CategoryViewModel.IsSelected) && sender is CategoryViewModel c)
        {
            if (!IsScanning || c.State == CategoryState.Ready) _userSelections[c.Definition.Id] = c.IsSelected;
            Totals();
        }
    }

    private async Task CleanAsync()
    {
        var selected = All.Where(c => c.WillClean).ToList();
        if (selected.Count == 0) return;

        var lines = selected.Select(c => new DialogLine(c.Name, Format.Size(c.Bytes))).ToList();
        bool hasRecycle = selected.Any(c => c.Definition.Kind == CleanupKind.RecycleBin);
        hasRecycle |= selected.Any(c => c.Definition.Id == "trash");
        string footnote = "Files that are in use right now are skipped. Your documents, photos and other personal files are never touched."
                          + (hasRecycle ? $" Emptying the {Platform.TrashName} can't be undone." : "");
        bool ok = await _dialog.ShowAsync(
            "Delete these files?",
            "SpaceManage will permanently delete the following cache and temporary files.",
            "Delete", "Cancel", lines, new DialogLine("Total", Format.Size(SelectedBytes)), footnote, destructive: true);
        if (!ok) return;

        IsCleaning = true;
        ResultText = null;
        long freed = 0, skipped = 0;
        bool elevated = Elevation.IsElevated;
        var ct = CancellationToken.None;
        foreach (var c in selected)
        {
            StatusText = $"Cleaning {c.Name}…";
            c.State = CategoryState.Cleaning;
            try
            {
                var r = await Task.Run(() => CleanupScanner.Clean(c.Definition, elevated, ct));
                freed += r.BytesFreed;
                skipped += r.FilesSkipped;
                c.State = CategoryState.Cleaned;
                c.SetResult(r);
            }
            catch (Exception)
            {
                c.State = CategoryState.Cleaned;
                skipped++;
            }
        }
        IsCleaning = false;

        ResultIsWarning = freed == 0 && skipped > 0;
        ResultText = skipped > 0
            ? $"Freed {Format.Size(freed)}. {Format.Count(skipped, "file was", "files were")} in use and left alone. Closing open apps and scanning again may free more."
            : $"All done. Freed {Format.Size(freed)}.";

        await ScanAsync(rebuild: false);
    }
}
