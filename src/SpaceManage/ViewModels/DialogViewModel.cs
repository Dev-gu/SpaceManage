namespace SpaceManage.ViewModels;

public sealed record DialogLine(string Label, string Value);

/// <summary>A Windows 11 style in-window ContentDialog.</summary>
public sealed class DialogViewModel : ObservableObject
{
    private TaskCompletionSource<bool>? _tcs;
    private bool _isOpen;
    private string _title = "";
    private string _message = "";
    private string? _footnote;
    private string _primaryText = "OK";
    private string _closeText = "Cancel";
    private bool _isDestructive;
    private IReadOnlyList<DialogLine> _lines = Array.Empty<DialogLine>();
    private DialogLine? _total;

    public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }
    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string? Footnote { get => _footnote; private set { Set(ref _footnote, value); OnPropertyChanged(nameof(HasFootnote)); } }
    public bool HasFootnote => !string.IsNullOrEmpty(Footnote);
    public string PrimaryText { get => _primaryText; private set => Set(ref _primaryText, value); }
    public string CloseText { get => _closeText; private set => Set(ref _closeText, value); }
    public bool IsDestructive { get => _isDestructive; private set => Set(ref _isDestructive, value); }
    public IReadOnlyList<DialogLine> Lines { get => _lines; private set { Set(ref _lines, value); OnPropertyChanged(nameof(HasLines)); } }
    public bool HasLines => Lines.Count > 0;
    public DialogLine? Total { get => _total; private set { Set(ref _total, value); OnPropertyChanged(nameof(HasTotal)); } }
    public bool HasTotal => Total != null;

    public RelayCommand PrimaryCommand { get; }
    public RelayCommand CloseCommand { get; }

    public DialogViewModel()
    {
        PrimaryCommand = new RelayCommand(() => Complete(true));
        CloseCommand = new RelayCommand(() => Complete(false));
    }

    public Task<bool> ShowAsync(string title, string message, string primaryText, string closeText = "Cancel",
        IReadOnlyList<DialogLine>? lines = null, DialogLine? total = null, string? footnote = null, bool destructive = false)
    {
        _tcs?.TrySetResult(false);
        Title = title;
        Message = message;
        PrimaryText = primaryText;
        CloseText = closeText;
        Lines = lines ?? Array.Empty<DialogLine>();
        Total = total;
        Footnote = footnote;
        IsDestructive = destructive;
        _tcs = new TaskCompletionSource<bool>();
        IsOpen = true;
        return _tcs.Task;
    }

    private void Complete(bool result)
    {
        IsOpen = false;
        var tcs = _tcs;
        _tcs = null;
        tcs?.TrySetResult(result);
    }
}
