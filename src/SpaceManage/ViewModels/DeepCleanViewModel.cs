using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Threading;
using SpaceManage.Core;

namespace SpaceManage.ViewModels;

public enum DeepCleanTab { Unused, Windows, Safety }

public sealed class UnusedItemViewModel : ObservableObject
{
    private bool _isSelected;

    public UnusedItemViewModel(UnusedItem item)
    {
        Item = item;
        ShowCommand = new RelayCommand(() =>
        {
            if (item.IsFolder) Shell.OpenFolder(item.Path); else Shell.ShowInFileManager(item.Path);
        });
        ShowKeptCommand = new RelayCommand(() => { if (item.DuplicateOf != null) Shell.ShowInFileManager(item.DuplicateOf); });
    }

    public UnusedItem Item { get; }
    public string Name => System.IO.Path.GetFileName(Item.Path);
    public string Path => Item.Path;
    public string What => Item.What;
    public string Why => Item.Why;
    public long Bytes => Item.Bytes;
    public string SizeText => Format.Size(Item.Bytes);
    public string DetailText => Item.IsFolder ? Format.Count(Item.Files, "file", "files") : "";
    public string LastUsedText => "Last used " + UnusedFinder.Date(Item.LastUsedUtc);
    public bool IsSafe => Item.Confidence == Confidence.Safe;
    public bool IsReview => !IsSafe;
    public bool NeedsAdmin => Item.RequiresAdmin && !Elevation.IsElevated;
    public bool CanSelect => !NeedsAdmin;
    public bool HasDuplicateOf => Item.DuplicateOf != null;
    public string Glyph => Item.Kind switch
    {
        UnusedKind.BuildFolder => "IconCode",
        UnusedKind.OldInstaller => "IconArrowDownload",
        UnusedKind.Duplicate => "IconDocument",
        UnusedKind.AppLeftover => "IconApps",
        _ => "IconHardDrive",
    };
    public RelayCommand ShowCommand { get; }
    public RelayCommand ShowKeptCommand { get; }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value && CanSelect); }
}

public sealed class UnusedGroupViewModel : ObservableObject
{
    public required UnusedKind Kind { get; init; }
    public required string Title { get; init; }
    public required string Explanation { get; init; }
    public required string Glyph { get; init; }
    public List<UnusedItemViewModel> Items { get; } = new();
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }

    public UnusedGroupViewModel()
    {
        SelectAllCommand = new RelayCommand(() => { foreach (var i in Items) i.IsSelected = true; });
        SelectNoneCommand = new RelayCommand(() => { foreach (var i in Items) i.IsSelected = false; });
    }

    public long Bytes => Items.Sum(i => i.Bytes);
    public string Summary => $"{Format.Count(Items.Count, "item", "items")} · {Format.Size(Bytes)}";
    public void Refresh() => OnPropertyChanged(nameof(Summary));
}

public sealed class HandlerViewModel : ObservableObject
{
    private bool _isSelected;
    private string _sizeText = "";
    public required DiskCleanupHandler Handler { get; init; }
    public string Name => Handler.Name;
    public string Description => Handler.Description;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public string SizeText { get => _sizeText; set => Set(ref _sizeText, value); }
}

public sealed class ProtectedFolderViewModel
{
    public required string Path { get; init; }
    public required RelayCommand RemoveCommand { get; init; }
    public RelayCommand OpenCommand => new(() => Shell.OpenFolder(Path));
}

public sealed class DeepCleanViewModel : ObservableObject
{
    /// <summary>Set by the main window: shows a folder picker and returns the chosen path.</summary>
    public static Func<Task<string?>>? PickFolder { get; set; }

    private readonly DialogViewModel _dialog;
    private readonly AppSettings _settings = AppSettings.Current;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _watch = new();
    private CancellationTokenSource? _cts;
    private UnusedScanProgress? _progress;
    private DeepCleanTab _tab = DeepCleanTab.Unused;
    private bool _isSearching, _hasSearched, _isRemoving;
    private string _statusText = "Choose where to look and how long things must have gone unused, then press Find.";
    private string? _resultText;
    private bool _toolBusy;
    private string _toolStatus = "";
    private string _componentStoreText = "Not checked yet.";
    private bool _resetBase;
    private string _hibernationText = "";

