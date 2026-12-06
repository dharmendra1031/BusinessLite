using static BusinessLite.WinForms.PageElements;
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

    internal void Render(FlowLayoutPanel panel, int bodyWidth, StagedProduct? row, string currency, bool allowInventory)
    {
        EditingProduct = row;
        if (row is null)
        {
            var fields = Row(bodyWidth);
            var identity = Card("Product details", "Name and base unit are required.", 330);
            Field(identity, "Product name *", productName, 294); Field(identity, "Base stock unit *", productUnit, 294);
            productUnit.SelectedIndex = 0;
            Field(identity, "Item code / SKU (optional)", productSku, 294);
            Field(identity, "Barcode (optional)", productBarcode, 294);
            fields.Controls.Add(identity);
            var pricing = Card("Pricing & inventory", "Set a price per base unit, not per pack.", 330);
            Field(pricing, "Selling price (" + currency + ", optional)", productPrice, 294);
            pricing.Controls.Add(new Label { Text = "Leave blank if the item is not priced yet.", AutoSize = true, ForeColor = ThemePalette.Muted, MaximumSize = new Size(294, 0) });
            if (allowInventory)
            { productTrack.Checked = true; pricing.Controls.Add(productTrack); }
            fields.Controls.Add(pricing); panel.Controls.Add(fields);
        }
        else
        {
            var card = Card("Selling price", row.Name + " • " + row.BaseUnitCode, 550);
            Field(card, "Price per " + row.BaseUnitCode + " (" + currency + ", optional)", productPrice, 500);
            productPrice.Text = row.SellingPricePaise.HasValue ? ProductApplicationService.FormatPrice(row.SellingPricePaise) : "";
            panel.Controls.Add(card);
        }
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
