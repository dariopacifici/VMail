using System.Windows.Input;

namespace VMail.ViewModels;

/// <summary>Command with a typed parameter running an async action.</summary>
public sealed class RelayCommand<T>(Func<T?, Task> execute, Func<T?, bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter is T t ? t : default) ?? true;

    public async void Execute(object? parameter) => await execute(parameter is T t ? t : default);

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
