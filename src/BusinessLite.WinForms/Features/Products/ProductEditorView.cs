using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;

namespace BusinessLite.WinForms;

// Owns editor controls and draft state; no navigation or database operations.
internal sealed class ProductEditorView
{
    internal readonly TextBox productName = new() { MaxLength = 300 };
    internal readonly ComboBox productUnit = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    internal readonly TextBox productPrice = new() { MaxLength = 16 };
    internal readonly TextBox productSku = new() { MaxLength = 128 };
    internal readonly TextBox productBarcode = new() { MaxLength = 128 };
    internal readonly CheckBox productTrack = new() { Text = "Track inventory", AutoSize = true };
    internal readonly Button productSave = new() { Text = "Save product" };
    internal readonly Button productCancel = new() { Text = "Cancel" };
    internal StagedProduct? EditingProduct { get; set; }

    internal ProductEditorView()
    {
        productUnit.Items.AddRange(OwnerPreviewSession.StandardUnits.Cast<object>().ToArray());
    }

    internal void Reset()
    {
        productName.Clear();
        productPrice.Clear();
        productSku.Clear();
        productBarcode.Clear();
        productUnit.SelectedIndex = -1;
        productTrack.Checked = false;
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
            productTrack.Parent is not null && productTrack.Checked, productSku.Text, productBarcode.Text)
        : null;
}
