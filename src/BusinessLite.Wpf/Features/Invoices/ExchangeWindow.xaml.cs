using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class ExchangeWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private readonly long documentId, value;
    private readonly OrderPaymentHistory originalState;
    private readonly int? lineNumber;
    private readonly long? returnTicks, prior;
    private readonly string reason;
    private readonly PosPreviewCart cart = new();
    private readonly string key = Guid.NewGuid().ToString("N");
    private PosPreviewProduct? selected;
    private bool busy;
    internal bool Attempted { get; private set; }
    internal bool AccessDenied { get; private set; }

    internal ExchangeWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope, long documentId,
        OrderPaymentHistory originalState, int? lineNumber, long? returnTicks, long? prior, long value, string description, string reason)
    {
        this.workspace = workspace;
        this.scope = scope;
        this.documentId = documentId;
        this.originalState = originalState;
        this.lineNumber = lineNumber;
        this.returnTicks = returnTicks;
        this.prior = prior;
        this.value = value;
        this.reason = reason;
        InitializeComponent();
        original.Text = "Returning: " + description + " | Original value: " + Money(value);
        cash.TextChanged += (_, _) => confirmed.IsChecked = false;
        upi.TextChanged += (_, _) => confirmed.IsChecked = false;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Loaded += async (_, _) => await SearchAsync(false);
        RefreshCart();
    }

    private string Money(long amount) => scope.Currency + " " + ProductApplicationService.FormatPrice(amount);
    private ExchangeSettlement Quote => ExchangeSettlement.Calculate(originalState.Total, originalState.Received, value, cart.TotalPaise);
    private bool Ready => !busy && !Attempted && !AccessDenied;

    private void SetBusy(bool value)
    {
        busy = value;
        searchPanel.IsEnabled = productPanel.IsEnabled = paymentPanel.IsEnabled =
            basket.IsEnabled = remove.IsEnabled = confirmed.IsEnabled = Ready;
        save.IsEnabled = Ready && cart.Lines.Count > 0;
        if (!busy && AccessDenied) Close();
    }

    private bool Accept<T>(ProductOperationResult<T> result)
    {
        if (result.Succeeded) return true;
        AccessDenied = result.Error == ProductOperationError.AccessDenied;
        status.Text = result.Message ?? "Operation unavailable.";
        return false;
    }

    private async void SearchClick(object sender, RoutedEventArgs e) => await SearchAsync(false);
    private async void ScanClick(object sender, RoutedEventArgs e) => await SearchAsync(true);
    private async void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SearchAsync(false);
    }

    private async Task SearchAsync(bool scan)
    {
        if (!Ready) return;
        SetBusy(true);
        try
        {
            if (scan)
            {
                var result = await workspace.ScanExchangeProductAsync(scope, search.Text);
                if (!Accept(result)) return;
                if (result.Value is not { } match) { status.Text = "No matching barcode."; return; }
                cart.Add(match, match.Unit.TicksPerUnit);
                RefreshCart();
                search.Clear();
            }
            else
            {
                selected = null;
                units.ItemsSource = null;
                var result = await workspace.SearchExchangeProductsAsync(scope, search.Text);
                if (!Accept(result)) return;
                products.ItemsSource = result.Value;
                status.Text = result.Value.Count + " matching products. Select a replacement.";
            }
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    private async void ProductSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!Ready || products.SelectedItem is not StagedProduct row) return;
        SetBusy(true);
        selected = null;
        units.ItemsSource = null;
        try
        {
            var result = await workspace.ReadExchangeProductAsync(scope, row.Id);
            if (!Accept(result) || result.Value is not { } product) return;
            selected = product;
            var baseUnit = product.Units.Single(x => x.IsBase);
            units.ItemsSource = product.Units.Select(u => new PackingChoice(u, baseUnit.UnitCode)).ToArray();
            units.SelectedItem = units.Items.Cast<PackingChoice>().Single(x => x.Source.IsBase);
            quantity.Text = "1";
        }
        finally { SetBusy(false); }
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || selected is null || units.SelectedItem is not PackingChoice { Source: var unit }) return;
        try
        {
            cart.Add(selected.Select(unit.Id), QuantityConversion.ParseScaled(quantity.Text, unit.TicksPerUnit, QuantityConversion.MaximumQuantityTicks));
            RefreshCart();
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || basket.SelectedIndex < 0) return;
        cart.RemoveAt(basket.SelectedIndex);
        RefreshCart();
    }

    private void CashClick(object sender, RoutedEventArgs e) { if (Ready) SetPayment(false); }
    private void UpiClick(object sender, RoutedEventArgs e) { if (Ready) SetPayment(true); }
    private void SetPayment(bool useUpi)
    {
        cash.Text = ProductApplicationService.FormatPrice(useUpi ? 0L : Quote.AmountToCollect);
        upi.Text = ProductApplicationService.FormatPrice(useUpi ? Quote.AmountToCollect : 0L);
        confirmed.IsChecked = false;
    }

    private void RefreshCart()
    {
        basket.ItemsSource = cart.Lines.Select(x => new CartRow(x)).ToArray();
        var quote = Quote;
        long refundCash = Math.Min(quote.AmountToRefund, originalState.Entries.Where(x => x.Method == "Cash").Sum(x => x.Amount));
        quoteText.Text = ShopUi.Text("Replacement: ", "नया सामान: ") + Money(quote.ReplacementTotal) + ShopUi.Text(" | Old debt adjustment: ", " | पुराना उधार कम: ") + Money(quote.OriginalDebtAdjustment) +
            ShopUi.Text("\nCredit applied: ", "\nपुरानी रकम लगी: ") + Money(quote.CreditToReplacement) + ShopUi.Text(" | Collect: ", " | पैसे लेने हैं: ") + Money(quote.AmountToCollect) +
            ShopUi.Text("\nRefund: ", "\nपैसे वापस: ") + Money(quote.AmountToRefund) + ShopUi.Text(" (Cash ", " (नकद ") + Money(refundCash) + ", UPI " + Money(quote.AmountToRefund - refundCash) + ")";
        SetPayment(false);
        save.IsEnabled = Ready && cart.Lines.Count > 0;
        status.Text = ShopUi.Text("Add replacements. UPI is recorded only after actual transfer.", "नया सामान जोड़ें। UPI का रिकॉर्ड असली लेनदेन के बाद ही करें।");
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || cart.Lines.Count == 0) return;
        long receivedCash, receivedUpi;
        try
        {
            receivedCash = QuantityConversion.ParseScaled(cash.Text, 100, QuantityConversion.MaximumLinePaise);
            receivedUpi = QuantityConversion.ParseScaled(upi.Text, 100, QuantityConversion.MaximumLinePaise);
            if (checked(receivedCash + receivedUpi) != Quote.AmountToCollect || confirmed.IsChecked != true)
                throw new ArgumentException(ShopUi.Text("Confirm the actual goods and exact payment difference.", "सामान और सही रकम की पुष्टि करें।"));
        }
        catch (ArgumentException ex) { status.Text = ex.Message; return; }
        Attempted = true;
        SetBusy(true);
        try
        {
            var result = await workspace.PostExchangeAsync(scope, key, documentId, lineNumber, returnTicks, prior,
                originalState.Total, originalState.Received, cart.Lines.ToArray(), cart.TotalPaise, receivedCash, receivedUpi, receivedUpi > 0, reason);
            if (!Accept(result) || result.Value is not { } receipt)
            {
                status.Text += " Resolve pending checkout from POS before retrying.";
                return;
            }
            status.Text = "Exchange saved. Replacement invoice " + receipt.Replacement.Series + "-" + receipt.Replacement.Number +
                ". Review pending checkout in POS to acknowledge and print it.";
        }
        finally { SetBusy(false); }
    }

    private sealed record PackingChoice(StagedProductUnit Source, string BaseCode)
    {
        public string Label => Source.Label(BaseCode);
    }

    private sealed record CartRow(PosPreviewLine Source)
    {
        public string Name => Source.Match.ProductName;
        public string Unit => Source.Match.UnitLabel;
        public string Quantity => QuantityConversion.FormatQuantity((decimal)Source.QuantityTicks / Source.Match.Unit.TicksPerUnit);
        public string Amount => ProductApplicationService.FormatPrice(Source.GrossPaise);
    }
}
