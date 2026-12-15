using System.Globalization;
using System.Windows;
using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// The dialog owns only display/input; the workspace owns authorization and persistence.
internal sealed partial class ProductUnitsWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private StagedProduct product;
    private bool busy;
    private bool loaded;
    private StagedUnitEditorData? editorData;

    internal bool Changed { get; private set; }
    internal bool AccessDenied { get; private set; }

    internal ProductUnitsWindow(DevelopmentWorkspace workspace, StagedProduct product)
    {
        this.workspace = workspace;
        this.product = product;
        InitializeComponent();
        heading.Text = product.Name + " • Base: " + product.BaseUnitCode;
        editActions.IsEnabled = false;
        unitChoice.SelectionChanged += (_, _) => UpdateConversionPreview();
        numerator.TextChanged += (_, _) => UpdateConversionPreview();
        denominator.TextChanged += (_, _) => UpdateConversionPreview();
        UpdateConversionPreview();
        Loaded += async (_, _) => await ReloadAsync();
        barcodeInput.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.IsRepeat) return;
            e.Handled = true;
            AddBarcode(barcodeInput, e);
        };
        priceInput.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.IsRepeat) return;
            e.Handled = true;
            SavePrice(priceInput, e);
        };
        Closing += (_, args) => { if (busy) args.Cancel = true; };
    }

    private AlternateUnitDraft? ReadConversion()
    {
        if (unitChoice.SelectedItem is not StandardUnit unit ||
            !long.TryParse(numerator.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long n) ||
            !long.TryParse(denominator.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long d) ||
            n < 1 || d < 1 || n > QuantityConversion.MaximumFactor || d > QuantityConversion.MaximumFactor)
            return null;

        return new AlternateUnitDraft(unit.Code, n, d);
    }

    private void UpdateConversionPreview()
    {
        if (ReadConversion() is not { } conversion)
        {
            conversionPreview.Text = "Choose a packaging unit and enter its base quantity.";
            return;
        }
        string quantity = conversion.Denominator == 1
            ? conversion.Numerator.ToString(CultureInfo.InvariantCulture)
            : conversion.Numerator.ToString(CultureInfo.InvariantCulture) + " / " +
                conversion.Denominator.ToString(CultureInfo.InvariantCulture);
        conversionPreview.Text = "1 " + conversion.UnitCode + " = " + quantity + " " + product.BaseUnitCode;
    }

    private async Task ReloadAsync(long? selectedId = null)
    {
        if (busy) return;
        loaded = false;
        SetBusy(true);
        try
        {
            var result = await workspace.LoadProductUnitsAsync(product.Id);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (result.Succeeded && result.Value is { } data)
            {
                editorData = data;
                product = product with { Revision = data.ProductRevision, SellingPricePaise = data.BasePrice };
                int baseTicks = data.Active.Single(u => u.IsBase).TicksPerUnit;
                unitGrid.ItemsSource = data.Active.Select(u => new UnitDisplay(u, product.BaseUnitCode,
                    baseTicks, product.SellingPricePaise, data.Barcodes.Count(b => b.ProductUnitId == u.Id))).ToArray();
                unitChoice.ItemsSource = data.Available.Where(u => u.Code != product.BaseUnitCode).ToArray();
                unitChoice.SelectedIndex = 0;
                loaded = true;
                unitGrid.SelectedItem = unitGrid.Items.Cast<UnitDisplay>().FirstOrDefault(x => x.Source.Id == selectedId)
                    ?? unitGrid.Items.Cast<UnitDisplay>().FirstOrDefault();
                message.Text = "Select a unit to manage conversion, price or barcode.";
            }
            else
                message.Text = result.Message ?? "Units unavailable.";
        }
        finally { SetBusy(false); }
        if (AccessDenied) Close();
    }

    private async void AddClick(object sender, RoutedEventArgs args) => await ChangeAsync(false, false);
    private async void ReplaceClick(object sender, RoutedEventArgs args) => await ChangeAsync(true, false);
    private async void RetireClick(object sender, RoutedEventArgs args) => await ChangeAsync(true, true);
    private void CloseClick(object sender, RoutedEventArgs args) => Close();

    private async Task ChangeAsync(bool retireSelected, bool retireOnly)
    {
        if (busy || !loaded) return;
        long? retireId = null;
        if (retireSelected)
        {
            if (unitGrid.SelectedItem is not UnitDisplay selected || selected.Source.IsBase)
            {
                message.Text = "Select an alternate unit, not the base unit.";
                return;
            }
            retireId = selected.Source.Id;
        }

        IReadOnlyList<AlternateUnitDraft> additions = Array.Empty<AlternateUnitDraft>();
        if (!retireOnly)
        {
            if (ReadConversion() is not { } conversion)
            {
                message.Text = "Select a unit and enter positive whole numbers for base quantity and divide by.";
                return;
            }
            additions = [conversion];
        }

        if (retireSelected && !ActionFeedback.Confirm(this,
                "Retire the selected unit? Its original identity and conversion will be preserved.",
                "Confirm unit change"))
            return;

        await SaveCatalogueAsync(() => workspace.ChangeProductUnitsAsync(product, additions, retireId),
            "Unit changes saved.");
    }

    private void SelectUnit(object sender, System.Windows.Controls.SelectionChangedEventArgs args)
    {
        if (editorData is null || unitGrid.SelectedItem is not UnitDisplay selected)
            return;
        var unit = selected.Source;
        long? current = unit.IsBase ? product.SellingPricePaise : unit.SellingPriceOverridePaise;
        priceInput.Text = current.HasValue
            ? ProductApplicationService.FormatPrice(current) : "";
        existingCodes.ItemsSource = editorData.Barcodes.Where(c => c.ProductUnitId == unit.Id)
            .Select(c => c.Code).ToArray();
        existingCodes.SelectedIndex = 0;
        barcodeInput.Clear();
        selectedSummary.Text = unit.UnitCode + " (" + unit.Numerator + "/" + unit.Denominator +
            " " + product.BaseUnitCode + ")";
        catalogueActions.IsEnabled = loaded && !busy;
    }

    private async void SavePrice(object sender, RoutedEventArgs args)
    {
        if (busy || !loaded || unitGrid.SelectedItem is not UnitDisplay selected) return;
        var unit = selected.Source;
        var validation = ProductApplicationService.ValidatePrice(priceInput.Text);
        if (!validation.IsValid)
        {
            message.Text = validation.Message!;
            return;
        }
        await SaveCatalogueAsync(() => workspace.ChangeUnitPriceAsync(product, unit.Id, validation.PricePaise));
    }

    private async void AddBarcode(object sender, RoutedEventArgs args)
    {
        if (busy || !loaded || unitGrid.SelectedItem is not UnitDisplay selected) return;
        var unit = selected.Source;
        string code = barcodeInput.Text;
        await SaveCatalogueAsync(() => workspace.ChangeUnitBarcodeAsync(product, unit.Id, code, false));
    }

    private async void RemoveBarcode(object sender, RoutedEventArgs args)
    {
        if (busy || !loaded || unitGrid.SelectedItem is not UnitDisplay selected ||
            existingCodes.SelectedItem is not string code) return;
        var unit = selected.Source;
        if (!ActionFeedback.Confirm(this, "Remove this barcode from the selected staged unit?", "Confirm removal")) return;
        await SaveCatalogueAsync(() => workspace.ChangeUnitBarcodeAsync(product, unit.Id, code, true));
    }

    private async Task SaveCatalogueAsync(Func<Task<ProductOperationResult<long>>> operation,
        string successMessage = "Changes saved.")
    {
        long? selectedId = (unitGrid.SelectedItem as UnitDisplay)?.Source.Id;
        bool saved = false;
        SetBusy(true);
        try
        {
            var result = await operation();
            saved = result.Succeeded;
            Changed |= saved;
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            message.Text = result.Message ?? (saved ? successMessage : "Changes not confirmed.");
            if (result.Error == ProductOperationError.Unavailable)
                loaded = false; // Do not retry a stale or unconfirmed operation.
        }
        finally { SetBusy(false); }
        if (AccessDenied) { Close(); return; }
        if (saved)
        {
            await ReloadAsync(selectedId);
            if (loaded) message.Text = successMessage;
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        editActions.IsEnabled = loaded && !value;
        catalogueActions.IsEnabled = loaded && !value && unitGrid.SelectedItem is UnitDisplay;
        closeButton.IsEnabled = !value;
        unitChoice.IsEnabled = !value;
        numerator.IsEnabled = !value;
        denominator.IsEnabled = !value;
        unitGrid.IsEnabled = !value;
    }
}

// A readable native grid projection; exact factors stay in the source record.
internal sealed record UnitDisplay(StagedProductUnit Source, string BaseCode, int BaseTicks,
    long? BasePrice, int BarcodeCount)
{
    public string UnitCode => Source.UnitCode;
    public string Conversion => "1 " + UnitCode + " = " +
        (Source.Denominator == 1 ? Source.Numerator.ToString(CultureInfo.InvariantCulture)
            : Source.Numerator.ToString(CultureInfo.InvariantCulture) + "/" + Source.Denominator.ToString(CultureInfo.InvariantCulture))
        + " " + BaseCode;
    public string PriceSource => Source.IsBase ? "Base" : Source.SellingPriceOverridePaise.HasValue ? "Manual" : "Automatic";
    public string Price
    {
        get
        {
            try
            {
                long? amount = UnitSellingPrice.CalculateGross(Source, Source.TicksPerUnit, BaseTicks, BasePrice);
                return amount.HasValue ? (amount.Value / 100m).ToString("N2", CultureInfo.InvariantCulture) : "Not set";
            }
            catch (ArgumentException) { return "Out of range"; }
        }
    }
}
