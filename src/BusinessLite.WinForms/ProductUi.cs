using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;

namespace BusinessLite.WinForms;

internal sealed partial class SetupForm
{
    private Task pendingProductAction = Task.CompletedTask;
    private readonly Button productsNav = new() { Text = "Products" };
    private readonly ProductListView productList = new(Canvas, Ink);
    private readonly ProductEditorView productEditor = new();

    private TextBox productSearch => productList.productSearch;
    private Button productFind => productList.productFind;
    private DataGridView productGrid => productList.productGrid;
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
    private StagedProduct? editingProduct
    {
        get => productEditor.EditingProduct;
        set => productEditor.EditingProduct = value;
    }

    // A short heading colour transition changes only paint, not layout or input.
    private readonly System.Windows.Forms.Timer headingTimer = new() { Interval = 16 };
    private Label? animatedHeading;
    private long headingStart;
    private void AnimateHeading(Label heading)
    {
        headingTimer.Stop(); animatedHeading = null;
        if (test || !Visible || !SystemInformation.IsMenuAnimationEnabled) return;
        animatedHeading = heading; heading.ForeColor = Muted;
        headingStart = System.Diagnostics.Stopwatch.GetTimestamp(); headingTimer.Start();
    }

    private void WireProducts()
    {
        headingTimer.Tick += (_, _) =>
        {
            if (animatedHeading is null || animatedHeading.IsDisposed) { headingTimer.Stop(); return; }
            double progress = Math.Min(1, System.Diagnostics.Stopwatch.GetElapsedTime(headingStart).TotalMilliseconds / 180);
            animatedHeading.ForeColor = Color.FromArgb((int)(Muted.R + (Ink.R - Muted.R) * progress),
                (int)(Muted.G + (Ink.G - Muted.G) * progress), (int)(Muted.B + (Ink.B - Muted.B) * progress));
            if (progress >= 1) { headingTimer.Stop(); animatedHeading = null; }
        };
        productsNav.Click += (_, _) => pendingProductAction = RunProductActionAsync(() => ProductsPageAsync(), DiagnosticOperation.ProductSearch);
        productFind.Click += (_, _) => pendingProductAction = RunProductActionAsync(SearchProductsAsync, DiagnosticOperation.ProductSearch);
        productAdd.Click += (_, _) => ProductEditor(null);
        productEdit.Click += (_, _) =>
        {
            if (productList.SelectedProduct is StagedProduct row) ProductEditor(row);
            else status.Text = "Select a product to edit its price.";
        };
        productSave.Click += (_, _) => pendingProductAction = RunProductActionAsync(SaveProductAsync, DiagnosticOperation.ProductSave);
        productCancel.Click += (_, _) => pendingProductAction = RunProductActionAsync(() => ProductsPageAsync(), DiagnosticOperation.ProductSearch);
    }

    private async Task RunProductActionAsync(Func<Task> action, DiagnosticOperation operation)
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

    private void ClearProductControls()
    {
        productList.Reset();
        productEditor.Reset();
    }

    private bool HasProductScope() => workspaceState.HasProductScope;
    private async Task ProductsPageAsync(bool afterSave = false)
    {
        if (feedback.IsBusy || !HasProductScope()) return;
        var panel = Page(SetupPage.Products);
        var card = Card("My products", "Catalogue staging • Up to 100 matches • Billing not enabled", 1200);
        var toolbar = Row();
        var searchField = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Tag = 440,
            Margin = new Padding(0, 0, 8, 0)
        };
        Field(searchField, "Search name, SKU or barcode", productSearch, 420); toolbar.Controls.Add(searchField);
        Primary(toolbar, productFind); productFind.Width = Px(112); productFind.Margin = new Padding(0, Px(26), 0, Px(4));
        card.Controls.Add(toolbar);
        productGrid.Tag = 1160; productGrid.AccessibleName = "Products"; card.Controls.Add(productGrid); panel.Controls.Add(card);
        Actions(productAdd, productEdit); AcceptButton = productFind; PrepareKeyboard(productSearch);
        await productWorkflow.RefreshAsync(productSearch.Text, afterSave);
        if (productGrid.Parent is not null) PrepareKeyboard(productSearch);
    }

    private static string PriceText(long? price) => ProductApplicationService.FormatPrice(price);
    private void ProductEditor(StagedProduct? row)
    {
        if (!HasProductScope()) return;
        var panel = Page(row is null ? SetupPage.ProductCreate : SetupPage.ProductPrice);
        editingProduct = row;
        if (row is null)
        {
            var fields = Row();
            var identity = Card("Product details", "Name and base unit are required.", 330);
            Field(identity, "Product name *", productName, 294); Field(identity, "Base stock unit *", productUnit, 294);
            productUnit.SelectedIndex = 0;
            Field(identity, "Item code / SKU (optional)", productSku, 294);
            Field(identity, "Barcode (optional)", productBarcode, 294);
            fields.Controls.Add(identity);
            var pricing = Card("Pricing & inventory", "Set a price per base unit, not per pack.", 330);
            Field(pricing, "Selling price (" + preview!.Currency + ", optional)", productPrice, 294);
            pricing.Controls.Add(new Label { Text = "Leave blank if the item is not priced yet.", AutoSize = true, ForeColor = Muted, MaximumSize = new Size(294, 0) });
            if (preview.Modules.HasFlag(ShopModules.Inventory))
            { productTrack.Checked = true; pricing.Controls.Add(productTrack); }
            fields.Controls.Add(pricing); panel.Controls.Add(fields);
        }
        else
        {
            var card = Card("Selling price", row.Name + " • " + row.BaseUnitCode, 550);
            Field(card, "Price per " + row.BaseUnitCode + " (" + preview!.Currency + ", optional)", productPrice, 500);
            productPrice.Text = row.SellingPricePaise.HasValue ? PriceText(row.SellingPricePaise) : "";
            panel.Controls.Add(card);
        }
        Actions(productSave, productCancel); AcceptButton = productSave; PrepareKeyboard(row is null ? productName : productPrice);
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
        var existing = editingProduct;
        var price = validation.PricePaise;
        NewStagedProduct? input = productEditor.CreateInput(price);

        await productWorkflow.SaveAsync(input, existing, price);
    }

    private async Task SearchProductsAsync()
    {
        if (feedback.IsBusy || !HasProductScope() || productGrid.Parent is null) return;
        string query = productSearch.Text;

        await productWorkflow.SearchAsync(query);
    }
}
