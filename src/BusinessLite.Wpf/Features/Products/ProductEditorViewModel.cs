using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Product draft state only. Authorization and transaction safety stay in Core.
internal sealed class ProductEditorViewModel : ObservableViewModel
{
    private string name = "";
    private string price = "";
    private string sku = "";
    private string barcode = "";
    private StandardUnit? unit;
    private bool trackStock;
    private bool inventoryAllowed;

    internal ProductEditorViewModel(Func<Task> save, Func<Task> cancel, Action<Exception> onError)
    {
        SaveCommand = new AsyncCommand(save, onError);
        CancelCommand = new AsyncCommand(cancel, onError);
    }

    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public IReadOnlyList<StandardUnit> Units => OwnerPreviewSession.StandardUnits;
    public string Name { get => name; set => SetField(ref name, value); }
    public string Price { get => price; set => SetField(ref price, value); }
    public string Sku { get => sku; set => SetField(ref sku, value); }
    public string Barcode { get => barcode; set => SetField(ref barcode, value); }
    public StandardUnit? Unit { get => unit; set => SetField(ref unit, value); }
    public bool TrackStock { get => trackStock; set => SetField(ref trackStock, value); }

    internal StagedProduct? EditingProduct { get; private set; }

    internal void Begin(StagedProduct? product, bool allowInventory)
    {
        Reset();
        EditingProduct = product;
        inventoryAllowed = product is null && allowInventory;
        if (product is null)
        {
            Unit = Units.FirstOrDefault();
            TrackStock = inventoryAllowed;
        }
        else
        {
            Price = product.SellingPricePaise.HasValue
                ? ProductApplicationService.FormatPrice(product.SellingPricePaise)
                : "";
        }
    }

    internal void Reset()
    {
        EditingProduct = null;
        inventoryAllowed = false;
        Name = "";
        Price = "";
        Sku = "";
        Barcode = "";
        Unit = null;
        TrackStock = false;
    }

    internal ProductDraftValidation ValidateDraft() =>
        ProductApplicationService.ValidateDraft(EditingProduct is null, Name, Unit, Barcode, Price);

    internal NewStagedProduct? CreateInput(long? pricePaise) => EditingProduct is null
        ? new(Name, (Unit ?? throw new InvalidOperationException("Select a base unit.")).Code,
            pricePaise, inventoryAllowed && TrackStock, Sku, Barcode)
        : null;
}
