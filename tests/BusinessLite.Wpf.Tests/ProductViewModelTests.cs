using BusinessLite.Core.Setup;
using BusinessLite.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace BusinessLite.Wpf.Tests;

[TestClass]
public sealed class ProductViewModelTests
{
    [TestMethod]
    public async Task AsyncCommandPreventsOverlapAndRestoresState()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int executions = 0;
        int notifications = 0;
        Exception? reported = null;
        var command = new AsyncCommand(async () =>
        {
            executions++;
            await gate.Task;
        }, exception => reported = exception);
        command.CanExecuteChanged += (_, _) => notifications++;

        Check(command.CanExecute(null), "Initially available");
        command.Execute(null);
        Check(!command.CanExecute(null), "Unavailable during execution");
        command.Execute(null);
        Check(executions == 1, "Repeated execution prevented");
        gate.SetResult();
        await command.ExecutionTask;
        Check(command.CanExecute(null) && notifications == 2 && reported is null, "Restored after success");

        var failure = new InvalidOperationException("Synthetic test failure");
        var failed = new AsyncCommand(() => Task.FromException(failure), exception => reported = exception);
        failed.Execute(null);
        await failed.ExecutionTask;
        Check(ReferenceEquals(reported, failure) && failed.CanExecute(null), "Failure reported and command restored");
    }

    [TestMethod]
    public async Task ProductViewModelCommandsAndDraftState()
    {
        int adds = 0;
        int edits = 0;
        int searches = 0;
        int saves = 0;
        int cancels = 0;

        var list = new ProductListViewModel(() => adds++, () => edits++,
            () => { searches++; return Task.CompletedTask; }, Rethrow);
        list.AddCommand.Execute(null);
        list.EditCommand.Execute(null);
        list.SearchCommand.Execute(null);
        await ((AsyncCommand)list.SearchCommand).ExecutionTask;
        Check(adds == 1 && edits == 1 && searches == 1, "List commands routed once");
        list.SearchQuery = "tea";
        list.ReplaceRows([new StagedProduct(1, "Tea", "PCS", 1000, false, null, 1)]);
        Check(list.Rows.Count == 1 && list.Rows[0].Price == "10.00", "Row display mapping");
        list.Reset();
        Check(list.Rows.Count == 0 && list.SearchQuery == "", "List reset");

        var editor = new ProductEditorViewModel(
            () => { saves++; return Task.CompletedTask; },
            () => { cancels++; return Task.CompletedTask; }, Rethrow);
        editor.Begin(null, false);
        editor.Name = "Tea";
        editor.Price = "10.00";
        editor.TrackStock = true;
        Check(editor.ValidateDraft().IsValid, "New product draft validated");
        Check(editor.CreateInput(1000) is { TrackStock: false }, "Disabled inventory guard");
        editor.SaveCommand.Execute(null);
        await ((AsyncCommand)editor.SaveCommand).ExecutionTask;
        editor.CancelCommand.Execute(null);
        await ((AsyncCommand)editor.CancelCommand).ExecutionTask;
        Check(saves == 1 && cancels == 1, "Editor commands routed once");
        editor.Reset();
        Check(editor.Name == "" && editor.Unit is null && editor.EditingProduct is null, "Editor reset");
        editor.Begin(null, true);
        editor.Name = "Tracked tea";
        Check(editor.TrackStock && editor.CreateInput(1000) is { TrackStock: true }, "Enabled inventory default");
        var existing = new StagedProduct(1, "Tea", "PCS", 1000, true, null, 1);
        editor.Begin(existing, true);
        Check(editor.EditingProduct == existing && editor.Price == "10.00" &&
            !editor.TrackStock && editor.CreateInput(1250) is null && editor.ValidateDraft().IsValid,
            "Price-only draft cannot create a product or change identity");
    }

    [TestMethod]
    public async Task WorkspaceFeedbackAlwaysRestoresUi()
    {
        int finished = 0;
        string? error = null;
        await ActionFeedback.RunWorkspaceActionAsync(() => Task.CompletedTask, value => error = value, () => finished++);
        Check(finished == 1 && error is null, "Success restores UI once");

        await ActionFeedback.RunWorkspaceActionAsync(() => Task.FromException(new ArgumentException("Invalid input")),
            value => error = value, () => finished++);
        Check(finished == 2 && error == "Invalid input", "Invalid input reported and UI restored");

        await ActionFeedback.RunWorkspaceActionAsync(() => throw new InvalidOperationException("Review pending operation"),
            value => error = value, () => finished++);
        Check(finished == 3 && error == "Review pending operation", "Invalid state reported and UI restored");

        var unexpected = new System.IO.IOException("Unexpected failure");
        try
        {
            await ActionFeedback.RunWorkspaceActionAsync(() => Task.FromException(unexpected),
                value => error = value, () => finished++);
        }
        catch (System.IO.IOException ex)
        {
            Check(ReferenceEquals(ex, unexpected) && finished == 4 && error == "Review pending operation",
                "Unexpected exception propagates after restoring UI");
            return;
        }

        Assert.Fail("Unexpected exceptions must not be swallowed.");
    }

    [TestMethod]
    public void PropertyNotificationsAreNotDuplicated()
    {
        var login = new LoginViewModel();
        var changes = new List<string?>();
        login.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        login.Username = "owner";
        login.Username = "owner";
        Check(changes.SequenceEqual(new[] { nameof(LoginViewModel.Username) }),
            "Unchanged properties do not raise duplicate notifications");

        var business = new BusinessSetupViewModel();
        changes.Clear();
        business.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        business.SelectedModules = ShopModules.Billing | ShopModules.Inventory;
        business.SelectedModules = ShopModules.Billing | ShopModules.Inventory;
        business.BusinessType = "Kirana";
        Check(changes.SequenceEqual(new[]
            { nameof(BusinessSetupViewModel.SelectedModules), nameof(BusinessSetupViewModel.BusinessType) }),
            "Explicit module and shop type notifications are independent and not duplicated");
        Check(business.SelectedModules == (ShopModules.Billing | ShopModules.Inventory),
            "Changing shop type does not change selected modules");
    }

    private static void Rethrow(Exception exception) =>
        throw new InvalidOperationException("Unexpected test command error.", exception);

    private static void Check(bool condition, string name)
    {
        Assert.IsTrue(condition, name);
        Console.WriteLine("PASS " + name);
    }
}
