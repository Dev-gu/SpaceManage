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
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute == null ? null : _ => canExecute()) { }

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);

    public static void Refresh() => CommandManager.InvalidateRequerySuggested();

    /// <summary>Command for async work; any error is shown instead of being silently lost.</summary>
    public static RelayCommand Async(Func<Task> work, Func<bool>? canExecute = null)
        => new(() => Run(work), canExecute);

    public static async void Run(Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show("Something went wrong:\n\n" + ex.Message + "\n\n" + ex.StackTrace?.Split('\n').FirstOrDefault(),
                "SpaceManage", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }
}
