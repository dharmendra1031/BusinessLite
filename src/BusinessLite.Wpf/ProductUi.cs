using BusinessLite.Core.Setup;
using System.Globalization;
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
        productsNav.Click+=(_,_)=>ProductsPage();productFind.Click+=(_,_)=>RefreshProducts();
        productAdd.Click+=(_,_)=>ProductEditor(null);
        productEdit.Click+=(_,_)=>{
            if(productGrid.SelectedItem is ProductDisplay row) ProductEditor(row.Source);
            else status.Text="Select a product to edit its price.";
        };
        productSave.Click+=(_,_)=>SaveProduct();productCancel.Click+=(_,_)=>ProductsPage();
        foreach(var col in new[]{("Product","Name",2.5,100d),("Unit","Unit",1d,52d),("Selling price","Price",1.4,95d),("SKU","Sku",1.2,72d)})
            productGrid.Columns.Add(new DataGridTextColumn {Header=col.Item1,Binding=new Binding(col.Item2),
                Width=new DataGridLength(col.Item3,DataGridLengthUnitType.Star),MinWidth=col.Item4});
        System.Windows.Automation.AutomationProperties.SetName(productGrid,"Products");
        productUnit.ItemsSource=OwnerPreviewSession.StandardUnits;
    }

    private void ClearProductControls()
    {
        productGrid.ItemsSource=null;productSearch.Clear();productName.Clear();productPrice.Clear();productSku.Clear();
        productUnit.SelectedIndex=-1;productTrack.IsChecked=false;editingProduct=null;
    }

    private bool HasProductScope()=>ownerMode && !signedIn && ownerSession is not null && preview is not null;
    private void ProductsPage()
    {
        if(!HasProductScope()) return;
        Page("Products");
        var card=Card(body,preview!.BusinessName,"Catalogue staging • No live billing • Up to 100 matching items",740);
        Field(card,"Search by product name or SKU",productSearch,680);Primary(card,productFind);
        card.Children.Add(productGrid);Actions(productAdd,productEdit);
        productFind.IsDefault=true;PrepareKeyboard(productSearch);RefreshProducts();
    }

    private void RefreshProducts()
    {
        if(!HasProductScope() || productGrid.Parent is null) return;
        try
        {
            var rows=ownerSession!.SearchStagedProducts(preview!.BusinessId,preview.LocationId,productSearch.Text);
            productGrid.ItemsSource=rows.Select(row=>new ProductDisplay(row)).ToList();
            status.Text=rows.Count+" product(s) shown.";
        }
        catch(UnauthorizedAccessException) {OwnerLoginPage();status.Text="Owner access denied or expired.";}
        catch {productGrid.ItemsSource=null;status.Text="Catalogue unavailable. Check setup and try again.";}
    }

    private static string PriceText(long? price)=>price.HasValue?(price.Value/100m).ToString("0.00",CultureInfo.InvariantCulture):"Not set";
    private void ProductEditor(StagedProduct? row)
    {
        if(!HasProductScope()) return;
        Page(row is null?"New product":"Edit selling price");editingProduct=row;
        var card=Card(body,preview!.BusinessName,row is null?"Name and base unit are required.":"Price per "+row.BaseUnitCode+" • "+row.Name,550);
        if(row is null)
        {
            Field(card,"Product name *",productName,500);Field(card,"Base unit *",productUnit,500);productUnit.SelectedIndex=0;
            Field(card,"SKU (optional)",productSku,500);
        }
        Field(card,"Selling price ("+preview.Currency+", optional)",productPrice,500);
        if(row is not null) productPrice.Text=row.SellingPricePaise.HasValue?PriceText(row.SellingPricePaise):"";
        if(row is null && preview.Modules.HasFlag(ShopModules.Inventory))
        {productTrack.IsChecked=true;card.Children.Add(productTrack);}
        Actions(productSave,productCancel);productSave.IsDefault=true;PrepareKeyboard(row is null?productName:productPrice);
    }

    private void SaveProduct()
    {
        if(!HasProductScope() || productPrice.Parent is null) return;
        ClearFieldError();
        if(editingProduct is null && string.IsNullOrWhiteSpace(productName.Text)) {Invalid(productName,"Enter the product name.");return;}
        if(editingProduct is null && productUnit.SelectedItem is not StandardUnit) {Invalid(productUnit,"Select a base unit.");return;}
        long? paise=null;string value=productPrice.Text.Trim();
        if(value.Length!=0)
        {
            if(!decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out decimal amount) ||
                amount<=0 || amount>1000000000m || decimal.Round(amount,2)!=amount)
            {Invalid(productPrice,"Enter a positive price with at most two decimal places, or leave blank.");return;}
            paise=(long)(amount*100);
        }
        try
        {
            var scope=preview!;
            if(editingProduct is null)
                ownerSession!.CreateStagedProduct(scope.BusinessId,scope.LocationId,scope.SettingsRevision,
                    new(productName.Text,((StandardUnit)productUnit.SelectedItem!).Code,paise,
                        productTrack.Parent is not null && productTrack.IsChecked==true,productSku.Text));
            else ownerSession!.UpdateStagedPrice(scope.BusinessId,scope.LocationId,scope.SettingsRevision,
                editingProduct.Id,editingProduct.Revision,paise);
            ProductsPage();
            if(productGrid.Parent is not null) status.Text="Product saved.";
        }
        catch(UnauthorizedAccessException) {OwnerLoginPage();status.Text="Owner access denied or expired.";}
        catch(Microsoft.Data.Sqlite.SqliteException ex) when(ex.SqliteErrorCode==19) {status.Text="Product could not be saved. Check duplicate SKU or invalid data.";}
        catch {status.Text="Product could not be saved. Reload business settings and try again.";}
    }
}
