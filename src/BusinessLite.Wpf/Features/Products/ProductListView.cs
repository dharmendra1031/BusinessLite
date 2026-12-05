using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BusinessLite.Wpf;

internal sealed record ProductDisplay(StagedProduct Source)
{
    public string Name => Source.Name;
    public string Unit => Source.BaseUnitCode;
    public string Price => ProductApplicationService.FormatPrice(Source.SellingPricePaise);
    public string Sku => Source.Sku ?? "";
    public string Barcode => Source.Barcode ?? "";
}

// Owns product register controls, selection and row presentation.
internal sealed class ProductListView
{
    internal readonly TextBox productSearch=new(){MaxLength=300};
    internal readonly Button productFind=new(){Content="Search"};
    internal readonly DataGrid productGrid=new(){IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,
        AutoGenerateColumns=false,SelectionMode=DataGridSelectionMode.Single,SelectionUnit=DataGridSelectionUnit.FullRow,
        HeadersVisibility=DataGridHeadersVisibility.Column,Height=230,Background=Brushes.White,RowHeight=32,
        GridLinesVisibility=DataGridGridLinesVisibility.Horizontal};
    internal readonly Button productAdd=new(){Content="New product"};
    internal readonly Button productEdit=new(){Content="Edit selling price"};

    internal ProductListView(Brush canvas, Brush ink)
    {
        productGrid.AlternatingRowBackground = canvas;
        foreach(var col in new[]{("Product","Name",2.5,100d),("Unit","Unit",1d,52d),("Selling price","Price",1.4,95d),("SKU","Sku",1.2,72d),("Barcode","Barcode",1.6,100d)})
            productGrid.Columns.Add(new DataGridTextColumn {Header=col.Item1,Binding=new Binding(col.Item2),
                Width=new DataGridLength(col.Item3,DataGridLengthUnitType.Star),MinWidth=col.Item4});
        var headerStyle=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty,new SolidColorBrush(Color.FromRgb(246,248,252))));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty,ink));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,8,8,8)));
        productGrid.ColumnHeaderStyle=headerStyle;
        productGrid.HorizontalGridLinesBrush=new SolidColorBrush(Color.FromRgb(233,237,244));
        var priceStyle=new Style(typeof(TextBlock));
        priceStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Right));
        priceStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(4,0,8,0)));
        ((DataGridTextColumn)productGrid.Columns[2]).ElementStyle=priceStyle;
        System.Windows.Automation.AutomationProperties.SetName(productGrid,"Products");
    }

    internal StagedProduct? SelectedProduct =>
        (productGrid.SelectedItem as ProductDisplay)?.Source;

    internal void Bind(IReadOnlyList<StagedProduct> rows)
    {
        productGrid.ItemsSource = rows.Select(row => new ProductDisplay(row)).ToList();
    }

    internal void ClearRows() => productGrid.ItemsSource = null;
    internal void Reset()
    {
        ClearRows();
        productSearch.Clear();
    }
}
