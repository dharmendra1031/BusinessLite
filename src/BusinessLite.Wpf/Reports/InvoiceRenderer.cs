using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;
using Microsoft.Reporting.NETCore;

namespace BusinessLite.Wpf;

internal static class InvoiceRenderer
{
    internal static byte[] RenderPdf(InvoiceSnapshot invoice, string layout)
    {
        using var data = CreateData(invoice);
        using var report = CreateReport(data, layout);
        return report.Render("PDF");
    }

    internal static IReadOnlyList<MemoryStream> RenderPrintPages(InvoiceSnapshot invoice, string layout,
        int width, int height)
    {
        ValidatePaper(layout, width, height);
        using var data = CreateData(invoice);
        using var report = CreateReport(data, layout);
        var pages = new List<MemoryStream>();
        string Inch(int value) => (value / 100m).ToString("0.00", CultureInfo.InvariantCulture) + "in";
        string margin = layout == "A4" ? "0.5in" : "0.12in";
        string device = "<DeviceInfo><OutputFormat>EMF</OutputFormat><PageWidth>" + Inch(width) +
            "</PageWidth><PageHeight>" + Inch(height) + "</PageHeight><MarginLeft>" + margin +
            "</MarginLeft><MarginRight>" + margin + "</MarginRight><MarginTop>" + margin +
            "</MarginTop><MarginBottom>" + margin + "</MarginBottom><DpiX>300</DpiX><DpiY>300</DpiY></DeviceInfo>";
        try
        {
            report.Render("IMAGE", device, (name, extension, encoding, mime, seek) =>
            {
                if (pages.Count >= 250) throw new InvalidOperationException("Receipt has too many pages.");
                var stream = new MemoryStream();
                pages.Add(stream);
                return stream;
            }, out _);
            if (pages.Count == 0 || pages.Any(p => p.Length == 0))
                throw new InvalidOperationException("No printable receipt pages.");
            foreach (var page in pages) page.Position = 0;
            return pages.AsReadOnly();
        }
        catch
        {
            foreach (var page in pages) page.Dispose();
            throw;
        }
    }

    internal static void ValidatePaper(string layout, int width, int height)
    {
        if (layout == "A4" && Math.Abs(width - 827) <= 2 && Math.Abs(height - 1169) <= 2) return;
        // The report body plus margins requires at least 310 hundredths of an inch.
        if (layout == "Thermal80" && width is >= 310 and <= 317 && height is >= 300 and <= 4000) return;
        throw new ArgumentException("Choose an installed A4 or compatible 80mm paper size.");
    }

    private static LocalReport CreateReport(DataSet data, string layout)
    {
        string name = layout switch
        {
            "A4" => "InvoiceA4.rdlc",
            "Thermal80" => "InvoiceThermal80.rdlc",
            _ => throw new ArgumentException("Select A4 or Thermal80.")
        };
        using var definition = Open(name);
        var report = new LocalReport();
        try
        {
            report.LoadReportDefinition(definition);
            report.DataSources.Add(new ReportDataSource("InvoiceHeader", data.Tables["InvoiceHeader"]!));
            report.DataSources.Add(new ReportDataSource("InvoiceLines", data.Tables["InvoiceLines"]!));
            return report;
        }
        catch { report.Dispose(); throw; }
    }

    private static DataSet CreateData(InvoiceSnapshot invoice)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var schema = Open("InvoiceDataSet.xsd");
        var data = new DataSet { Locale = CultureInfo.InvariantCulture };
        try
        {
            data.ReadXmlSchema(schema);
            string Money(long value) => invoice.Currency + " " + ProductApplicationService.FormatPrice(value);
            var payment = new List<string>();
            if (invoice.Cash > 0) payment.Add("Cash: " + Money(invoice.Cash));
            if (invoice.Upi > 0) payment.Add("UPI: " + Money(invoice.Upi));
            if (invoice.ExchangeCreditPaise > 0) payment.Add("Exchange credit: " + Money(invoice.ExchangeCreditPaise));
            if (invoice.Outstanding > 0)
            {
                payment.Add("Udhar: " + Money(invoice.Outstanding));
                payment.Add("Due: " + invoice.DueDate);
            }
            if (payment.Count == 0) payment.Add("Paid");
            data.Tables["InvoiceHeader"]!.Rows.Add(invoice.Merchant, invoice.Number, invoice.Date,
                invoice.Currency, invoice.Total / 100m, invoice.Tender / 100m, invoice.Change / 100m,
                invoice.Address, invoice.Phone, invoice.Customer, invoice.Subtotal / 100m,
                invoice.Discount / 100m, string.Join("\n", payment), invoice.RoundOffPaise / 100m);
            foreach (var line in invoice.Lines)
                data.Tables["InvoiceLines"]!.Rows.Add(line.Number, line.Name, line.Quantity,
                    line.RatePaise / 100m, line.TotalPaise / 100m, line.DisplayUnit);
            return data;
        }
        catch { data.Dispose(); throw; }
    }

    private static Stream Open(string file) =>
        typeof(InvoiceRenderer).Assembly.GetManifestResourceStream("BusinessLite.Wpf.Reports." + file)
        ?? throw new InvalidOperationException("Missing embedded invoice definition.");
}
