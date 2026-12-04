using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SpaceManage.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RelayCommand : ICommand
{
    private static event EventHandler? RequerySuggested;
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute == null ? null : _ => canExecute()) { }

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
        // Commands without a condition never change state, so they don't need to listen.
        if (canExecute != null) RequerySuggested += (_, _) => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);

    /// <summary>Re-evaluates every command's enabled state (call after state the conditions depend on changes).</summary>
    public static void Refresh() => RequerySuggested?.Invoke(null, EventArgs.Empty);

    /// <summary>Shows errors from async commands instead of losing them. Set by the main view model.</summary>
    public static Action<string>? ErrorHandler { get; set; }

    public static RelayCommand Async(Func<Task> work, Func<bool>? canExecute = null)
        => new(() => Run(work), canExecute);

    public static async void Run(Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex) { ErrorHandler?.Invoke(ex.Message); }
    }
}
