using System.Windows;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class OrderDetailsWindow : Window
{
    internal OrderDetailsWindow(InvoiceSnapshot invoice)
    {
        InitializeComponent();
        heading.Text = "Invoice " + invoice.Number;
        customer.Text = (string.IsNullOrWhiteSpace(invoice.Customer) ? "Walk-in customer" : invoice.Customer) + " • " + invoice.Date;
        string Money(long value) => invoice.Currency + " " + ProductApplicationService.FormatPrice(value);
        summary.Text = $"Total {Money(invoice.Total)}    |    Received {Money(invoice.Cash + invoice.Upi)}    |    Due at billing {Money(invoice.Outstanding)}";
        items.ItemsSource = invoice.Lines.Select(x => new { x.Name, x.Quantity, x.Unit, Rate = Money(x.RatePaise), Amount = Money(x.TotalPaise) }).ToArray();
        payments.Text = $"Cash: {Money(invoice.Cash)}\nUPI: {Money(invoice.Upi)}\nTendered: {Money(invoice.Tender)}\nChange: {Money(invoice.Change)}\nDue at billing: {Money(invoice.Outstanding)}";
    }
}
