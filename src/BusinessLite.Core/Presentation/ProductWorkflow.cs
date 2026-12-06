using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Core.Presentation;

public enum ProductAction
{
    Save,
    Search
}

// Native presentation contract. No controls or database access cross this boundary.
public interface IProductWorkflowView
{
    void Begin(ProductAction action);
    void End(ProductAction action);
    void SetStatus(string message);
    void BindRows(IReadOnlyList<StagedProduct> rows);
    void ClearRows();
    void ReturnToOwnerLogin();
    Task ReturnToProductListAsync();
    void ShowOutcome(bool success, string title, string message, ProductAction? buttonAction = null);
}

// Shared UI workflow; the workspace remains responsible for authorized operations.
public sealed class ProductWorkflow(DevelopmentWorkspace workspace, IProductWorkflowView view)
{
    public Task RefreshAsync(string query, bool afterSave = false) =>
        LoadAsync(query, initialRefresh: true, afterSave);

    public async Task SaveAsync(NewStagedProduct? input, StagedProduct? existing, long? price)
    {
        ProductOperationResult<long> result;
        view.Begin(ProductAction.Save);
        try
        {
            result = await workspace.SaveProductAsync(input, existing, price);
        }
        finally
        {
            view.End(ProductAction.Save);
        }

        if (result.Error == ProductOperationError.AccessDenied)
        {
            AccessDenied(result.Message, showDialog: true);
            return;
        }

        if (!result.Succeeded)
        {
            string message = result.Message ?? "Product could not be saved.";
            view.SetStatus(message);
            view.ShowOutcome(false, "Product not saved", message, ProductAction.Save);
            return;
        }

        view.SetStatus("Product saved.");
        view.ShowOutcome(true, "Product saved",
            "Your product changes were committed successfully.", ProductAction.Save);
        await view.ReturnToProductListAsync();
    }

    public Task SearchAsync(string query) => LoadAsync(query, initialRefresh: false, afterSave: false);

    private async Task LoadAsync(string query, bool initialRefresh, bool afterSave)
    {
        ProductOperationResult<IReadOnlyList<StagedProduct>> result;
        view.Begin(ProductAction.Search);
        try
        {
            result = await workspace.SearchProductsAsync(query);
        }
        finally
        {
            view.End(ProductAction.Search);
        }

        if (result.Error == ProductOperationError.AccessDenied)
        {
            AccessDenied(result.Message, showDialog: !initialRefresh);
            return;
        }

        if (!result.Succeeded)
        {
            string message = result.Message ?? "Catalogue could not be loaded.";
            view.ClearRows();
            view.SetStatus(initialRefresh ? "Catalogue unavailable. Check setup and try again." : message);
            if (!initialRefresh)
                view.ShowOutcome(false, "Search failed", message, ProductAction.Search);
            return;
        }

        Bind(result.Value);
        if (afterSave)
            view.SetStatus("Product saved.");
    }

    private void AccessDenied(string? error, bool showDialog)
    {
        string message = error ?? "Owner access denied or expired.";
        view.ReturnToOwnerLogin();
        view.SetStatus(message);
        if (showDialog)
            view.ShowOutcome(false, "Access denied", message);
    }

    private void Bind(IReadOnlyList<StagedProduct> rows)
    {
        view.BindRows(rows);
        view.SetStatus(rows.Count + " product(s) shown.");
    }
}
