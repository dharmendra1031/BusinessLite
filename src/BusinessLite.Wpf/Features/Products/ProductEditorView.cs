using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BusinessLite.Wpf;

// Owns editor controls and draft state; no navigation or database operations.
internal sealed class ProductEditorView
{
    internal readonly TextBox productName=new(){MaxLength=300};
    internal readonly ComboBox productUnit=new();
    internal readonly TextBox productPrice=new(){MaxLength=16};
    internal readonly TextBox productSku=new(){MaxLength=128};
    internal readonly TextBox productBarcode=new(){MaxLength=128};
    internal readonly CheckBox productTrack=new(){Content="Track inventory"};
    internal readonly Button productSave=new(){Content="Save product"};
    internal readonly Button productCancel=new(){Content="Cancel"};
    internal StagedProduct? EditingProduct { get; set; }

    internal ProductEditorView()
    {
        productUnit.ItemsSource=OwnerPreviewSession.StandardUnits;
    }

    internal void Reset()
    {
        productName.Clear();
        productPrice.Clear();
        productSku.Clear();
        productBarcode.Clear();
        productUnit.SelectedIndex = -1;
        productTrack.IsChecked = false;
        EditingProduct = null;
    }

    internal ProductDraftValidation ValidateDraft() =>
        ProductApplicationService.ValidateDraft(EditingProduct is null, productName.Text,
            productUnit.SelectedItem as StandardUnit, productBarcode.Text, productPrice.Text);

    internal Control FieldFor(ProductField field) => field switch
    {
        ProductField.Name => productName,
        ProductField.Unit => productUnit,
        ProductField.Barcode => productBarcode,
        _ => productPrice
    };

    internal NewStagedProduct? CreateInput(long? pricePaise) => EditingProduct is null
        ? new(productName.Text, ((StandardUnit)productUnit.SelectedItem!).Code, pricePaise,
            productTrack.Parent is not null && productTrack.IsChecked == true, productSku.Text, productBarcode.Text)
        : null;
}
