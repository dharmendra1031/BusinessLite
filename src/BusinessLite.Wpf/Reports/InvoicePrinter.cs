using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// No PDF viewer, shell command, print dialog or in-app printer configuration.
internal static class InvoicePrinter
{
    internal sealed record PaperChoice(string Name, int Width, int Height);
    internal sealed record PrintChoice(string Printer, string Layout, PaperChoice Paper);

    internal static string LayoutForPaper(int width, int height)
    {
        foreach (string layout in new[] { "A4", "Thermal80" })
        {
            try { InvoiceRenderer.ValidatePaper(layout, width, height); return layout; }
            catch (ArgumentException) { }
        }
        throw new InvalidOperationException("The Windows default printer paper must be A4 or compatible 80mm.");
    }

    internal static PrintChoice DefaultChoice()
    {
        using var document = new PrintDocument();
        if (!document.PrinterSettings.IsValid || string.IsNullOrWhiteSpace(document.PrinterSettings.PrinterName))
            throw new InvalidOperationException("No available Windows default printer.");
        var paper = document.DefaultPageSettings.PaperSize;
        return new PrintChoice(document.PrinterSettings.PrinterName, LayoutForPaper(paper.Width, paper.Height),
            new PaperChoice(paper.PaperName, paper.Width, paper.Height));
    }

    internal static void Print(InvoiceSnapshot invoice, string layout, string printer, PaperChoice paper)
    {
        InvoiceRenderer.ValidatePaper(layout, paper.Width, paper.Height);
        using var document = new PrintDocument();
        document.PrinterSettings.PrinterName = printer;
        if (!document.PrinterSettings.IsValid)
            throw new InvalidOperationException("Selected printer is unavailable.");
        var size = document.DefaultPageSettings.PaperSize;
        if (size.PaperName != paper.Name || size.Width != paper.Width || size.Height != paper.Height)
            throw new InvalidOperationException("Windows printer paper changed before submission.");
        document.PrinterSettings.Copies = 1;
        document.PrinterSettings.PrintToFile = false;
        document.DefaultPageSettings.PaperSize = size;
        document.DefaultPageSettings.Landscape = false;
        document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        document.OriginAtMargins = false;
        document.PrintController = new StandardPrintController();
        document.DocumentName = "BusinessLite " + invoice.Number;
        var pages = InvoiceRenderer.RenderPrintPages(invoice, layout, paper.Width, paper.Height);
        try
        {
            int index = 0;
            document.PrintPage += (_, e) =>
            {
                float margin = layout == "A4" ? 50 : 12;
                var area = e.PageSettings.PrintableArea;
                if (area.Left > margin || area.Top > margin ||
                    area.Right < paper.Width - margin || area.Bottom < paper.Height - margin ||
                    Math.Abs(e.PageBounds.Width - paper.Width) > 2 || Math.Abs(e.PageBounds.Height - paper.Height) > 2)
                    throw new InvalidOperationException("Printer printable area does not match the selected report.");
                var graphics = e.Graphics ?? throw new InvalidOperationException("Printer graphics unavailable.");
                using var page = new Metafile(pages[index]);
                graphics.PageUnit = GraphicsUnit.Display;
                graphics.DrawImage(page, new RectangleF(-e.PageSettings.HardMarginX,
                    -e.PageSettings.HardMarginY, paper.Width, paper.Height));
                e.HasMorePages = ++index < pages.Count;
            };
            document.Print();
            if (index != pages.Count) throw new InvalidOperationException("Printer did not accept all pages.");
        }
        finally { foreach (var page in pages) page.Dispose(); }
    }
}
