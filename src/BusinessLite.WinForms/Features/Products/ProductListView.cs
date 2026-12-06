using static BusinessLite.WinForms.PageElements;
using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;

namespace BusinessLite.WinForms;

// Owns product register controls, selection and row presentation.
internal sealed class ProductListView
{
    internal readonly TextBox productSearch = new() { MaxLength = 300 };
    internal readonly Button productFind = new() { Text = "Search" };
    internal readonly DataGridView productGrid = new()
    {
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        MultiSelect = false,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        BackgroundColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle,
        Height = 230
    };
    internal readonly Button productAdd = new() { Text = "New product" };
    internal readonly Button productEdit = new() { Text = "Edit selling price" };

    internal ProductListView(Color canvas, Color ink)
    {
        productGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Product", FillWeight = 45, MinimumWidth = 100 });
        productGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Unit", FillWeight = 16, MinimumWidth = 52 });
        productGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Selling price", FillWeight = 25, MinimumWidth = 95 });
        productGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "SKU", FillWeight = 24, MinimumWidth = 72 });
        productGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Barcode", FillWeight = 30, MinimumWidth = 100 });
        productGrid.ColumnHeadersHeight = 36; productGrid.RowTemplate.Height = 34;
        productGrid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        productGrid.GridColor = Color.FromArgb(233, 237, 244);
        productGrid.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        productGrid.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        productGrid.EnableHeadersVisualStyles = false;
        productGrid.ColumnHeadersDefaultCellStyle.BackColor = canvas; productGrid.ColumnHeadersDefaultCellStyle.ForeColor = ink;
        productGrid.AlternatingRowsDefaultCellStyle.BackColor = canvas;
        productGrid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(224, 236, 255);
        productGrid.DefaultCellStyle.SelectionForeColor = ink;
    }

    internal void Render(FlowLayoutPanel panel, int bodyWidth, int dpi)
    {
        int Scale(int value) => (int)Math.Round(value * dpi / 96.0);
        var card = Card("My products", "Catalogue staging • Up to 100 matches • Billing not enabled", 1200);
        var toolbar = Row(bodyWidth);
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
        Primary(toolbar, productFind); productFind.Width = Scale(112); productFind.Margin = new Padding(0, Scale(26), 0, Scale(4));
        card.Controls.Add(toolbar);
        productGrid.Tag = 1160; productGrid.AccessibleName = "Products"; card.Controls.Add(productGrid); panel.Controls.Add(card);
    }

    internal StagedProduct? SelectedProduct =>
        productGrid.SelectedRows.Count == 1 ? productGrid.SelectedRows[0].Tag as StagedProduct : null;

    internal void Bind(IReadOnlyList<StagedProduct> rows)
    {
        productGrid.Rows.Clear();
        foreach (var row in rows)
        {
            int index = productGrid.Rows.Add(row.Name, row.BaseUnitCode,
                ProductApplicationService.FormatPrice(row.SellingPricePaise), row.Sku ?? "", row.Barcode ?? "");
            productGrid.Rows[index].Tag = row;
        }
    }

    internal void ClearRows() => productGrid.Rows.Clear();
    internal void Reset()
    {
        ClearRows();
        productSearch.Clear();
    }
}
