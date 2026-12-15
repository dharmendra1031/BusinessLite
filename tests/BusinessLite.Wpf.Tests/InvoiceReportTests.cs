using BusinessLite.Core.Setup;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BusinessLite.Wpf.Tests;

[TestClass]
public sealed class InvoiceReportTests
{
    [TestMethod]
    public void StaticReportsRenderBothPaperSizes()
    {
        var invoice = new InvoiceSnapshot("Sample shop", "Kanpur", "", "S-1", "2026-12-06",
            "INR", "Sample customer", "Thermal80", 150000, 0, 150000, 50000, 50000, 60000, 10000,
            50000, "2027-01-05", [new InvoiceLine(1, "Rice", 2.25m, "KG", 40000, 90000),
                new InvoiceLine(2, "Oil", 3m, "LTR", 20000, 60000)]);
        var rounded = invoice with
        {
            Number = "S-2",
            Subtotal = 3318,
            Discount = 0,
            Total = 3300,
            Cash = 3300,
            Upi = 0,
            Tender = 5000,
            Change = 1700,
            Outstanding = 0,
            DueDate = "",
            RoundOffPaise = -18,
            Lines = [new InvoiceLine(1, "Rice", 0.553m, "KG", 6000, 3318)]
        };
        foreach (var snapshot in new[] { invoice, rounded })
        {
            foreach (string layout in new[] { "A4", "Thermal80" })
            {
                var pdf = InvoiceRenderer.RenderPdf(snapshot, layout);
                if (!pdf.AsSpan().StartsWith("%PDF-"u8) || pdf.Length < 1000)
                    throw new InvalidOperationException("RDLC did not render a PDF for " + layout);
                var pages = InvoiceRenderer.RenderPrintPages(snapshot, layout, layout == "A4" ? 827 : 315,
                    layout == "A4" ? 1169 : 1100);
                try
                {
                    foreach (var page in pages)
                    {
                        using var metafile = new System.Drawing.Imaging.Metafile(page);
                        if (metafile.Width <= 0 || metafile.Height <= 0)
                            throw new InvalidOperationException("Invalid printable page.");
                    }
                }
                finally { foreach (var page in pages) page.Dispose(); }
            }
        }
    }
}