    public ObservableCollection<OptionViewModel> Locations { get; } = new();
    public ObservableCollection<OptionViewModel> Ages { get; } = new();
    public ObservableCollection<OptionViewModel> Kinds { get; } = new();
    public ObservableCollection<UnusedGroupViewModel> Groups { get; } = new();
    /// <summary>Group headers and items in one flat list, so the list can virtualise thousands of rows.</summary>
    public ObservableCollection<object> Rows { get; } = new();
    public ObservableCollection<HandlerViewModel> Handlers { get; } = new();
    public ObservableCollection<ProtectedFolderViewModel> ProtectedFolders { get; } = new();

    public RelayCommand FindCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand SelectSafeCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand DismissResultCommand { get; }
    public RelayCommand RunDiskCleanupCommand { get; }
    public RelayCommand AnalyzeStoreCommand { get; }
    public RelayCommand CleanStoreCommand { get; }
    public RelayCommand HibernateOffCommand { get; }
    public RelayCommand HibernateReducedCommand { get; }
    public RelayCommand HibernateFullCommand { get; }
    public RelayCommand OpenSystemProtectionCommand { get; }
    public RelayCommand AddProtectedCommand { get; }
    public RelayCommand OpenHistoryCommand { get; }

    public DeepCleanViewModel(DialogViewModel dialog)
    {
        _dialog = dialog;

        Locations.Add(new OptionViewModel { Label = Platform.IsWindows ? "Your user folder" : "Home folder", Path = Platform.Home, Detail = Platform.Home, IsSelected = true });
        foreach (var t in Storage.SearchTargets())
        {
            if (PathUtil.IsSameOrUnder(Platform.Home, t.Path) && !Platform.IsWindows) continue; // home already listed
            Locations.Add(new OptionViewModel { Label = Platform.IsWindows ? $"Drive {t.Label}" : t.Label, Path = t.Path, Detail = t.Detail });
        }
        foreach (var l in Locations) l.PropertyChanged += (_, _) => RelayCommand.Refresh();

        foreach (var (label, days) in new[] { ("3 months", 90), ("6 months", 180), ("1 year", 365), ("2 years", 730) })
            Ages.Add(new OptionViewModel { Label = label, Value = days, IsSelected = days == _settings.UnusedDays });
        if (!Ages.Any(a => a.IsSelected)) Ages[1].IsSelected = true;
        foreach (var a in Ages) a.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OptionViewModel.IsSelected) && a.IsSelected) { _settings.UnusedDays = (int)a.Value; _settings.Save(); }
        };

        AddKind(UnusedKind.BuildFolder, "Old project build files");
        AddKind(UnusedKind.OldInstaller, "Old installers and archives");
        AddKind(UnusedKind.Duplicate, "Duplicate files");
        AddKind(UnusedKind.StaleLargeFile, "Big files you don't open");
        if (Platform.IsWindows) AddKind(UnusedKind.AppLeftover, "Leftovers of uninstalled apps");
        foreach (var k in Kinds) k.PropertyChanged += (_, _) => RelayCommand.Refresh();

        FindCommand = RelayCommand.Async(FindAsync, () => !IsBusy && Locations.Any(l => l.IsSelected) && Kinds.Any(k => k.IsSelected));
        StopCommand = new RelayCommand(() => _cts?.Cancel(), () => IsSearching);
        RemoveCommand = RelayCommand.Async(RemoveAsync, () => !IsBusy && SelectedCount > 0);
        SelectSafeCommand = new RelayCommand(() => { foreach (var i in AllItems) i.IsSelected = i.IsSafe; }, () => !IsBusy && HasResults);
        ClearSelectionCommand = new RelayCommand(() => { foreach (var i in AllItems) i.IsSelected = false; });
        DismissResultCommand = new RelayCommand(() => ResultText = null);

        RunDiskCleanupCommand = RelayCommand.Async(RunDiskCleanupAsync, () => !IsBusy && Elevation.IsElevated && Handlers.Any(h => h.IsSelected));
        AnalyzeStoreCommand = RelayCommand.Async(AnalyzeStoreAsync, () => !IsBusy && Elevation.IsElevated);
        CleanStoreCommand = RelayCommand.Async(CleanStoreAsync, () => !IsBusy && Elevation.IsElevated);
        HibernateOffCommand = RelayCommand.Async(() => SetHibernationAsync(HibernationMode.Off), () => !IsBusy && Elevation.IsElevated);
        HibernateReducedCommand = RelayCommand.Async(() => SetHibernationAsync(HibernationMode.Reduced), () => !IsBusy && Elevation.IsElevated);
        HibernateFullCommand = RelayCommand.Async(() => SetHibernationAsync(HibernationMode.Full), () => !IsBusy && Elevation.IsElevated);
        OpenSystemProtectionCommand = new RelayCommand(WindowsTools.OpenSystemProtection);
        AddProtectedCommand = RelayCommand.Async(AddProtectedAsync);
        OpenHistoryCommand = new RelayCommand(() => Shell.OpenFolder(History.EnsureExists()));

        foreach (var h in WindowsTools.AvailableHandlers())
        {
            var vm = new HandlerViewModel { Handler = h, IsSelected = h.SelectedByDefault };
            vm.PropertyChanged += (_, _) => RelayCommand.Refresh();
            Handlers.Add(vm);
        }
        LoadProtectedFolders();
        RefreshHibernation();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => UpdateProgress();
    }

    private void AddKind(UnusedKind kind, string label)
        => Kinds.Add(new OptionViewModel { Label = label, Value = (long)kind, IsSelected = true });

    // ---------------- State ----------------

    private bool _handlersMeasured;

    public DeepCleanTab Tab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, value)) return;
            if (value == DeepCleanTab.Windows && !_handlersMeasured)
            {
                _handlersMeasured = true;
                RelayCommand.Run(MeasureHandlersAsync);
            }
        }
    }
    public bool IsWindows => Platform.IsWindows;
    public bool IsElevated => Elevation.IsElevated;
    public bool NeedsAdmin => Platform.IsWindows && !Elevation.IsElevated;

    public bool IsSearching { get => _isSearching; private set { if (Set(ref _isSearching, value)) BusyChanged(); } }
    public bool IsRemoving { get => _isRemoving; private set { if (Set(ref _isRemoving, value)) BusyChanged(); } }
    public bool ToolBusy { get => _toolBusy; private set { if (Set(ref _toolBusy, value)) BusyChanged(); } }
    public bool IsBusy => IsSearching || IsRemoving || ToolBusy;

    private void BusyChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(ShowEmptyState));
        RelayCommand.Refresh();
    }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string? ResultText { get => _resultText; private set { Set(ref _resultText, value); OnPropertyChanged(nameof(HasResult)); } }
    public bool HasResult => !string.IsNullOrEmpty(ResultText);
    public bool HasResults => Rows.Count > 0;
    public bool ShowEmptyState => !HasResults && !IsSearching;
    public string EmptyText => _hasSearched ? "Nothing unused was found with these settings. Your PC is tidy!" : "Press Find to look for things you don't use.";

    public string TrashName => Platform.TrashName;
    public string RemoveButtonText => _settings.DeletePermanently ? "Delete permanently" : $"Move to {Platform.TrashName}";

    public bool DeletePermanently
    {
        get => _settings.DeletePermanently;
        set
        {
            if (_settings.DeletePermanently == value) return;
            _settings.DeletePermanently = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(RemoveButtonText));
        }
    }

    public string LastUsedNote => WindowsTools.LastAccessTrackingOff()
        ? "Windows isn't recording when files are opened on this PC, so \"last used\" means the last time a file was created or changed. Files you only watch or read may look unused: check them before removing."
        : "\"Last used\" is the newest of when a file was created, changed or opened.";

    private IEnumerable<UnusedItemViewModel> AllItems => Groups.SelectMany(g => g.Items);
    public int SelectedCount => AllItems.Count(i => i.IsSelected);
    public long SelectedBytes => AllItems.Where(i => i.IsSelected).Sum(i => i.Bytes);
    public bool HasSelection => SelectedCount > 0;
    public string SelectionText => SelectedCount == 0
        ? (HasResults ? $"{Format.Count(AllItems.Count(), "item", "items")} found · {Format.Size(AllItems.Sum(i => i.Bytes))}" : "")
        : $"{Format.Count(SelectedCount, "item", "items")} selected · {Format.Size(SelectedBytes)}";

    // ---------------- Find ----------------

    private static readonly Dictionary<UnusedKind, (string Title, string Explanation, string Glyph)> GroupInfo = new()
    {
        [UnusedKind.BuildFolder] = ("Old project build files",
            "Build output and downloaded packages inside coding projects you haven't touched for a while. Your source code is never included; these folders are recreated the next time you build.", "IconCode"),
        [UnusedKind.OldInstaller] = ("Old installers and archives",
            "Installers, disk images and archives in Downloads or on your Desktop that you haven't opened for a long time.", "IconArrowDownload"),
        [UnusedKind.Duplicate] = ("Duplicate files",
            "Files with exactly the same content as another file (checked byte for byte). One copy of each is always kept and is not listed here.", "IconDocument"),
        [UnusedKind.StaleLargeFile] = ("Big files you don't open",
            "Large files in your folders that haven't been opened or changed for over a year. Files inside apps, games and code projects are never listed.", "IconHardDrive"),
        [UnusedKind.AppLeftover] = ("Leftovers of uninstalled apps",
            "App data folders that no installed app, shortcut, service or running program points to, and that haven't changed for at least 6 months.", "IconApps"),
    };

    private async Task FindAsync()
    {
        var roots = Locations.Where(l => l.IsSelected).Select(l => l.Path!).ToList();
        var kinds = Kinds.Where(k => k.IsSelected).Select(k => (UnusedKind)k.Value).ToHashSet();
        int days = (int)(Ages.FirstOrDefault(a => a.IsSelected)?.Value ?? 180);
        if (roots.Count == 0 || kinds.Count == 0) return;

        ClearResults();
        ResultText = null;
        _cts = new CancellationTokenSource();
        _progress = new UnusedScanProgress();
        IsSearching = true;
        _watch.Restart();
        _timer.Start();

        List<UnusedItem> found;
        bool cancelled = false;
        try
        {
            var options = new UnusedScanOptions { Roots = roots, Kinds = kinds, UnusedDays = days, IsProtected = _settings.IsProtected };
            found = await UnusedFinder.ScanAsync(options, _progress, _cts.Token);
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

        foreach (var kind in found.Select(f => f.Kind).Distinct().OrderBy(k => k))
        {
            var info = GroupInfo[kind];
            var g = new UnusedGroupViewModel { Kind = kind, Title = info.Title, Explanation = info.Explanation, Glyph = info.Glyph };
            foreach (var item in found.Where(f => f.Kind == kind).OrderByDescending(f => f.Bytes))
            {
                var vm = new UnusedItemViewModel(item);
                vm.PropertyChanged += OnItemChanged;
                g.Items.Add(vm);
            }
            Groups.Add(g);
            Rows.Add(g);
            foreach (var i in g.Items) Rows.Add(i);
        }

        _hasSearched = true;
        IsSearching = false;
        OnPropertyChanged(nameof(EmptyText));
        StatusText = cancelled
            ? "Search stopped."
            : $"Checked {_progress.FilesSeen:N0} files and folders in {_watch.Elapsed.TotalSeconds:0} seconds. " +
              (found.Count == 0 ? "Nothing unused found." : $"Found {Format.Count(found.Count, "thing", "things")} you may not need ({Format.Size(found.Sum(f => f.Bytes))}). Read each one before you tick it.");
        SelectionChanged();
    }

    private void UpdateProgress()
    {
        if (_progress == null) return;
        var hashed = _progress.BytesHashed;
        StatusText = $"{_progress.Phase}… {_progress.FilesSeen:N0} checked, {_progress.Found:N0} found" +
                     (hashed > 0 ? $", {Format.Size(hashed)} compared" : "") +
                     (string.IsNullOrEmpty(_progress.CurrentFolder) ? "" : $"  ·  {_progress.CurrentFolder}");
    }

    private void ClearResults()
    {
        foreach (var i in AllItems) i.PropertyChanged -= OnItemChanged;
        Groups.Clear();
        Rows.Clear();
        SelectionChanged();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UnusedItemViewModel.IsSelected)) SelectionChanged();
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

    // ---------------- Remove ----------------

    private async Task RemoveAsync()
    {
        var selected = AllItems.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0) return;
        bool permanent = _settings.DeletePermanently;

        // Tell exactly what is about to happen: each group, then the biggest items by name.
        var lines = new List<DialogLine>();
        foreach (var g in Groups)
        {
            var mine = g.Items.Where(i => i.IsSelected).ToList();
            if (mine.Count > 0) lines.Add(new DialogLine($"{g.Title} ({mine.Count})", Format.Size(mine.Sum(i => i.Bytes))));
        }
        foreach (var i in selected.OrderByDescending(i => i.Bytes).Take(6))
            lines.Add(new DialogLine("   " + i.Name + " — " + i.What, i.SizeText));
        if (selected.Count > 6) lines.Add(new DialogLine($"   …and {selected.Count - 6} more (all listed on the page)", ""));

        bool ok = await _dialog.ShowAsync(
            permanent ? "Delete these permanently?" : $"Move these to the {Platform.TrashName}?",
            permanent
                ? "These files and folders will be deleted permanently. This can't be undone."
                : $"These files and folders will be moved to the {Platform.TrashName}, so you can restore them if you change your mind.",
            RemoveButtonText, "Cancel", lines, new DialogLine("Total", Format.Size(selected.Sum(i => i.Bytes))),
            "Each item is checked again first: anything used since the scan, now protected, or in use is left alone. " +
            (permanent ? "" : $"Space is freed when you empty the {Platform.TrashName}. ") +
            "A record of everything removed is kept in the history (Safety tab).",
            destructive: true);
        if (!ok) return;

        IsRemoving = true;
        StatusText = permanent ? "Deleting…" : $"Moving to the {Platform.TrashName}…";
        var items = selected.Select(i => i.Item).ToList();
        bool elevated = Elevation.IsElevated;
        UnusedRemoveResult result;
        try
        {
            // The Recycle Bin call can show Windows' own prompts, so it runs on the UI thread.
            result = permanent || !Platform.IsWindows
                ? await Task.Run(() => UnusedCleaner.Remove(items, permanent, elevated))
                : UnusedCleaner.Remove(items, permanent, elevated);
        }
        finally { IsRemoving = false; }

        var removedPaths = new HashSet<string>(result.Removed.Select(r => r.Path), PathUtil.Comparer);
        foreach (var g in Groups.ToList())
        {
            foreach (var i in g.Items.Where(i => removedPaths.Contains(i.Path)).ToList())
            {
                i.PropertyChanged -= OnItemChanged;
                g.Items.Remove(i);
                Rows.Remove(i);
            }
            g.Refresh();
            if (g.Items.Count == 0) { Groups.Remove(g); Rows.Remove(g); }
        }

        long bytes = permanent ? result.BytesFreed : result.Removed.Sum(r => r.Bytes);
        var done = permanent
            ? $"Deleted {Format.Count(result.Removed.Count, "item", "items")} and freed {Format.Size(bytes)}."
            : $"Moved {Format.Count(result.Removed.Count, "item", "items")} ({Format.Size(bytes)}) to the {Platform.TrashName}. Empty it on the Cleanup page to free the space.";
        if (result.Kept.Count > 0)
        {
            var reasons = result.Kept.GroupBy(k => k.Reason).Select(g => $"{g.Count()} {g.Key}");
            done += $" Left alone: {string.Join(", ", reasons)}.";
        }
        ResultText = done;
        StatusText = "Done.";
        SelectionChanged();
    }

    // ---------------- Windows tools ----------------

    public string ToolStatus { get => _toolStatus; private set => Set(ref _toolStatus, value); }
    public string ComponentStoreText { get => _componentStoreText; private set => Set(ref _componentStoreText, value); }
    public bool ResetBase { get => _resetBase; set => Set(ref _resetBase, value); }
    public string HibernationText { get => _hibernationText; private set => Set(ref _hibernationText, value); }

    /// <summary>Measures the folders behind the Disk Cleanup options (called when the Windows tab is first shown).</summary>
    public async Task MeasureHandlersAsync()
    {
        foreach (var h in Handlers)
        {
            if (h.Handler.MeasurePath == null) { h.SizeText = ""; continue; }
            h.SizeText = "Measuring…";
            var bytes = await Task.Run(() => WindowsTools.MeasureHandler(h.Handler, CancellationToken.None));
            h.SizeText = bytes switch { < 0 => "", 0 => "Nothing to clean", _ => Format.Size(bytes) + (Elevation.IsElevated ? "" : " or more") };
        }
    }

    private async Task RunTool(string busyText, Func<Task> work, string doneText)
    {
        ToolBusy = true;
        ToolStatus = busyText;
        try
        {
            await work();
            ToolStatus = doneText;
        }
        catch (Exception ex)
        {
            ToolStatus = "That didn't work: " + ex.Message;
        }
        finally { ToolBusy = false; }
    }

    private async Task RunDiskCleanupAsync()
    {
        var chosen = Handlers.Where(h => h.IsSelected).ToList();
        if (chosen.Count == 0) return;
        bool ok = await _dialog.ShowAsync("Run Windows Disk Cleanup?",
            "SpaceManage will ask Windows' own Disk Cleanup to remove the following. Windows shows its progress in a small window.",
            "Clean up", "Cancel",
            chosen.Select(h => new DialogLine(h.Name, h.SizeText)).ToList(), null,
            string.Join(" ", chosen.Where(h => !h.Handler.SelectedByDefault).Select(h => h.Description)),
            destructive: true);
        if (!ok) return;
        long before = FreeBytes();
        await RunTool("Windows Disk Cleanup is running. This can take a few minutes…",
            () => WindowsTools.RunDiskCleanupAsync(chosen.Select(h => h.Handler.Key).ToList()), "");
        if (!ToolStatus.StartsWith("That didn't", StringComparison.Ordinal))
            ToolStatus = $"Windows Disk Cleanup finished. Freed {Format.Size(Math.Max(0, FreeBytes() - before))}.";
        _ = MeasureHandlersAsync();
    }

    private async Task AnalyzeStoreAsync()
    {
        await RunTool("Checking the component store. This takes a minute or two…", async () =>
        {
            var info = await WindowsTools.AnalyzeComponentStoreAsync();
            ComponentStoreText = $"Size on disk: {info.ActualSize}. Packages that can be removed: {info.Reclaimable}. " +
                                 (info.CleanupRecommended ? "Windows recommends cleaning it up." : "Windows says it doesn't need cleaning right now.");
        }, "Check finished.");
    }

    private async Task CleanStoreAsync()
    {
        bool ok = await _dialog.ShowAsync("Clean up the component store?",
            "Windows (DISM) removes old versions of system components that updates replaced. It can take 5 to 15 minutes; keep the PC on.",
            "Clean up", "Cancel", null, null,
            ResetBase ? "You chose to also make current updates permanent: afterwards no installed update can be uninstalled." : null,
            destructive: ResetBase);
        if (!ok) return;
        long before = FreeBytes();
        await RunTool("Cleaning the component store. This can take 5 to 15 minutes…",
            () => WindowsTools.CleanComponentStoreAsync(ResetBase), "");
        if (!ToolStatus.StartsWith("That didn't", StringComparison.Ordinal))
            ToolStatus = $"Component store cleaned. Freed {Format.Size(Math.Max(0, FreeBytes() - before))}.";
    }

    private async Task SetHibernationAsync(HibernationMode mode)
    {
        var (title, message) = mode switch
        {
            HibernationMode.Off => ("Turn off hibernation?",
                "Removes the hibernation file. Hibernate and Fast Startup stop working; Sleep still works. You can turn it back on here."),
            HibernationMode.Reduced => ("Use a smaller hibernation file?",
                "Keeps Fast Startup but turns off Hibernate, which roughly halves the file. You can switch back here."),
            _ => ("Turn on full hibernation?",
                "Brings back Hibernate and Fast Startup. Windows creates a hibernation file about 40% of your memory size."),
        };
        if (!await _dialog.ShowAsync(title, message, "Continue", "Cancel")) return;
        long before = FreeBytes();
        await RunTool("Changing hibernation…", () => WindowsTools.SetHibernationAsync(mode), "");
        if (!ToolStatus.StartsWith("That didn't", StringComparison.Ordinal))
        {
            long diff = FreeBytes() - before;
            ToolStatus = diff > 0 ? $"Done. Freed {Format.Size(diff)}." : "Done.";
        }
        RefreshHibernation();
    }

    private void RefreshHibernation()
    {
        if (!Platform.IsWindows) return;
        var mode = WindowsTools.CurrentHibernation();
        var size = WindowsTools.HibernationFileBytes();
        HibernationText = mode switch
        {
            HibernationMode.Off => "Hibernation is off. No space is used.",
            HibernationMode.Reduced => $"Reduced (Fast Startup only). The file uses {Format.Size(size)}.",
            _ => $"On (Hibernate and Fast Startup). The file uses {Format.Size(size)}.",
        };
    }

    private static long FreeBytes()
    {
        try { return new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").AvailableFreeSpace; } catch { return 0; }
    }

    // ---------------- Safety ----------------

    private void LoadProtectedFolders()
    {
        ProtectedFolders.Clear();
        foreach (var p in _settings.ProtectedFolders)
        {
            var path = p;
            ProtectedFolders.Add(new ProtectedFolderViewModel
            {
                Path = path,
                RemoveCommand = new RelayCommand(() =>
                {
                    _settings.ProtectedFolders.RemoveAll(x => x.Equals(path, PathUtil.Comparison));
                    _settings.Save();
                    LoadProtectedFolders();
                }),
            });
        }
        OnPropertyChanged(nameof(HasProtectedFolders));
    }

    public bool HasProtectedFolders => ProtectedFolders.Count > 0;

    private async Task AddProtectedAsync()
    {
        if (PickFolder == null) return;
        var path = await PickFolder();
        if (string.IsNullOrWhiteSpace(path)) return;
        path = PathUtil.Normalize(path);
        if (!_settings.ProtectedFolders.Any(p => p.Equals(path, PathUtil.Comparison)))
        {
            _settings.ProtectedFolders.Add(path);
            _settings.Save();
        }
        LoadProtectedFolders();

        // Drop anything already found inside the new protected folder.
        foreach (var g in Groups.ToList())
        {
            foreach (var i in g.Items.Where(i => PathUtil.IsSameOrUnder(i.Path, path)).ToList())
            {
                i.PropertyChanged -= OnItemChanged;
                g.Items.Remove(i);
                Rows.Remove(i);
            }
            g.Refresh();
            if (g.Items.Count == 0) { Groups.Remove(g); Rows.Remove(g); }
        }
        SelectionChanged();
    }
}
