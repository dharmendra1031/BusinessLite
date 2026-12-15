using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed record ProductDisplay(StagedProduct Source)
{
    public System.Windows.Media.ImageSource? Photo => CataloguePhoto.Load(Source);
    public string Name => Source.Name;
    public string Unit => Source.BaseUnitCode;
    public string Price => ProductApplicationService.FormatPrice(Source.SellingPricePaise);
    public string Sku => Source.Sku ?? "";
    public string Barcode => Source.Barcode ?? "";
}

// Presentation state only. The authorized application service still owns all I/O.
internal sealed class ProductListViewModel : ObservableViewModel
{
    private IReadOnlyList<ProductDisplay> rows = Array.Empty<ProductDisplay>();
    private string searchQuery = "";

    public ICommand AddCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand SearchCommand { get; }

    internal ProductListViewModel(Action add, Action edit, Func<Task> search, Action<Exception> onError)
    {
        AddCommand = new DelegateCommand(add);
        EditCommand = new DelegateCommand(edit);
        SearchCommand = new AsyncCommand(search, onError);
    }

    public IReadOnlyList<ProductDisplay> Rows => rows;

    public string SearchQuery
    {
        get => searchQuery;
        set => SetField(ref searchQuery, value);
    }

    internal void ReplaceRows(IReadOnlyList<StagedProduct> products)
    {
        rows = products.Select(product => new ProductDisplay(product)).ToArray();
        OnPropertyChanged(nameof(Rows));
    }

    internal void ClearRows()
    {
        rows = Array.Empty<ProductDisplay>();
        OnPropertyChanged(nameof(Rows));
    }

    internal void Reset()
    {
        ClearRows();
        SearchQuery = "";
    }
}
