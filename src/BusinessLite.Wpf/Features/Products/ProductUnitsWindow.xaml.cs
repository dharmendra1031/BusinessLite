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
        heading.Text = product.Name + ShopUi.Text(" • Base: ", " • मूल इकाई: ") + product.BaseUnitCode;
        Title = ShopUi.Text("Units, barcodes and prices", "बोरी, पैकेट और भाव");
        baseHint.Text = ShopUi.Text("Base unit is fixed. Replacement preserves the original unit identity.", "मूल इकाई तय है। पैक बदलने से पुराने बिल नहीं बदलेंगे।");
        packHint.Text = ShopUi.Text("Add packaging • Example: 1 BAG = 50 KG", "बोरी / पैकेट जोड़ें • जैसे 1 बोरी = 50 किलो");
        quantityLabel.Text = ShopUi.Text("Quantity in " + product.BaseUnitCode, "एक पैक में कितने " + product.BaseUnitCode + "?");
        fractionOptions.Header = ShopUi.Text("Advanced: exact fraction", "अतिरिक्त: सटीक भिन्न");
        divideLabel.Text = ShopUi.Text("Divide by (1 normally)", "किस संख्या से भाग दें (सामान्यतः 1)");
        unitPriceLabel.Text = ShopUi.Text("Selling price (blank = automatic / unset for base)", "बिक्री भाव (खाली = अपने आप / मूल भाव तय नहीं)");
        unitBarcodeLabel.Text = ShopUi.Text("Barcodes for selected unit", "चुने हुए पैक के बारकोड");
        addUnitButton.Content = ShopUi.Text("Add unit", "पैक जोड़ें");
        replaceUnitButton.Content = ShopUi.Text("Replace selected", "चुना पैक बदलें");
        retireUnitButton.Content = ShopUi.Text("Retire selected", "चुना पैक बंद करें");
        saveUnitPriceButton.Content = ShopUi.Text("Save price", "भाव सेव करें");
        removeUnitBarcodeButton.Content = ShopUi.Text("Remove barcode", "बारकोड हटाएं");
        addUnitBarcodeButton.Content = ShopUi.Text("Add barcode", "बारकोड जोड़ें");
        closeButton.Content = ShopUi.Text("Close", "बंद करें");
        unitGrid.Columns[0].Header = ShopUi.Text("Unit", "इकाई");
        unitGrid.Columns[1].Header = ShopUi.Text("Conversion", "एक पैक में");
        unitGrid.Columns[2].Header = ShopUi.Text("Selling price / unit", "बिक्री भाव");
        unitGrid.Columns[3].Header = ShopUi.Text("Price source", "भाव का प्रकार");
        unitGrid.Columns[4].Header = ShopUi.Text("Barcodes", "बारकोड");
        fractionOptions.Collapsed += (_, _) => denominator.Text = "1";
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
            !decimal.TryParse(numerator.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal quantity) ||
            !long.TryParse(denominator.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long d) ||
            quantity <= 0 || d < 1 || quantity > QuantityConversion.MaximumFactor || d > QuantityConversion.MaximumFactor)
            return null;

        // Convert decimal packaging quantities exactly; never round stock factors.
        while (decimal.Truncate(quantity) != quantity)
        {
            if (d > QuantityConversion.MaximumFactor / 10 || quantity > QuantityConversion.MaximumFactor / 10m)
                return null;
            quantity *= 10;
            d *= 10;
        }
        return new AlternateUnitDraft(unit.Code, (long)quantity, d);
    }

    private void UpdateConversionPreview()
    {
        if (ReadConversion() is not { } conversion)
        {
            conversionPreview.Text = ShopUi.Text("Choose a packaging unit and enter its base quantity.", "पैक चुनें और उसमें मौजूद मात्रा भरें।");
            return;
        }
        string quantity = UnitDisplay.FormatQuantity(conversion.Numerator, conversion.Denominator);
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
                message.Text = ShopUi.Text("Choose a unit and enter a valid positive quantity.", "पैक चुनें और सही मात्रा भरें, जैसे 50 या 0.001।");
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
        selectedSummary.Text = selected.Conversion;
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
        FormatQuantity(Source.Numerator, Source.Denominator) + " " + BaseCode;

    internal static string FormatQuantity(long numerator, long denominator)
    {
        if (denominator > 0)
        {
            decimal value = (decimal)numerator / denominator;
            if (value * denominator == numerator && decimal.Round(value, 10) == value)
                return value.ToString("0.##########", CultureInfo.InvariantCulture);
        }
        return numerator.ToString(CultureInfo.InvariantCulture) + "/" + denominator.ToString(CultureInfo.InvariantCulture);
    }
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
