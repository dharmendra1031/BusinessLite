using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using BusinessLite.Core.Setup;
using Microsoft.Reporting.NETCore;

namespace BusinessLite.Wpf;

internal static class InvoiceRenderer
{
    internal static byte[] RenderPdf(InvoiceSnapshot invoice, string layout)
    {
        string name = layout switch
        {
            "A4" => "InvoiceA4.rdlc",
            "Thermal80" => "InvoiceThermal80.rdlc",
            _ => throw new ArgumentException("Select A4 or Thermal80.")
        };
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var schema = Open("InvoiceDataSet.xsd");
        using var data = new DataSet { Locale = CultureInfo.InvariantCulture };
        data.ReadXmlSchema(schema);
        string Money(long value) => invoice.Currency + " " + (value / 100m).ToString("0.00", CultureInfo.InvariantCulture);
        var payment = new List<string>();
        if (invoice.Cash > 0) payment.Add("Cash: " + Money(invoice.Cash));
        if (invoice.Upi > 0) payment.Add("UPI: " + Money(invoice.Upi));
        if (invoice.Outstanding > 0)
        {
            payment.Add("Udhar: " + Money(invoice.Outstanding));
            payment.Add("Due: " + invoice.DueDate);
        }
        if (payment.Count == 0) payment.Add("Paid");
        data.Tables["InvoiceHeader"]!.Rows.Add(invoice.Merchant, invoice.Number, invoice.Date,
            invoice.Currency, invoice.Total / 100m, invoice.Tender / 100m, invoice.Change / 100m,
            invoice.Address, invoice.Phone, invoice.Customer, invoice.Subtotal / 100m,
            invoice.Discount / 100m, string.Join("\n", payment));
        foreach (var line in invoice.Lines)
            data.Tables["InvoiceLines"]!.Rows.Add(line.Number, line.Name, line.Quantity,
                line.RatePaise / 100m, line.TotalPaise / 100m, line.Unit);
        using var definition = Open(name);
        using var report = new LocalReport();
        report.LoadReportDefinition(definition);
        report.DataSources.Add(new ReportDataSource("InvoiceHeader", data.Tables["InvoiceHeader"]!));
        report.DataSources.Add(new ReportDataSource("InvoiceLines", data.Tables["InvoiceLines"]!));
        // Report definitions stay unchanged. Fixed 80mm page width; normal pagination.
        return report.Render("PDF");
    }

    private static Stream Open(string file) =>
        typeof(InvoiceRenderer).Assembly.GetManifestResourceStream("BusinessLite.Wpf.Reports." + file)
        ?? throw new InvalidOperationException("Missing embedded invoice definition.");
}
