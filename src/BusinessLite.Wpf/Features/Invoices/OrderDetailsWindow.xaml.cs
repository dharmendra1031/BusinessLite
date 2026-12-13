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
        correctionPanel.Visibility = scope.Modules.HasFlag(ShopModules.CustomerCredit) ? Visibility.Visible : Visibility.Collapsed;
        heading.Text = "Invoice " + invoice.Number;
        customer.Text = (string.IsNullOrWhiteSpace(invoice.Customer) ? "Walk-in customer" : invoice.Customer) + " • " + invoice.Date;
        summary.Text = $"Total {Money(settlement.Total)}    |    Received {Money(settlement.Received)}    |    Outstanding {Money(settlement.Outstanding)}    |    {settlement.PaymentStatus}";
        items.ItemsSource = invoice.Lines.Select(x => new { x.Name, x.Quantity, x.Unit, Rate = Money(x.RatePaise), Amount = Money(x.TotalPaise) }).ToArray();
        payments.Text = $"Original billing: {Money(invoice.Cash + invoice.Upi)}    |    Net later collections: {Money(settlement.Received - invoice.Cash - invoice.Upi)}";
        paymentHistory.ItemsSource = settlement.Entries.Select(x => new PaymentRow(x, Money(x.Amount))).ToArray();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private string Money(long value) => scope.Currency + " " + ProductApplicationService.FormatPrice(value);
    private void PaymentSelected(object sender, SelectionChangedEventArgs e)
    {
        if (reverse is not null) reverse.IsEnabled = !busy &&
            paymentHistory.SelectedItem is PaymentRow { Source: { Purpose: "Collection", Reversed: false } };
    }

    private async void ReverseClick(object sender, RoutedEventArgs e)
    {
        if (busy || paymentHistory.SelectedItem is not PaymentRow { Source: { Purpose: "Collection", Reversed: false } } row) return;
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

    private sealed record PaymentRow(OrderPaymentEntry Source, string Amount)
    {
        public long Id => Source.Id;
        public string Method => Source.Method;
        public string Type => Source.Purpose switch
        {
            "Sale" => "Billing",
            "SaleRefund" => "Correction",
            _ => Source.Reversed ? "Collection (reversed)" : "Collection"
        };
        public string Date => DateTimeOffset.TryParse(Source.CreatedUtc, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at.UtcDateTime.ToString("dd-MM-yyyy HH:mm:ss", CultureInfo.InvariantCulture) : Source.CreatedUtc;
    }
}
