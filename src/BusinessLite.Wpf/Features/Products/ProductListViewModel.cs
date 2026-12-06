using System.ComponentModel;
using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed record ProductDisplay(StagedProduct Source)
{
    public string Name => Source.Name;
    public string Unit => Source.BaseUnitCode;
    public string Price => ProductApplicationService.FormatPrice(Source.SellingPricePaise);
    public string Sku => Source.Sku ?? "";
    public string Barcode => Source.Barcode ?? "";
}

// Presentation state only. The authorized application service still owns all I/O.
internal sealed class ProductListViewModel : INotifyPropertyChanged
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
        set
        {
            if (searchQuery == value) return;
            searchQuery = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SearchQuery)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void ReplaceRows(IReadOnlyList<StagedProduct> products)
    {
        rows = products.Select(product => new ProductDisplay(product)).ToArray();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Rows)));
    }

    internal void ClearRows()
    {
        rows = Array.Empty<ProductDisplay>();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Rows)));
    }

    internal void Reset()
    {
        ClearRows();
        SearchQuery = "";
    }
}
