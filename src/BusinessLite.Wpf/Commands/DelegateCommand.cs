using System.Windows.Input;

namespace BusinessLite.Wpf;

// A synchronous presentation command. Async operations retain their existing task lifecycle.
internal sealed class DelegateCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => execute();
}
