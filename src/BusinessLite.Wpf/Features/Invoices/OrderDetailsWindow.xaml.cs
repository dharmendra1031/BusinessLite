using System.Globalization;
using System.Windows;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class OrderDetailsWindow : Window
{
    internal OrderDetailsWindow(InvoiceSnapshot invoice, OrderPaymentHistory settlement)
    {
        InitializeComponent();
        heading.Text = "Invoice " + invoice.Number;
        customer.Text = (string.IsNullOrWhiteSpace(invoice.Customer) ? "Walk-in customer" : invoice.Customer) + " • " + invoice.Date;
        string Money(long value) => invoice.Currency + " " + ProductApplicationService.FormatPrice(value);
        summary.Text = $"Total {Money(settlement.Total)}    |    Received {Money(settlement.Received)}    |    Outstanding {Money(settlement.Outstanding)}    |    {settlement.PaymentStatus}";
        items.ItemsSource = invoice.Lines.Select(x => new { x.Name, x.Quantity, x.Unit, Rate = Money(x.RatePaise), Amount = Money(x.TotalPaise) }).ToArray();
        payments.Text = $"Original billing: {Money(invoice.Cash + invoice.Upi)}    |    Later collections: {Money(settlement.Received - invoice.Cash - invoice.Upi)}";
        paymentHistory.ItemsSource = settlement.Entries.Select(x => new
        {
            x.Id,
            Date = DateTimeOffset.TryParse(x.CreatedUtc, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                ? at.UtcDateTime.ToString("dd-MM-yyyy HH:mm:ss", CultureInfo.InvariantCulture) : x.CreatedUtc,
            x.Method,
            Type = x.Purpose == "Sale" ? "Billing" : "Collection",
            Amount = Money(x.Amount)
        }).ToArray();
    }
}
