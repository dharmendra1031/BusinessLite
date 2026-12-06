using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BusinessLite.Wpf;

internal sealed partial class SetupWindow
{
    private readonly bool uiTest;
    private readonly Button productsNav = new() { Content = "Products" };
    private readonly ProductListView productList;
    private readonly ProductEditorView productEditor;

    private TextBox productSearch => productList.productSearch;
    private Button productFind => productList.productFind;
    private DataGrid productGrid => productList.productGrid;
    private Button productAdd => productList.productAdd;
    private Button productEdit => productList.productEdit;
    private TextBox productName => productEditor.productName;
    private ComboBox productUnit => productEditor.productUnit;
    private TextBox productPrice => productEditor.productPrice;
    private TextBox productSku => productEditor.productSku;
    private TextBox productBarcode => productEditor.productBarcode;
    private CheckBox productTrack => productEditor.productTrack;
    private Button productSave => productEditor.productSave;
    private Button productCancel => productEditor.productCancel;

    private void AnimateHeading(TextBlock heading)
    {
        if (uiTest || !IsLoaded || !SystemParameters.MenuAnimation) return;
        heading.BeginAnimation(OpacityProperty, new DoubleAnimation(0.78, 1, TimeSpan.FromMilliseconds(180))
        { FillBehavior = FillBehavior.Stop, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private void AnimateButton(Button button, bool hover)
    {
        if (uiTest || !SystemParameters.MenuAnimation || button.Background is not SolidColorBrush brush || brush.IsFrozen) return;
        var original = (Color)brush.GetAnimationBaseValue(SolidColorBrush.ColorProperty);
        var target = hover ? Color.FromRgb((byte)(original.R + (255 - original.R) * 0.06),
            (byte)(original.G + (255 - original.G) * 0.06), (byte)(original.B + (255 - original.B) * 0.06)) : original;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(brush.Color, target, TimeSpan.FromMilliseconds(150))
        { FillBehavior = FillBehavior.HoldEnd });
    }

    private void WireProducts()
    {
        productsNav.Command = new AsyncCommand(() => ProductsPageAsync(),
            exception => ReportProductActionFailure(DiagnosticOperation.ProductSearch, exception));
    }

    private void ReportProductActionFailure(DiagnosticOperation operation, Exception exception)
    {
        LocalDiagnostics.Record(operation, exception);
        status.Text = "The operation could not be confirmed. Refresh the catalogue before retrying.";
#if BUSINESSLITE_UI_SMOKE
        if (uiTest)
            throw new InvalidOperationException("Unexpected product command failure.", exception);
#endif
    }

    private void EditSelectedProduct()
    {
        if (productList.SelectedProduct is StagedProduct row)
            ProductEditor(row);
        else
            status.Text = "Select a product to edit its price.";
    }

    private void ClearProductControls()
    {
        productList.Reset();
        productEditor.Reset();
    }

    private bool HasProductScope() => workspaceState.HasProductScope;
    private async Task ProductsPageAsync(bool afterSave = false)
    {
        if (feedback.IsBusy || !HasProductScope()) return;
        Page(SetupPage.Products);
        productList.Render(body); Actions(productAdd, productEdit);
        productFind.IsDefault = true; PrepareKeyboard(productSearch);
        await productWorkflow.RefreshAsync(productList.SearchQuery, afterSave);
        if (productGrid.Parent is not null) PrepareKeyboard(productSearch);
    }

    private void ProductEditor(StagedProduct? row)
    {
        if (!HasProductScope()) return;
        Page(row is null ? SetupPage.ProductCreate : SetupPage.ProductPrice);
        productEditor.Render(body, row, preview!.Currency,
            preview.Modules.HasFlag(ShopModules.Inventory));
        Actions(productSave, productCancel); productSave.IsDefault = true; PrepareKeyboard(row is null ? productName : productPrice);
    }

    private async Task SaveProductAsync()
    {
        if (feedback.IsBusy || !HasProductScope() || productPrice.Parent is null) return;
        ClearFieldError();

        var validation = productEditor.ValidateDraft();
        if (!validation.IsValid)
        {
            Invalid(productEditor.FieldFor(validation.Field), validation.Message!);
            return;
        }

        // Capture all control values before dispatching the operation.
        var existing = productEditor.EditingProduct;
        var price = validation.PricePaise;
        NewStagedProduct? input = productEditor.CreateInput(price);

        await productWorkflow.SaveAsync(input, existing, price);
    }

    private async Task SearchProductsAsync()
    {
        if (feedback.IsBusy || !HasProductScope() || productGrid.Parent is null) return;
        string query = productList.SearchQuery;

        await productWorkflow.SearchAsync(query);
    }
}
