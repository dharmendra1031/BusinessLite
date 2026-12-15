using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class OrderDetailsWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private readonly long documentId;
    private readonly OrderPaymentHistory settlement;
    private bool busy;
    internal bool AccessDenied { get; private set; }

    internal OrderDetailsWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope, long documentId,
        InvoiceSnapshot invoice, OrderPaymentHistory settlement)
    {
        this.workspace = workspace;
        this.scope = scope;
        this.documentId = documentId;
        this.settlement = settlement;
        InitializeComponent();
        correctionPanel.Visibility = settlement.ReturnQuantities.All(x => x.Returned == 0) && scope.Modules.HasFlag(ShopModules.CustomerCredit) ? Visibility.Visible : Visibility.Collapsed;
        returnPanel.Visibility = !settlement.Returned && !settlement.HasExchange && scope.Modules.HasFlag(ShopModules.SalesReturn) ? Visibility.Visible : Visibility.Collapsed;
        returnSummary.Text = "Select an item and enter return quantity in its original unit, or return all remaining items.";
        heading.Text = "Invoice " + invoice.Number;
        customer.Text = (string.IsNullOrWhiteSpace(invoice.Customer) ? "Walk-in customer" : invoice.Customer) + " • " + invoice.Date;
        summary.Text = $"Original {Money(invoice.Total)}    |    Net sale {Money(settlement.Total)}    |    Received {Money(settlement.Received)}    |    Outstanding {Money(settlement.Outstanding)}    |    {settlement.PaymentStatus}";
        items.ItemsSource = invoice.Lines.Select(x => new ItemRow(x, Money(x.RatePaise), Money(x.TotalPaise), settlement.ReturnQuantities.Single(q => q.Number == x.Number))).ToArray();
        payments.Text = $"Original billing: {Money(invoice.Cash + invoice.Upi + invoice.ExchangeCreditPaise)}    |    Net payments after billing: {Money(settlement.Received - invoice.Cash - invoice.Upi - invoice.ExchangeCreditPaise)}";
        paymentHistory.ItemsSource = settlement.Entries.Select(x => new PaymentRow(x, Money(x.Amount))).ToArray();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private string Money(long value) => scope.Currency + " " + ProductApplicationService.FormatPrice(value);
    private void PaymentSelected(object sender, SelectionChangedEventArgs e)
    {
        if (reverse is not null) reverse.IsEnabled = !busy && settlement.ReturnedLines.Count == 0 &&
            paymentHistory.SelectedItem is PaymentRow { Source: { Purpose: "Collection", Reversed: false } };
    }

    private async void ReverseClick(object sender, RoutedEventArgs e)
    {
        if (busy || settlement.ReturnQuantities.Any(x => x.Returned != 0) || paymentHistory.SelectedItem is not PaymentRow { Source: { Purpose: "Collection", Reversed: false } } row) return;
        string memo = reason.Text.Trim();
        if (memo.Length == 0) { correctionStatus.Text = "Enter the reason for this correction."; return; }
        if (!ActionFeedback.Confirm(this, "Reverse " + Money(row.Source.Amount) + " (" + row.Source.Method +
            ")? Confirm the amount is no longer retained. This records a correction only; it does not initiate a bank or UPI transfer.",
            "Confirm collection reversal")) return;
        busy = true;
        reverse.IsEnabled = reason.IsEnabled = paymentHistory.IsEnabled = false;
        bool done = false;
        try
        {
            var result = await workspace.ReverseOrderCollectionAsync(scope, documentId, row.Source.Id, settlement.Outstanding, memo);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            done = result.Succeeded && result.Value > 0;
            if (!done) correctionStatus.Text = (result.Message ?? "Correction not confirmed.") + " Close and reopen history before retrying.";
        }
        finally { busy = false; }
        if (done) DialogResult = true;
        else if (AccessDenied) Close();
    }

    private void ExchangeLineClick(object sender, RoutedEventArgs e)
    {
        if (items.SelectedItem is not ItemRow { Returned: false } row)
        { returnStatus.Text = "Select an item with remaining quantity."; return; }
        OpenExchange(row);
    }

    private void ExchangeAllClick(object sender, RoutedEventArgs e) => OpenExchange(null);

    private void OpenExchange(ItemRow? item)
    {
        if (busy || settlement.Returned || settlement.HasExchange || !scope.Modules.HasFlag(ShopModules.SalesReturn)) return;
        string memo = returnReason.Text.Trim();
        if (memo.Length == 0) { returnStatus.Text = "Enter an exchange reason."; return; }
        long? quantity = null;
        long value = settlement.Total;
        string description = "All remaining items";
        if (item is not null)
        {
            try
            {
                quantity = string.IsNullOrWhiteSpace(returnQuantity.Text) ? item.State.Remaining :
                    QuantityConversion.ParseScaled(returnQuantity.Text, item.State.Scale, QuantityConversion.MaximumQuantityTicks);
                value = settlement.QuoteReturnPayable(item.State.Quote(quantity.Value).Net);
                description = item.Name + " / " + QuantityConversion.FormatQuantity((decimal)quantity.Value / item.State.Scale) + " " + item.Unit;
            }
            catch (ArgumentException ex) { returnStatus.Text = ex.Message; return; }
        }
        var dialog = new ExchangeWindow(workspace, scope, documentId, settlement, item?.Source.Number,
            quantity, item?.State.Returned, value, description, memo)
        { Owner = this };
        dialog.ShowDialog();
        AccessDenied = dialog.AccessDenied;
        if (AccessDenied) Close();
        else if (dialog.Attempted) DialogResult = true;
    }

    private async void ReturnClick(object sender, RoutedEventArgs e) => await ReturnAsync(null);

    private async void ReturnLineClick(object sender, RoutedEventArgs e)
    {
        if (items.SelectedItem is not ItemRow { Returned: false } row)
        { returnStatus.Text = "Select an item that has not been returned."; return; }
        await ReturnAsync(row);
    }

    private async Task ReturnAsync(ItemRow? item)
    {
        if (busy || settlement.Returned || settlement.HasExchange || !scope.Modules.HasFlag(ShopModules.SalesReturn)) return;
        string memo = returnReason.Text.Trim();
        if (memo.Length == 0) { returnStatus.Text = "Enter return reason."; return; }
        long? quantity = null;
        long value = settlement.Total;
        if (item is not null)
        {
            try
            {
                quantity = string.IsNullOrWhiteSpace(returnQuantity.Text) ? item.State.Remaining :
                    QuantityConversion.ParseScaled(returnQuantity.Text, item.State.Scale, QuantityConversion.MaximumQuantityTicks);
                value = settlement.QuoteReturnPayable(item.State.Quote(quantity.Value).Net);
            }
            catch (ArgumentException ex) { returnStatus.Text = ex.Message; return; }
        }
        long refund = Math.Max(0, value - settlement.Outstanding);
        long cash = Math.Min(refund, settlement.Entries.Where(x => x.Method == "Cash").Sum(x => x.Amount));
        long upi = refund - cash;
        if (!ActionFeedback.Confirm(this, (item is null ? "Return all remaining items" : "Return " + item.Name + " (" + QuantityConversion.FormatQuantity((decimal)quantity!.Value / item.State.Scale) + " " + item.Unit + ")") +
            " to sellable stock where tracked? Return value " + Money(value) + ", debt adjustment " + Money(value - refund) +
            ", cash refund " + Money(cash) + ", UPI refund " + Money(upi) + ". Confirm actual goods and refund; no bank transfer is initiated.",
            "Confirm sales return")) return;
        busy = true;
        returnPanel.IsEnabled = correctionPanel.IsEnabled = items.IsEnabled = false;
        bool done = false;
        try
        {
            var result = await workspace.ReturnFullSaleAsync(scope, documentId, cash, upi, memo,
                item?.Source.Number, settlement.Total, settlement.Received, quantity, item?.State.Returned);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            done = result.Succeeded && result.Value > 0;
            if (!done) returnStatus.Text = (result.Message ?? "Return not confirmed.") + " Reopen order before retrying.";
        }
        finally { busy = false; }
        if (done) DialogResult = true;
        else if (AccessDenied) Close();
    }

    private sealed record ItemRow(InvoiceLine Source, string Rate, string Amount, ReturnQuantityState State)
    {
        public string Name => Source.Name;
        public decimal Quantity => Source.Quantity;
        public string Unit => Source.Unit;
        public bool Returned => State.Remaining == 0;
        public string Remaining => QuantityConversion.FormatQuantity((decimal)State.Remaining / State.Scale);
    }

    private sealed record PaymentRow(OrderPaymentEntry Source, string Amount)
    {
        public long Id => Source.Id;
        public string Method => Source.Method;
        public string Type => Source.Purpose switch
        {
            "Sale" => "Billing",
            "SaleRefund" => "Correction",
            "ReturnRefund" => "Return refund",
            "ExchangeCredit" => "Exchange credit",
            _ => Source.Reversed ? "Collection (reversed)" : "Collection"
        };
        public string Date => DateTimeOffset.TryParse(Source.CreatedUtc, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at.UtcDateTime.ToString("dd-MM-yyyy HH:mm:ss", CultureInfo.InvariantCulture) : Source.CreatedUtc;
    }
}
