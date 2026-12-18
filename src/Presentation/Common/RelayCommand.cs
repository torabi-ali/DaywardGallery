namespace DaywardGallery.Presentation.Common;

/// <summary>
/// Wraps a parameterized action and an optional availability check as a WPF command.
/// </summary>
public class RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null) : ICommand
{
    private readonly Action<object?> execute = execute ?? throw new ArgumentNullException(nameof(execute));

    /// <summary>
    /// Creates a WPF command for an action that takes no arguments.
    /// </summary>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
        ArgumentNullException.ThrowIfNull(execute);
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    /// <summary>
    /// Evaluates the command predicate or allows execution when none was supplied.
    /// </summary>
    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;

    /// <summary>
    /// Invokes the command action with the supplied parameter.
    /// </summary>
    public void Execute(object? parameter) => execute(parameter);
}
