using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// The XAML view owns its visual tree; the feature supplies commands and state.
internal sealed partial class ProductListView : UserControl
{
    // These two buttons remain in the shared persistent action footer.
    internal Button productAdd { get; } = new() { Content = "New product" };
    internal Button productEdit { get; } = new() { Content = "Edit selling price" };

    private ProductListViewModel ViewModel => (ProductListViewModel)DataContext;

    public ProductListView()
    {
        InitializeComponent();
    }

    internal ProductListView(Action add, Action edit, Func<Task> search, Action<Exception> onError)
        : this()
    {
        var viewModel = new ProductListViewModel(add, edit, search, onError);
        DataContext = viewModel;
        // Footer buttons live outside this UserControl and need an explicit data context.
        productAdd.DataContext = viewModel;
        productEdit.DataContext = viewModel;
        productAdd.SetBinding(Button.CommandProperty, new System.Windows.Data.Binding(nameof(ProductListViewModel.AddCommand)));
        productEdit.SetBinding(Button.CommandProperty, new System.Windows.Data.Binding(nameof(ProductListViewModel.EditCommand)));
        productGrid.MouseDoubleClick += (_, _) =>
        {
            if (SelectedProduct is not null && productEdit.Command.CanExecute(null)) productEdit.Command.Execute(null);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat) return;
            if (PageElements.HandleSearchShortcut(e, productSearch)) return;
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
            {
                e.Handled = true;
                if (productAdd.Command.CanExecute(null)) productAdd.Command.Execute(null);
            }
            else if (e.Key == Key.Enter && productGrid.IsKeyboardFocusWithin && SelectedProduct is not null)
            {
                e.Handled = true;
                if (productEdit.Command.CanExecute(null)) productEdit.Command.Execute(null);
            }
        };
    }

    internal string SearchQuery => ViewModel.SearchQuery;

    internal void Render(StackPanel body)
    {
        Width = NativeLayout.FitWidth(body, 1200);
        listTitle.Text = ShopUi.Text("Product register", "सामान की सूची");
        shortcutHint.Text = ShopUi.Text("F2 Search • Ctrl+N New • Enter / double-click Edit price (up to 100 matches)",
            "F2 खोजें • Ctrl+N नया सामान • Enter / डबल क्लिक से भाव बदलें (100 तक)");
        productFind.Content = ShopUi.Text("Search", "खोजें");
        manageUnits.Content = ShopUi.Text("Units and barcodes", "इकाई और बारकोड");
        AutomationProperties.SetName(productSearch, ShopUi.Text("Search name, SKU or barcode", "नाम, सामान कोड या बारकोड खोजें"));
        AutomationProperties.SetName(productGrid, ShopUi.Text("Products", "सामान"));
        string[] headers = [ShopUi.Text("Product", "सामान"), ShopUi.Text("Unit", "इकाई"),
            ShopUi.Text("Selling price", "बिक्री भाव"), ShopUi.Text("SKU", "सामान कोड"),
            ShopUi.Text("Barcode", "बारकोड")];
        for (int i = 0; i < headers.Length; i++) productGrid.Columns[i].Header = headers[i];
        UpdateCount(productGrid.Items.Count);
        // The existing application applies common button styling during initialization.
        productFind.Margin = new Thickness(6, 0, 0, 0);
        body.Children.Add(this);
    }

    internal StagedProduct? SelectedProduct => (productGrid.SelectedItem as ProductDisplay)?.Source;

    internal void Bind(IReadOnlyList<StagedProduct> rows)
    {
        ViewModel.ReplaceRows(rows);
        UpdateCount(rows.Count);
    }

    private void UpdateCount(int count) =>
        resultCount.Text = count == 0 ? ShopUi.Text("No matching products", "कोई सामान नहीं मिला") :
            count == 100 ? ShopUi.Text("100 matches (limit)", "100 परिणाम (सीमा)") :
            count + ShopUi.Text(" products", " सामान");

    internal void ClearRows()
    {
        ViewModel.ClearRows();
        UpdateCount(0);
    }

    internal void Reset()
    {
        ViewModel.Reset();
        UpdateCount(0);
    }
}
