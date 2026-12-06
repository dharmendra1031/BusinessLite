using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BusinessLite.Wpf;

internal sealed partial class SetupWindow
{
    private readonly bool uiTest;
    private readonly Button productsNav = new() { Content = "Products" };
    private readonly ProductListView productList = new(Canvas, Ink);
    private readonly ProductEditorView productEditor = new();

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
    private StagedProduct? editingProduct
    {
        get => productEditor.EditingProduct;
        set => productEditor.EditingProduct = value;
    }

    private void AnimateHeading(TextBlock heading)
    {
        if(uiTest || !IsLoaded || !SystemParameters.MenuAnimation) return;
        heading.BeginAnimation(OpacityProperty,new DoubleAnimation(0.78,1,TimeSpan.FromMilliseconds(180))
            {FillBehavior=FillBehavior.Stop,EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}});
    }

    private void AnimateButton(Button button,bool hover)
    {
        if(uiTest || !SystemParameters.MenuAnimation || button.Background is not SolidColorBrush brush || brush.IsFrozen) return;
        var original=(Color)brush.GetAnimationBaseValue(SolidColorBrush.ColorProperty);
        var target=hover?Color.FromRgb((byte)(original.R+(255-original.R)*0.06),
            (byte)(original.G+(255-original.G)*0.06),(byte)(original.B+(255-original.B)*0.06)):original;
        brush.BeginAnimation(SolidColorBrush.ColorProperty,new ColorAnimation(brush.Color,target,TimeSpan.FromMilliseconds(150))
            {FillBehavior=FillBehavior.HoldEnd});
    }

    private void WireProducts()
    {
        productsNav.Click+=(_,_)=>ProductsPage();productFind.Click+=(_,_)=>pendingProductAction=SearchProductsAsync();
        productAdd.Click+=(_,_)=>ProductEditor(null);
        productEdit.Click+=(_,_)=>{
            if (productList.SelectedProduct is StagedProduct row) ProductEditor(row);
            else status.Text="Select a product to edit its price.";
        };
        productSave.Click+=(_,_)=>pendingProductAction=SaveProductAsync();productCancel.Click+=(_,_)=>ProductsPage();
    }

    private void ClearProductControls()
    {
        productList.Reset();
        productEditor.Reset();
    }

    private bool HasProductScope()=>ownerMode && !signedIn && ownerSession is not null && preview is not null;
    private void ProductsPage(bool afterSave = false)
    {
        if(!HasProductScope()) return;
        Page(SetupPage.Products);
        var card=Card(body,"My products","Catalogue staging • Up to 100 matches • Billing not enabled",1200);
        Field(card,"Search name, SKU or barcode",productSearch,1200);
        Primary(card,productFind);productFind.MinWidth=112;productFind.Margin=new Thickness(0,0,0,10);
        card.Children.Add(productGrid);Actions(productAdd,productEdit);
        productFind.IsDefault=true;PrepareKeyboard(productSearch);RefreshProducts(afterSave);
    }

    private void RefreshProducts(bool afterSave)
    {
        if (!HasProductScope() || productGrid.Parent is null) return;

        var result = ProductApplicationService.Search(ownerSession!, preview!, productSearch.Text);
        if (result.Error == ProductOperationError.AccessDenied)
        {
            OwnerLoginPage();
            status.Text = result.Message!;
            return;
        }

        if (!result.Succeeded)
        {
            productList.ClearRows();
            status.Text = "Catalogue unavailable. Check setup and try again.";
            return;
        }

        BindProducts(result.Value);
        if (afterSave) status.Text = "Product saved.";
    }

    private void BindProducts(IReadOnlyList<StagedProduct> rows)
    {
        productList.Bind(rows);
        status.Text = rows.Count + " product(s) shown.";
    }

    private static string PriceText(long? price) => ProductApplicationService.FormatPrice(price);
    private void ProductEditor(StagedProduct? row)
    {
        if(!HasProductScope()) return;
        Page(row is null ? SetupPage.ProductCreate : SetupPage.ProductPrice);editingProduct=row;
        if(row is null)
        {
            var fields=new WrapPanel {Orientation=Orientation.Horizontal};body.Children.Add(fields);
            var identity=Card(fields,"Product details","Name and base unit are required.",330);
            Field(identity,"Product name *",productName,294);Field(identity,"Base stock unit *",productUnit,294);productUnit.SelectedIndex=0;
            Field(identity,"Item code / SKU (optional)",productSku,294);
            Field(identity,"Barcode (optional)",productBarcode,294);
            var pricing=Card(fields,"Pricing & inventory","Set a price per base unit, not per pack.",330);
            Field(pricing,"Selling price ("+preview!.Currency+", optional)",productPrice,294);
            pricing.Children.Add(Copy("Leave blank if the item is not priced yet.",12,Muted));
            if(preview.Modules.HasFlag(ShopModules.Inventory))
            {productTrack.IsChecked=true;pricing.Children.Add(productTrack);}
        }
        else
        {
            var card=Card(body,"Selling price",row.Name+" • "+row.BaseUnitCode,550);
            Field(card,"Price per "+row.BaseUnitCode+" ("+preview!.Currency+", optional)",productPrice,500);
            productPrice.Text=row.SellingPricePaise.HasValue?PriceText(row.SellingPricePaise):"";
        }
        Actions(productSave,productCancel);productSave.IsDefault=true;PrepareKeyboard(row is null?productName:productPrice);
    }

    private async Task SaveProductAsync()
    {
        if (actionBusy || !HasProductScope() || productPrice.Parent is null) return;
        ClearFieldError();

        var validation = productEditor.ValidateDraft();
        if (!validation.IsValid)
        {
            Invalid(productEditor.FieldFor(validation.Field), validation.Message!);
            return;
        }

        // Capture all control values before dispatching the operation.
        var scope = preview!;
        var session = ownerSession!;
        var existing = editingProduct;
        var price = validation.PricePaise;
        NewStagedProduct? input = productEditor.CreateInput(price);

        ProductOperationResult<long> result;
        BeginAction(productSave, "Saving…", true);
        try
        {
            result = await Task.Run(() => ProductApplicationService.Save(session, scope, input, existing, price));
        }
        finally { EndAction(productSave); }

        if (result.Error == ProductOperationError.AccessDenied)
        {
            OwnerLoginPage();
            status.Text = result.Message!;
            ShowOutcome(false, "Access denied", result.Message!);
            return;
        }

        if (!result.Succeeded)
        {
            status.Text = result.Message!;
            SetOutcomeButton(productSave, false);
            try { ShowOutcome(false, "Product not saved", result.Message!); }
            finally { ResetOutcomeButton(productSave); }
            return;
        }

        SetOutcomeButton(productSave, true);
        status.Text = "Product saved.";
        try { ShowOutcome(true, "Product saved", "Your product changes were committed successfully."); }
        finally { ResetOutcomeButton(productSave); }
        ProductsPage(afterSave: true);
    }

    private async Task SearchProductsAsync()
    {
        if (actionBusy || !HasProductScope() || productGrid.Parent is null) return;
        var scope = preview!;
        var session = ownerSession!;
        string query = productSearch.Text;

        ProductOperationResult<IReadOnlyList<StagedProduct>> result;
        BeginAction(productFind, "Loading…", false);
        try
        {
            result = await Task.Run(() => ProductApplicationService.Search(session, scope, query));
        }
        finally { EndAction(productFind); }

        if (result.Error == ProductOperationError.AccessDenied)
        {
            OwnerLoginPage();
            status.Text = result.Message!;
            ShowOutcome(false, "Access denied", result.Message!);
            return;
        }

        if (!result.Succeeded)
        {
            productList.ClearRows();
            status.Text = result.Message!;
            SetOutcomeButton(productFind, false);
            try { ShowOutcome(false, "Search failed", result.Message!); }
            finally { ResetOutcomeButton(productFind); }
            return;
        }

        BindProducts(result.Value);
    }
}
