using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;

internal static class ProductWorkflowTests
{
    internal static async Task RunAsync(string folder)
    {
        string path = Path.Combine(folder, "product-workflow.db");
        const string password = "Test-ProductWorkflow-2026";
        DeveloperSetup.Commission(path, "developer", "Developer", password);
        DeveloperSetup.StageBusiness(path, "developer", password, "Shop", "Retail",
            ShopProfile.BillingOnly, "owner", "Owner", password);

        using var workspace = new DevelopmentWorkspace(path);
        Check(workspace.BeginOwnerLogin(), "Owner login available");
        workspace.SignInOwner("owner", password);
        var shop = workspace.ListOwnerBusinesses().Single();
        workspace.SelectOwnerBusiness(shop.BusinessId, shop.LocationId);

        var view = new RecordingView();
        var workflow = new ProductWorkflow(workspace, view);
        await workflow.RefreshAsync("");
        Check(view.Rows.Count == 0 && view.Events.SequenceEqual(new[] { "begin:Search", "end:Search", "bind", "status" }),
            "Initial refresh binds empty catalogue");

        view.Events.Clear();
        var draft = new NewStagedProduct("Tea", "PCS", 1000, false, "TEA-1");
        var navigationGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigationEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.NavigateAsync = () =>
        {
            navigationEntered.SetResult();
            return navigationGate.Task;
        };
        Task saving = workflow.SaveAsync(draft, null, 1000);
        await navigationEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Check(!saving.IsCompleted, "Save waits for asynchronous catalogue navigation");
        navigationGate.SetResult();
        await saving;
        view.NavigateAsync = () => Task.CompletedTask;
        Check(view.Events.SequenceEqual(new[] { "begin:Save", "end:Save", "status", "success:Save", "product-list" }),
            "Save restores controls before success and navigation");

        view.Events.Clear();
        await workflow.SaveAsync(draft, null, 1000);
        Check(view.Events.SequenceEqual(new[] { "begin:Save", "end:Save", "status", "failure:Save" }),
            "Duplicate save restores controls without navigation");

        view.Events.Clear();
        await workflow.SearchAsync("TEA-1");
        Check(view.Rows.Count == 1 && view.Rows[0].Name == "Tea" &&
            view.Events.SequenceEqual(new[] { "begin:Search", "end:Search", "bind", "status" }),
            "Search binds the committed product once");

        view.Events.Clear();
        await workflow.SearchAsync(new string('x', 301));
        Check(view.Rows.Count == 0 &&
            view.Events.SequenceEqual(new[] { "begin:Search", "end:Search", "clear", "status", "failure:Search" }),
            "Invalid search clears results and restores controls");

        workspace.Reset();
        view.Events.Clear();
        await workflow.SearchAsync("");
        Check(view.Events.SequenceEqual(new[] { "begin:Search", "end:Search", "owner-login", "status", "failure:" }),
            "Unauthorized search returns to login before displaying outcome");

        view.Events.Clear();
        await workflow.RefreshAsync("");
        Check(view.Events.SequenceEqual(new[] { "begin:Search", "end:Search", "owner-login", "status" }),
            "Unauthorized initial refresh returns to login without a popup");

        Console.WriteLine("PASS shared product workflow regression tests");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class RecordingView : IProductWorkflowView
    {
        internal List<string> Events { get; } = [];
        internal Func<Task> NavigateAsync { get; set; } = () => Task.CompletedTask;
        internal IReadOnlyList<StagedProduct> Rows { get; private set; } = [];

        public void Begin(ProductAction action) => Events.Add("begin:" + action);
        public void End(ProductAction action) => Events.Add("end:" + action);
        public void SetStatus(string message) => Events.Add("status");

        public void BindRows(IReadOnlyList<StagedProduct> rows)
        {
            Rows = rows;
            Events.Add("bind");
        }

        public void ClearRows()
        {
            Rows = [];
            Events.Add("clear");
        }

        public void ReturnToOwnerLogin() => Events.Add("owner-login");
        public Task ReturnToProductListAsync()
        {
            Events.Add("product-list");
            return NavigateAsync();
        }

        public void ShowOutcome(bool success, string title, string message, ProductAction? buttonAction = null) =>
            Events.Add((success ? "success:" : "failure:") + buttonAction);
    }
}
