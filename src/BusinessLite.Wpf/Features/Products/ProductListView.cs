using static BusinessLite.Wpf.PageElements;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Transitional native view: XAML owns control definitions and the view model owns row state.
// Existing shell continues to host the controls and coordinate authorized actions.
internal sealed class ProductListView
{
    private readonly ProductListViewModel viewModel;

    internal TextBox productSearch { get; }
    internal Button productFind { get; }
    internal DataGrid productGrid { get; }
    internal Button productAdd { get; }
    internal Button productEdit { get; }

    internal ProductListView(Action add, Action edit, Func<Task> search, Action<Exception> onError)
    {
        viewModel = new ProductListViewModel(add, edit, search, onError);
        var resources = new ResourceDictionary
        {
            Source = new Uri("/BusinessLite.Wpf;component/Features/Products/ProductListResources.xaml", UriKind.Relative)
        };

        productSearch = (TextBox)resources["ProductSearch"];
        productFind = (Button)resources["ProductFind"];
        productGrid = (DataGrid)resources["ProductGrid"];
        productAdd = (Button)resources["ProductAdd"];
        productEdit = (Button)resources["ProductEdit"];

        productSearch.DataContext = viewModel;
        productFind.DataContext = viewModel;
        productGrid.DataContext = viewModel;
        productAdd.DataContext = viewModel;
        productEdit.DataContext = viewModel;
    }

    internal string SearchQuery => viewModel.SearchQuery;
    internal void Render(StackPanel body)
    {
        var card = Card(body, body, "My products", "Catalogue staging • Up to 100 matches • Billing not enabled", 1200);
        Field(card, "Search name, SKU or barcode", productSearch, 1200);
        Primary(card, productFind); productFind.MinWidth = 112; productFind.Margin = new Thickness(0, 0, 0, 10);
        card.Children.Add(productGrid);
    }

    internal StagedProduct? SelectedProduct => (productGrid.SelectedItem as ProductDisplay)?.Source;

    internal void Bind(IReadOnlyList<StagedProduct> rows) => viewModel.ReplaceRows(rows);
    internal void ClearRows() => viewModel.ClearRows();
    internal void Reset() => viewModel.Reset();
}
