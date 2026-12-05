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
    private readonly Button productsNav=new(){Content="Products"};
    private readonly TextBox productSearch=new(){MaxLength=300};
    private readonly Button productFind=new(){Content="Search"};
    private readonly DataGrid productGrid=new(){IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,
        AutoGenerateColumns=false,SelectionMode=DataGridSelectionMode.Single,SelectionUnit=DataGridSelectionUnit.FullRow,
        HeadersVisibility=DataGridHeadersVisibility.Column,Height=230,Background=Brushes.White,RowHeight=32,
        GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,AlternatingRowBackground=Canvas};
    private readonly Button productAdd=new(){Content="New product"};
    private readonly Button productEdit=new(){Content="Edit selling price"};
    private readonly TextBox productName=new(){MaxLength=300};
    private readonly ComboBox productUnit=new();
    private readonly TextBox productPrice=new(){MaxLength=16};
    private readonly TextBox productSku=new(){MaxLength=128};
    private readonly TextBox productBarcode=new(){MaxLength=128};
    private readonly CheckBox productTrack=new(){Content="Track inventory"};
    private readonly Button productSave=new(){Content="Save product"};
    private readonly Button productCancel=new(){Content="Cancel"};
    private StagedProduct? editingProduct;
    private sealed record ProductDisplay(StagedProduct Source)
    {
        public string Name=>Source.Name;
        public string Unit=>Source.BaseUnitCode;
        public string Price=>PriceText(Source.SellingPricePaise);
        public string Sku=>Source.Sku??"";
        public string Barcode=>Source.Barcode??"";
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
            if(productGrid.SelectedItem is ProductDisplay row) ProductEditor(row.Source);
            else status.Text="Select a product to edit its price.";
        };
        productSave.Click+=(_,_)=>pendingProductAction=SaveProductAsync();productCancel.Click+=(_,_)=>ProductsPage();
        foreach(var col in new[]{("Product","Name",2.5,100d),("Unit","Unit",1d,52d),("Selling price","Price",1.4,95d),("SKU","Sku",1.2,72d),("Barcode","Barcode",1.6,100d)})
            productGrid.Columns.Add(new DataGridTextColumn {Header=col.Item1,Binding=new Binding(col.Item2),
                Width=new DataGridLength(col.Item3,DataGridLengthUnitType.Star),MinWidth=col.Item4});
        var headerStyle=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty,new SolidColorBrush(Color.FromRgb(246,248,252))));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty,Ink));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,8,8,8)));
        productGrid.ColumnHeaderStyle=headerStyle;
        productGrid.HorizontalGridLinesBrush=new SolidColorBrush(Color.FromRgb(233,237,244));
        var priceStyle=new Style(typeof(TextBlock));
        priceStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Right));
        priceStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(4,0,8,0)));
        ((DataGridTextColumn)productGrid.Columns[2]).ElementStyle=priceStyle;
        System.Windows.Automation.AutomationProperties.SetName(productGrid,"Products");
        productUnit.ItemsSource=OwnerPreviewSession.StandardUnits;
    }

    private void ClearProductControls()
    {
        productGrid.ItemsSource=null;productSearch.Clear();productName.Clear();productPrice.Clear();productSku.Clear();productBarcode.Clear();
        productUnit.SelectedIndex=-1;productTrack.IsChecked=false;editingProduct=null;
    }

    private bool HasProductScope()=>ownerMode && !signedIn && ownerSession is not null && preview is not null;
    private void ProductsPage(bool afterSave = false)
    {
        if(!HasProductScope()) return;
        Page("Products");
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
            productGrid.ItemsSource = null;
            status.Text = "Catalogue unavailable. Check setup and try again.";
            return;
        }

        BindProducts(result.Value);
        if (afterSave) status.Text = "Product saved.";
    }

    private void BindProducts(IReadOnlyList<StagedProduct> rows)
    {
        productGrid.ItemsSource = rows.Select(row => new ProductDisplay(row)).ToList();
        status.Text = rows.Count + " product(s) shown.";
    }

    private static string PriceText(long? price) => ProductApplicationService.FormatPrice(price);
    private void ProductEditor(StagedProduct? row)
    {
        if(!HasProductScope()) return;
        Page(row is null?"New product":"Edit selling price");editingProduct=row;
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

        var unit = productUnit.SelectedItem as StandardUnit;
        var validation = ProductApplicationService.ValidateDraft(
            editingProduct is null, productName.Text, unit, productBarcode.Text, productPrice.Text);
        if (!validation.IsValid)
        {
            Control field = validation.Field switch
            {
                ProductField.Name => productName,
                ProductField.Unit => productUnit,
                ProductField.Barcode => productBarcode,
                _ => productPrice
            };
            Invalid(field, validation.Message!);
            return;
        }

        // Capture all control values before dispatching the operation.
        var scope = preview!;
        var session = ownerSession!;
        var existing = editingProduct;
        var price = validation.PricePaise;
        NewStagedProduct? input = existing is null
            ? new(productName.Text, unit!.Code, price,
                productTrack.Parent is not null && productTrack.IsChecked == true, productSku.Text, productBarcode.Text)
            : null;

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
            productGrid.ItemsSource = null;
            status.Text = result.Message!;
            SetOutcomeButton(productFind, false);
            try { ShowOutcome(false, "Search failed", result.Message!); }
            finally { ResetOutcomeButton(productFind); }
            return;
        }

        BindProducts(result.Value);
    }
}
