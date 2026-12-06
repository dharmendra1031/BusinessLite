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
    void ReturnToProductList();
    void ShowOutcome(bool success, string title, string message, ProductAction? buttonAction = null);
}

// Shared UI workflow; the workspace remains responsible for authorized operations.
public sealed class ProductWorkflow(DevelopmentWorkspace workspace, IProductWorkflowView view)
{
    public void Refresh(string query, bool afterSave = false)
    {
        var result = workspace.SearchProducts(query);
        if (result.Error == ProductOperationError.AccessDenied)
        {
            AccessDenied(result.Message, showDialog: false);
            return;
        }

        if (!result.Succeeded)
        {
            view.ClearRows();
            view.SetStatus("Catalogue unavailable. Check setup and try again.");
            return;
        }

        Bind(result.Value);
        if (afterSave)
            view.SetStatus("Product saved.");
    }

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
        view.ReturnToProductList();
    }

    public async Task SearchAsync(string query)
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
            AccessDenied(result.Message, showDialog: true);
            return;
        }

        if (!result.Succeeded)
        {
            string message = result.Message ?? "Catalogue could not be loaded.";
            view.ClearRows();
            view.SetStatus(message);
            view.ShowOutcome(false, "Search failed", message, ProductAction.Search);
            return;
        }

        Bind(result.Value);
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
