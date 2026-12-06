using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;

namespace BusinessLite.WinForms;

// The host owns window chrome, page lifetime, footer actions and validation focus.
internal interface IProductPageHost
{
    FlowLayoutPanel OpenPage(SetupPage page);
    int ContentWidth { get; }
    int Dpi { get; }
    void ShowActions(Button first, Button second, Button defaultButton, Control focus);
    void FocusField(Control control);
    void ClearValidation();
    void ShowValidation(Control control, string message);
    void ReturnToOwnerLogin();
}

// The feature owns catalogue views, commands and the shared product workflow.
internal sealed class ProductFeature
{
    private readonly IProductPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly ActionFeedback feedback;
    private readonly Label status;
    private readonly bool test;
    private readonly ProductWorkflow workflow;

    internal Button NavigationButton { get; } = new() { Text = "Products" };
    internal ProductListView List { get; }
    internal ProductEditorView Editor { get; }
    internal Task PendingAction { get; private set; } = Task.CompletedTask;

    internal ProductFeature(IProductPageHost host, DevelopmentWorkspace workspace,
        ActionFeedback feedback, Label status, bool test)
    {
        this.host = host;
        this.workspace = workspace;
        this.feedback = feedback;
        this.status = status;
        this.test = test;
        List = new ProductListView(ThemePalette.Canvas, ThemePalette.Ink);
        Editor = new ProductEditorView();
        workflow = new ProductWorkflow(workspace,
            new ProductWorkflowView(List, Editor.productSave, feedback, status,
                host.ReturnToOwnerLogin, () => ShowListAsync(afterSave: true)));
        NavigationButton.Click += (_, _) => PendingAction = RunActionAsync(() => ShowListAsync(), DiagnosticOperation.ProductSearch);
        List.productFind.Click += (_, _) => PendingAction = RunActionAsync(SearchAsync, DiagnosticOperation.ProductSearch);
        List.productAdd.Click += (_, _) => ShowEditor(null);
        List.productEdit.Click += (_, _) => EditSelectedProduct();
        Editor.productSave.Click += (_, _) => PendingAction = RunActionAsync(SaveAsync, DiagnosticOperation.ProductSave);
        Editor.productCancel.Click += (_, _) => PendingAction = RunActionAsync(() => ShowListAsync(), DiagnosticOperation.ProductSearch);
    }

    internal Control[] ReusableControls =>
    [
        NavigationButton, List.productSearch, List.productFind, List.productGrid, List.productAdd, List.productEdit,
        Editor.productName, Editor.productUnit, Editor.productPrice, Editor.productSku, Editor.productBarcode,
        Editor.productTrack, Editor.productSave, Editor.productCancel
    ];

    internal void Reset()
    {
        List.Reset();
        Editor.Reset();
    }

    private bool CanOperate => !feedback.IsBusy && workspace.HasProductScope;

    private async Task ShowListAsync(bool afterSave = false)
    {
        if (!CanOperate) return;

        var panel = host.OpenPage(SetupPage.Products);
        List.Render(panel, host.ContentWidth, host.Dpi);
        host.ShowActions(List.productAdd, List.productEdit, List.productFind, List.productSearch);
        await workflow.RefreshAsync(List.productSearch.Text, afterSave);
        if (List.productGrid.Parent is not null)
            host.FocusField(List.productSearch);
    }

    private void EditSelectedProduct()
    {
        if (List.SelectedProduct is StagedProduct row)
            ShowEditor(row);
        else
            status.Text = "Select a product to edit its price.";
    }

    private void ShowEditor(StagedProduct? row)
    {
        if (!CanOperate || workspace.SelectedBusiness is not { } business) return;

        var panel = host.OpenPage(row is null ? SetupPage.ProductCreate : SetupPage.ProductPrice);
        Editor.Render(panel, host.ContentWidth, row, business.Currency, business.Modules.HasFlag(ShopModules.Inventory));
        host.ShowActions(Editor.productSave, Editor.productCancel, Editor.productSave,
            row is null ? Editor.productName : Editor.productPrice);
    }

    private async Task SaveAsync()
    {
        if (!CanOperate || Editor.productPrice.Parent is null) return;
        host.ClearValidation();

        var validation = Editor.ValidateDraft();
        if (!validation.IsValid)
        {
            host.ShowValidation(Editor.FieldFor(validation.Field), validation.Message!);
            return;
        }

        // Capture the draft before leaving the UI thread.
        var existing = Editor.EditingProduct;
        var price = validation.PricePaise;
        var input = Editor.CreateInput(price);
        await workflow.SaveAsync(input, existing, price);
    }

    private async Task SearchAsync()
    {
        if (!CanOperate || List.productGrid.Parent is null) return;

        string query = List.productSearch.Text;
        await workflow.SearchAsync(query);
    }

    private async Task RunActionAsync(Func<Task> action, DiagnosticOperation operation)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            LocalDiagnostics.Record(operation, exception);
            status.Text = "The operation could not be confirmed. Refresh the catalogue before retrying.";
#if BUSINESSLITE_UI_SMOKE
            if(test)
                throw;
#endif
        }
    }
}
