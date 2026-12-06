using BusinessLite.Core.Parties;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class PosPreviewWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private readonly PosPreviewCart cart = new();
    private PosPreviewProduct? selected;
    private bool busy;
    private bool binding;
    private InvoiceHistoryWindow.PrintChoice? printChoice;
    private bool Operational => scope.InstallationSetupComplete && scope.BusinessSetupComplete;
    internal bool AccessDenied { get; private set; }

    internal PosPreviewWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        identity.Text = scope.BusinessName + "  /  " + scope.LocationName + "  •  " + scope.Currency;
        customerPanel.Visibility = scope.Modules.HasFlag(ShopModules.Customer) ? Visibility.Visible : Visibility.Collapsed;
        creditPanel.Visibility = scope.Modules.HasFlag(ShopModules.CustomerCredit) ? Visibility.Visible : Visibility.Collapsed;
        if (Operational)
        {
            Title = "BusinessLite — POS billing";
            billingMode.Text = "Licensed checkout • Invoice saved atomically";
            paymentButton.Content = "Save invoice (F8)";
            invoiceHistory.Visibility = autoPrint.Visibility = Visibility.Visible;
        }
        Loaded += async (_, _) =>
        {
            RefreshCart();
            if (Operational) await ResolveOnOpenAsync();
            if (!AccessDenied) await SearchAsync();
            search.Focus();
        };
        cash.TextChanged += (_, _) => { creditConfirmed.IsChecked = false; settlement.Text = ""; };
        customerChoice.SelectionChanged += (_, _) => { creditConfirmed.IsChecked = false; settlement.Text = ""; };
        creditDue.SelectedDateChanged += (_, _) => { creditConfirmed.IsChecked = false; settlement.Text = ""; };
        creditConfirmed.Checked += (_, _) => settlement.Text = "";
        creditConfirmed.Unchecked += (_, _) => settlement.Text = "";
        upi.TextChanged += (_, _) => { upiConfirmed.IsChecked = false; creditConfirmed.IsChecked = false; settlement.Text = ""; };
        tender.TextChanged += (_, _) => settlement.Text = "";
        upiConfirmed.Checked += (_, _) => settlement.Text = "";
        upiConfirmed.Unchecked += (_, _) => settlement.Text = "";
        Closing += (_, e) =>
        {
            if (busy) { e.Cancel = true; return; }
            if (!AccessDenied && cart.Lines.Count > 0 && MessageBox.Show(this,
                "Discard the current cart? A pending checkout, if any, remains recoverable.", "Exit billing", MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes) e.Cancel = true;
        };
    }

    private bool Ready => !busy && !AccessDenied && workspace.HasProductScope &&
        workspace.SelectedBusiness == scope;

    private bool Accepted<T>(ProductOperationResult<T> result)
    {
        if (result.Succeeded) return true;
        AccessDenied = result.Error == ProductOperationError.AccessDenied;
        status.Text = result.Message ?? "Operation unavailable.";
        return false;
    }

    private async Task SearchAsync()
    {
        if (!Ready) return;
        busy = true;
        try
        {
            var result = await workspace.SearchProductsAsync(search.Text);
            if (!Accepted(result)) return;
            binding = true;
            selected = null;
            units.ItemsSource = null;
            selection.Text = "Select a product";
            products.ItemsSource = result.Value.Select(p => new PosProductDisplay(p)).ToArray();
            status.Text = result.Value.Count + " matching products (maximum 100).";
        }
        finally { binding = false; busy = false; if (AccessDenied) Close(); }
    }

    private async void ProductSelected(object sender, SelectionChangedEventArgs e)
    {
        if (binding || !Ready || products.SelectedItem is not PosProductDisplay row) return;
        busy = true;
        selected = null;
        units.ItemsSource = null;
        try
        {
            var result = await workspace.ReadPosPreviewProductAsync(row.Source.Id);
            if (!Accepted(result) || result.Value is not { } data) return;
            selected = data;
            selection.Text = data.Name;
            units.ItemsSource = data.Units.Select(u => new PosUnitDisplay(u, data.Units.Single(b => b.IsBase).UnitCode)).ToArray();
            units.SelectedIndex = 0;
        }
        finally { busy = false; if (AccessDenied) Close(); }
    }

    private async Task ScanAsync()
    {
        if (!Ready) return;
        busy = true;
        try
        {
            var result = await workspace.ScanPosPreviewAsync(search.Text);
            if (!Accepted(result)) return;
            if (result.Value is not { } match)
            {
                status.Text = "No exact barcode. Use Search for name or SKU.";
                return;
            }
            cart.Add(match, match.Unit.TicksPerUnit);
            RefreshCart();
            search.Clear();
            search.Focus();
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
        finally { busy = false; if (AccessDenied) Close(); }
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || selected is null || units.SelectedItem is not PosUnitDisplay unit) return;
        try
        {
            long ticks = ParseScaled(quantity.Text, unit.Source.TicksPerUnit, QuantityConversion.MaximumQuantityTicks);
            cart.Add(selected.Select(unit.Source.Id), ticks);
            RefreshCart();
            search.Focus();
            search.SelectAll();
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
    }

    private static long ParseScaled(string text, int scale, long max)
    {
        if (!decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) ||
            value < 0 || value > (decimal)max / scale)
            throw new ArgumentException("Enter a valid non-negative number.");
        decimal scaled = value * scale;
        if (scaled != decimal.Truncate(scaled)) throw new ArgumentException("Quantity or amount exceeds supported precision.");
        return (long)scaled;
    }

    private void RefreshCart()
    {
        basket.ItemsSource = cart.Lines.Select(l => new PosLineDisplay(l)).ToArray();
        total.Text = scope.Currency + " " + Money(cart.TotalPaise);
        cash.Text = Money(cart.TotalPaise);
        tender.Text = cash.Text;
        upi.Text = "0.00";
        upiConfirmed.IsChecked = false;
        settlement.Text = "";
        status.Text = (Operational ? "Billing • " : "Preview only • ") + cart.Lines.Count + " cart lines.";
    }

    private static string Money(long amount) => (amount / 100m).ToString("0.00", CultureInfo.InvariantCulture);
    private void FullCash(object sender, RoutedEventArgs e) { if (Ready) { cash.Text = Money(cart.TotalPaise); tender.Text = cash.Text; upi.Text = "0.00"; settlement.Text = ""; } }
    private void FullUpi(object sender, RoutedEventArgs e) { if (Ready) { upi.Text = Money(cart.TotalPaise); cash.Text = tender.Text = "0.00"; settlement.Text = ""; } }

    private async void CustomerSearchClick(object sender, RoutedEventArgs e)
    {
        if (!Ready) return;
        string term = customerSearch.Text.Trim();
        if (term.Length < 2) { status.Text = "Enter at least two characters of customer name or phone."; return; }
        busy = true;
        customerPanel.IsEnabled = false;
        try
        {
            customerChoice.ItemsSource = null;
            var result = await workspace.SearchCheckoutCustomersAsync(scope, term);
            if (!Accepted(result)) return;
            customerChoice.ItemsSource = result.Value.Take(50).Select(p => new CustomerDisplay(p)).ToArray();
            status.Text = result.Value.Count == 0 ? "No active matching customer." :
                result.Value.Count > 50 ? "More than 50 matches. Refine the search." : "Select a customer, or clear selection for a walk-in sale.";
        }
        finally { customerPanel.IsEnabled = true; busy = false; if (AccessDenied) Close(); }
    }

    private void FullCredit(object sender, RoutedEventArgs e)
    {
        if (!Ready || !scope.Modules.HasFlag(ShopModules.CustomerCredit)) return;
        cash.Text = upi.Text = tender.Text = "0.00";
        creditConfirmed.IsChecked = true;
    }

    private void CustomerClearClick(object sender, RoutedEventArgs e) { if (Ready) ResetCustomer(); }

    private void ResetCustomer()
    {
        customerSearch.Clear();
        customerChoice.ItemsSource = null;
        creditDue.SelectedDate = null;
        creditConfirmed.IsChecked = false;
    }

    private async Task ShowPaymentAsync()
    {
        if (!Ready) return;
        busy = true;
        cash.IsEnabled = upi.IsEnabled = tender.IsEnabled = upiConfirmed.IsEnabled = customerPanel.IsEnabled = autoPrint.IsEnabled = false;
        try
        {
            if (Operational)
            {
                var pending = await workspace.ResolveSaleAsync(scope);
                if (!Accepted(pending)) return;
                if (pending.Value is { } prior)
                {
                    await ConfirmOutcomeAsync(prior);
                    return;
                }
            }
            long max = QuantityConversion.MaximumLinePaise;
            long cashAmount = ParseScaled(cash.Text, 100, max);
            long upiAmount = ParseScaled(upi.Text, 100, max);
            long received = ParseScaled(tender.Text, 100, max);
            bool confirmed = upiConfirmed.IsChecked == true;
            var customer = (customerChoice.SelectedItem as CustomerDisplay)?.Source;
            DateOnly? due = null;
            if (cashAmount + upiAmount < cart.TotalPaise)
            {
                if (!scope.Modules.HasFlag(ShopModules.CustomerCredit) || creditConfirmed.IsChecked != true ||
                    customer is null || creditDue.SelectedDate is not DateTime selectedDate)
                    throw new ArgumentException("Select a customer, due date and confirm remaining Udhar.");
                due = DateOnly.FromDateTime(selectedDate);
            }
            var result = await workspace.ValidatePosPreviewCheckoutAsync(cart.Lines, cart.TotalPaise,
                cashAmount, upiAmount, received, confirmed, customer?.Id, due);
            if (!Accepted(result) || result.Value is not { } quote)
            {
                settlement.Text = result.Message ?? "Checkout could not be verified.";
                return;
            }
            if (!Operational)
            {
                settlement.Text = "Verified preview • Change " + scope.Currency + " " + Money(quote.ChangePaise) +
                    " • Udhar " + Money(quote.OutstandingPaise) + " • Not posted";
                return;
            }
            if (MessageBox.Show(this, "Save invoice for " + scope.Currency + " " + Money(cart.TotalPaise) +
                "? Change: " + Money(quote.ChangePaise) + "\nUdhar: " + Money(quote.OutstandingPaise) +
                (due.HasValue ? "\nCustomer: " + customer!.Name + "\nDue: " + due.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : ""),
                "Confirm payment", MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var posted = await workspace.PostSaleAsync(scope, cart.Lines, cart.TotalPaise, cashAmount,
                upiAmount, received, confirmed, customer?.Id, due);
            if (Accepted(posted) && posted.Value is { } outcome)
                await ConfirmOutcomeAsync(outcome, freshSale: true);
            else settlement.Text = posted.Message ?? "Checkout not confirmed. Press F8 to resolve.";
        }
        catch (ArgumentException ex) { settlement.Text = ex.Message; }
        finally
        {
            cash.IsEnabled = upi.IsEnabled = tender.IsEnabled = upiConfirmed.IsEnabled = customerPanel.IsEnabled = true;
            autoPrint.IsEnabled = printChoice is not null;
            busy = false;
            if (AccessDenied) Close();
        }
    }

    private async Task ResolveOnOpenAsync()
    {
        if (!Ready) return;
        busy = true;
        try
        {
            var result = await workspace.ResolveSaleAsync(scope);
            if (Accepted(result) && result.Value is { } pending)
                await ConfirmOutcomeAsync(pending);
        }
        finally { busy = false; if (AccessDenied) Close(); }
    }

    private async Task ConfirmOutcomeAsync(PendingSale pending, bool freshSale = false)
    {
        string text = pending.Receipt is { } receipt
            ? $"Invoice {receipt.Series}-{receipt.Number} saved: {scope.Currency} {Money(receipt.TotalPaise)}."
            : "No invoice was committed for the pending request. Review the cart before starting another sale.";
        // A recovered request may already have printed before a crash. Never auto-print it.
        bool printNow = freshSale && pending.Receipt is not null && autoPrint.IsChecked == true && printChoice is not null;
        if (!printNow)
            MessageBox.Show(this, text, "Checkout result", MessageBoxButton.OK, MessageBoxImage.Information);
        var acknowledged = await workspace.AcknowledgeSaleAsync(scope, pending);
        if (Accepted(acknowledged))
        {
            if (pending.Receipt is not null) { cart.Clear(); ResetCustomer(); RefreshCart(); }
            settlement.Text = text;
            if (printNow && pending.Receipt is { } committed && printChoice is { } choice)
                await PrintCommittedAsync(committed.Id, choice, text);
        }
    }

    private async Task PrintCommittedAsync(long id, InvoiceHistoryWindow.PrintChoice choice, string savedMessage)
    {
        // Invoice already committed and pending request acknowledged. A failed print
        // cannot post, reverse or retry the sale. No automatic retry of print jobs.
        try
        {
            var printerResult = await workspace.ReadPrinterAsync(scope);
            AccessDenied = printerResult.Error == ProductOperationError.AccessDenied;
            if (!printerResult.Succeeded || !string.Equals(printerResult.Value, choice.Printer, StringComparison.Ordinal))
                throw new InvalidOperationException("Configured printer changed or is unavailable.");
            var result = await workspace.ReadPostedInvoiceAsync(scope, id);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } invoice)
                throw new InvalidOperationException("Posted receipt unavailable.");
            await Task.Run(() => InvoicePrinter.Print(invoice, choice.Layout, choice.Printer, choice.Paper));
            settlement.Text = savedMessage + " Print job submitted to Windows.";
        }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            autoPrint.IsChecked = false;
            printChoice = null;
            autoPrint.Content = "Auto-print off (configure in Invoice history)";
            settlement.Text = savedMessage + " Printing failed or is uncertain. Check printer; reprint from history.";
            MessageBox.Show(this, settlement.Text, "Invoice saved — print not confirmed",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void InvoiceHistoryClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || !Operational) return;
        var window = new InvoiceHistoryWindow(workspace, scope) { Owner = this };
        window.ShowDialog();
        if (window.AccessDenied) { AccessDenied = true; Close(); return; }
        if (window.AutoPrintChoice is { } choice)
        {
            printChoice = choice;
            autoPrint.Content = "Auto-print: " + choice.Printer + " • " + choice.Layout;
            autoPrint.IsEnabled = true;
            autoPrint.IsChecked = true;
        }
    }

    private async void PaymentClick(object sender, RoutedEventArgs e) => await ShowPaymentAsync();
    private async void SearchClick(object sender, RoutedEventArgs e) => await SearchAsync();
    private async void ScanClick(object sender, RoutedEventArgs e) => await ScanAsync();
    private async void SearchKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; await ScanAsync(); } }
    private void RemoveClick(object sender, RoutedEventArgs e) { if (Ready && basket.SelectedIndex >= 0) { cart.RemoveAt(basket.SelectedIndex); RefreshCart(); } }
    private void ClearClick(object sender, RoutedEventArgs e)
    {
        if (Ready && cart.Lines.Count > 0 && MessageBox.Show(this, "Clear unposted cart?", "Clear cart",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) { cart.Clear(); ResetCustomer(); RefreshCart(); }
    }
    private void ExitClick(object sender, RoutedEventArgs e) => Close();
    private async void KeyboardShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2) { search.Focus(); search.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.F8) { e.Handled = true; await ShowPaymentAsync(); }
        else if (e.Key == Key.Escape && !busy) { Close(); e.Handled = true; }
    }

    private sealed record CustomerDisplay(PartyContact Source)
    {
        public string Label => Source.Name + " • " + (Source.Phone ?? "No phone") + " • #" + Source.Id;
    }

    private sealed record PosProductDisplay(StagedProduct Source)
    {
        public string Name => Source.Name;
        public string BaseUnitCode => Source.BaseUnitCode;
        public string Price => ProductApplicationService.FormatPrice(Source.SellingPricePaise);
    }
    private sealed record PosUnitDisplay(StagedProductUnit Source, string BaseCode)
    {
        public string Label => Source.UnitCode + " (" + Source.Numerator + "/" + Source.Denominator + " " + BaseCode + ")";
    }
    private sealed record PosLineDisplay(PosPreviewLine Source)
    {
        public string Name => Source.Match.ProductName;
        public string Unit => Source.Match.Unit.UnitCode + " " + Source.Match.Unit.Numerator + "/" + Source.Match.Unit.Denominator;
        public string Quantity => ((decimal)Source.QuantityTicks / Source.Match.Unit.TicksPerUnit).ToString("0.######", CultureInfo.InvariantCulture);
        public string Amount => Money(Source.GrossPaise);
    }
}
