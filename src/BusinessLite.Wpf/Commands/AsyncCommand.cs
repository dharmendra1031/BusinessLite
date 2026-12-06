using System.Windows.Input;

namespace BusinessLite.Wpf;

// Executed on the UI thread; completion is observable by the native regression tests.
internal sealed class AsyncCommand(Func<Task> execute, Action<Exception> onError) : ICommand
{
    private bool isRunning;

    internal Task ExecutionTask { get; private set; } = Task.CompletedTask;

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !isRunning;

    public void Execute(object? parameter)
    {
        if (!CanExecute(parameter))
            return;

        ExecutionTask = ExecuteCoreAsync();
    }

    private async Task ExecuteCoreAsync()
    {
        isRunning = true;
        try
        {
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            await execute();
        }
        catch (Exception exception)
        {
            onError(exception);
        }
        finally
        {
            isRunning = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
