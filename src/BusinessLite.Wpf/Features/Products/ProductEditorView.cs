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
