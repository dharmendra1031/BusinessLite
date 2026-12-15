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
        heading.Text = ShopUi.Text("Invoice ", "बिल ") + invoice.Number;
        customer.Text = (string.IsNullOrWhiteSpace(invoice.Customer) ? ShopUi.Text("Walk-in customer", "सामान्य ग्राहक") : invoice.Customer) + " • " + invoice.Date;
        summary.Text = $"Original {Money(invoice.Total)}    |    Net sale {Money(settlement.Total)}    |    Received {Money(settlement.Received)}    |    Outstanding {Money(settlement.Outstanding)}    |    {settlement.PaymentStatus}";
        items.ItemsSource = invoice.Lines.Select(x => new ItemRow(x, Money(x.RatePaise), Money(x.TotalPaise), settlement.ReturnQuantities.Single(q => q.Number == x.Number))).ToArray();
        payments.Text = $"Original billing: {Money(invoice.Cash + invoice.Upi + invoice.ExchangeCreditPaise)}    |    Net payments after billing: {Money(settlement.Received - invoice.Cash - invoice.Upi - invoice.ExchangeCreditPaise)}";
        paymentHistory.ItemsSource = settlement.Entries.Select(x => new PaymentRow(x, Money(x.Amount))).ToArray();
        items.SelectionChanged += (_, _) =>
        {
            returnQuantity.Clear();
            RefreshReturnPreview();
        };
        returnQuantity.TextChanged += (_, _) => RefreshReturnPreview();
        RefreshReturnPreview();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private string Money(long value) => scope.Currency + " " + ProductApplicationService.FormatPrice(value);
    private void RefreshReturnPreview()
    {
        if (returnPanel.Visibility != Visibility.Visible) return;
        bool valid = false;
        if (items.SelectedItem is ItemRow { Returned: false } row)
        {
            try
            {
                long ticks = string.IsNullOrWhiteSpace(returnQuantity.Text) ? row.State.Remaining :
                    QuantityConversion.ParseScaled(returnQuantity.Text, row.State.Scale, QuantityConversion.MaximumQuantityTicks);
                long value = settlement.QuoteReturnPayable(row.State.Quote(ticks).Net);
                long refund = Math.Max(0, value - settlement.Outstanding);
                returnSummary.Text = row.Name + " | " + ShopUi.Text("Return value: ", "वापसी की रकम: ") + Money(value) +
                    ShopUi.Text(" | Refund: ", " | पैसे वापस: ") + Money(refund) +
                    ShopUi.Text(" | Debt reduction: ", " | उधार कम: ") + Money(value - refund);
                valid = true;
            }
            catch (ArgumentException ex) { returnSummary.Text = ex.Message; }
        }
        else returnSummary.Text = ShopUi.Text("Choose an item to see its return amount.", "वापसी की रकम देखने के लिए सामान चुनें।");
        returnLine.IsEnabled = exchangeLine.IsEnabled = valid && !busy;
    }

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
        { returnStatus.Text = ShopUi.Text("Select an item with remaining quantity.", "बचा हुआ सामान चुनें।"); return; }
        OpenExchange(row);
    }

    private void ExchangeAllClick(object sender, RoutedEventArgs e) => OpenExchange(null);

    private void OpenExchange(ItemRow? item)
    {
        if (busy || settlement.Returned || settlement.HasExchange || !scope.Modules.HasFlag(ShopModules.SalesReturn)) return;
        string memo = returnReason.Text.Trim();
        if (memo.Length == 0) { returnStatus.Text = ShopUi.Text("Enter an exchange reason.", "सामान बदलने का कारण भरें।"); return; }
        long? quantity = null;
        long value = settlement.Total;
        string description = ShopUi.Text("All remaining items", "सभी बचे सामान");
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
        { returnStatus.Text = ShopUi.Text("Select an item that has not been returned.", "वापसी योग्य सामान चुनें।"); return; }
        await ReturnAsync(row);
    }

    private async Task ReturnAsync(ItemRow? item)
    {
        if (busy || settlement.Returned || settlement.HasExchange || !scope.Modules.HasFlag(ShopModules.SalesReturn)) return;
        string memo = returnReason.Text.Trim();
        if (memo.Length == 0) { returnStatus.Text = ShopUi.Text("Enter return reason.", "वापसी का कारण भरें।"); return; }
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
        string goods = item is null ? ShopUi.Text("All remaining items", "सभी बचे सामान") :
            item.Name + " (" + QuantityConversion.FormatQuantity((decimal)quantity!.Value / item.State.Scale) + " " + item.Unit + ")";
        if (!ActionFeedback.Confirm(this, goods +
            ShopUi.Text("\nReturn to sellable stock where tracked. Confirm goods are suitable for resale.", "\nस्टॉक रखने वाले सामान को बिक्री योग्य स्टॉक में वापस जोड़ा जाएगा। पुष्टि करें कि सामान दोबारा बेचने योग्य है।") +
            ShopUi.Text("\nReturn value: ", "\nवापसी रकम: ") + Money(value) +
            ShopUi.Text("\nDebt reduction: ", "\nउधार कम: ") + Money(value - refund) +
            ShopUi.Text("\nCash refund: ", "\nनकद वापस: ") + Money(cash) +
            ShopUi.Text("\nUPI refund: ", "\nUPI वापस: ") + Money(upi) +
            ShopUi.Text("\nConfirm actual goods and refund. No bank transfer is initiated.", "\nसामान और वास्तविक पैसे वापस करने की पुष्टि करें। बैंक या UPI अपने आप पैसे नहीं भेजेगा।"),
            ShopUi.Text("Confirm sales return", "सामान वापसी की पुष्टि"))) return;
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
        public string Unit => Source.DisplayUnit;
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
