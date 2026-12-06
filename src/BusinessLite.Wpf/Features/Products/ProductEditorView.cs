using static BusinessLite.Wpf.PageElements;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Loads native controls from XAML and delegates draft state to the view model.
internal sealed class ProductEditorView
{
    private readonly ProductEditorViewModel viewModel;

    internal TextBox productName { get; }
    internal ComboBox productUnit { get; }
    internal TextBox productPrice { get; }
    internal TextBox productSku { get; }
    internal TextBox productBarcode { get; }
    internal CheckBox productTrack { get; }
    internal Button productSave { get; }
    internal Button productCancel { get; }

    internal ProductEditorView(Func<Task> save, Func<Task> cancel, Action<Exception> onError)
    {
        viewModel = new ProductEditorViewModel(save, cancel, onError);
        var resources = new ResourceDictionary
        {
            Source = new Uri("/BusinessLite.Wpf;component/Features/Products/ProductEditorResources.xaml", UriKind.Relative)
        };
        productName = (TextBox)resources["ProductName"];
        productUnit = (ComboBox)resources["ProductUnit"];
        productPrice = (TextBox)resources["ProductPrice"];
        productSku = (TextBox)resources["ProductSku"];
        productBarcode = (TextBox)resources["ProductBarcode"];
        productTrack = (CheckBox)resources["ProductTrack"];
        productSave = (Button)resources["ProductSave"];
        productCancel = (Button)resources["ProductCancel"];

        foreach (var field in new Control[] { productName, productUnit, productPrice, productSku, productBarcode, productTrack, productSave, productCancel })
            field.DataContext = viewModel;
    }

    internal StagedProduct? EditingProduct => viewModel.EditingProduct;
    internal void Begin(StagedProduct? product, bool allowInventory) => viewModel.Begin(product, allowInventory);
    internal void Render(StackPanel body, StagedProduct? row, string currency, bool allowInventory)
    {
        Begin(row, allowInventory);
        if (row is null)
        {
            var fields = new WrapPanel { Orientation = Orientation.Horizontal }; body.Children.Add(fields);
            var identity = Card(fields, body, "Product details", "Name and base unit are required.", 330);
            Field(identity, "Product name *", productName, 294); Field(identity, "Base stock unit *", productUnit, 294);
            Field(identity, "Item code / SKU (optional)", productSku, 294);
            Field(identity, "Barcode (optional)", productBarcode, 294);
            var pricing = Card(fields, body, "Pricing & inventory", "Set a price per base unit, not per pack.", 330);
            Field(pricing, "Selling price (" + currency + ", optional)", productPrice, 294);
            pricing.Children.Add(Copy("Leave blank if the item is not priced yet.", 12, ThemePalette.Get("Muted")));
            if (allowInventory) pricing.Children.Add(productTrack);
        }
        else
        {
            var card = Card(body, body, "Selling price", row.Name + " • " + row.BaseUnitCode, 550);
            Field(card, "Price per " + row.BaseUnitCode + " (" + currency + ", optional)", productPrice, 500);
        }
    }

    internal void Reset() => viewModel.Reset();
    internal ProductDraftValidation ValidateDraft() => viewModel.ValidateDraft();
    internal NewStagedProduct? CreateInput(long? pricePaise) => viewModel.CreateInput(pricePaise);

    internal Control FieldFor(ProductField field) => field switch
    {
        ProductField.Name => productName,
        ProductField.Unit => productUnit,
        ProductField.Barcode => productBarcode,
        _ => productPrice
    };
}
