using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// The feature owns catalogue views, commands and the shared product workflow.
internal sealed class ProductFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly ActionFeedback feedback;
    private readonly TextBlock status;
    private readonly bool test;
    private readonly ProductWorkflow workflow;

    internal Button NavigationButton { get; } = new() { Content = "Products" };
    internal ProductListView List { get; }
    internal ProductEditorView Editor { get; }

    internal ProductFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        ActionFeedback feedback, TextBlock status, bool test)
    {
        this.host = host;
        this.workspace = workspace;
        this.feedback = feedback;
        this.status = status;
        this.test = test;
        List = new ProductListView(() => ShowEditor(null), EditSelectedProduct,
            SearchAsync, exception => ReportFailure(DiagnosticOperation.ProductSearch, exception));
        List.manageCategories.Content = ShopUi.Text("Group / Category masters", "वर्ग / श्रेणी मास्टर");
        List.manageCategories.Command = new AsyncCommand(ManageCategoriesAsync,
            exception => ReportFailure(DiagnosticOperation.ProductSave, exception));
        List.managePhoto.Command = new AsyncCommand(ManagePhotoAsync,
            exception => ReportFailure(DiagnosticOperation.ProductSave, exception));
        List.manageUnits.Command = new AsyncCommand(ManageUnitsAsync,
            exception => ReportFailure(DiagnosticOperation.ProductSave, exception));
        Editor = new ProductEditorView(SaveAsync, () => ShowListAsync(),
            exception => ReportFailure(DiagnosticOperation.ProductSave, exception));
        workflow = new ProductWorkflow(workspace,
            new ProductWorkflowView(List, Editor.productSave, feedback, status,
                host.ReturnToOwnerLogin, () => ShowListAsync(afterSave: true)));
        NavigationButton.Command = new AsyncCommand(() => ShowListAsync(),
            exception => ReportFailure(DiagnosticOperation.ProductSearch, exception));
    }

    internal FrameworkElement[] ReusableControls =>
    [
        NavigationButton, List.productSearch, List.productFind, List.productGrid, List.productAdd, List.productEdit,
        Editor.productName, Editor.productUnit, Editor.productPrice, Editor.productSku, Editor.productBarcode,
        Editor.productTrack, Editor.productSave, Editor.productCancel
    ];

    // Detach complete views, never the XAML-owned fields inside them.
    internal FrameworkElement[] ControlsToDetach =>
    [
        NavigationButton, List, List.productAdd, List.productEdit,
        Editor, Editor.productSave, Editor.productCancel
    ];

    internal void Reset()
    {
        Editor.productSave.IsDefault = false;
        List.productFind.IsDefault = false;
        List.Reset();
        Editor.Reset();
    }

    private bool CanOperate => !feedback.IsBusy && workspace.HasProductScope;

    private async Task ShowListAsync(bool afterSave = false)
    {
        if (!CanOperate) return;

        var panel = host.OpenPage(SetupPage.Products);
        List.Render(panel);
        List.managePhoto.Content = ShopUi.Text("Product photo", "सामान की फोटो");
        List.manageCategories.Content = ShopUi.Text("Group / Category masters", "वर्ग / श्रेणी मास्टर");
        host.ShowActions(List.productAdd, List.productEdit, List.productFind, List.productSearch);
        // Lay out the complete UserControl before showing the initial busy overlay.
        panel.UpdateLayout();
        host.RefreshLayout();
        panel.UpdateLayout();
        List.productSearch.BringIntoView();
        await workflow.RefreshAsync(List.SearchQuery, afterSave);
        if (List.Parent is not null)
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
        Editor.Render(panel, row, business.Currency, business.Modules.HasFlag(ShopModules.Inventory));
        host.ShowActions(Editor.productSave, Editor.productCancel, Editor.productSave,
            row is null ? Editor.productName : Editor.productPrice);
    }

    private async Task ManageCategoriesAsync()
    {
        if (!CanOperate || List.Parent is null || workspace.SelectedBusiness is not { } scope) return;
        var dialog = new CategoryMasterWindow(workspace, scope);
        if (Window.GetWindow(List) is Window owner) dialog.Owner = owner;
        dialog.ShowDialog();
        if (dialog.AccessDenied)
        {
            host.ReturnToOwnerLogin();
            return;
        }
        if (dialog.Changed) await ShowListAsync(afterSave: true);
    }

    private async Task ManagePhotoAsync()
    {
        if (!CanOperate || List.Parent is null || workspace.SelectedBusiness is not { } scope) return;
        if (List.SelectedProduct is not StagedProduct product)
        {
            status.Text = ShopUi.Text("Select a product first.", "पहले सामान चुनें।");
            return;
        }
        var dialog = new MasterPhotoWindow(workspace, scope, MasterImageKind.Product, product.Id, product.Name);
        if (Window.GetWindow(List) is Window owner) dialog.Owner = owner;
        dialog.ShowDialog();
        if (dialog.AccessDenied) host.ReturnToOwnerLogin();
        else if (dialog.Changed) await ShowListAsync(afterSave: true);
    }

    private async Task ManageUnitsAsync()
    {
        if (!CanOperate || List.Parent is null) return;
        if (List.SelectedProduct is not StagedProduct product)
        {
            status.Text = "Select a product to manage its units.";
            return;
        }

        var dialog = new ProductUnitsWindow(workspace, product);
        if (Window.GetWindow(List) is Window owner)
            dialog.Owner = owner;
        dialog.ShowDialog();
        if (dialog.AccessDenied)
        {
            host.ReturnToOwnerLogin();
            return;
        }
        if (dialog.Changed)
            await ShowListAsync(afterSave: true);
    }

    private async Task SaveAsync()
    {
        if (!CanOperate || Editor.Parent is null) return;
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
        if (!CanOperate || List.Parent is null) return;

        string query = List.SearchQuery;
        await workflow.SearchAsync(query);
    }

    private void ReportFailure(DiagnosticOperation operation, Exception exception)
    {
        LocalDiagnostics.Record(operation, exception);
        status.Text = "The operation could not be confirmed. Refresh the catalogue before retrying.";
#if BUSINESSLITE_UI_SMOKE
        if (test)
            throw new InvalidOperationException("Unexpected product command failure.", exception);
#endif
    }
}
