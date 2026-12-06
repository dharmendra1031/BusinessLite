using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// No PDF viewer, shell command or print dialog. Only a user-selected Windows printer.
internal static class InvoicePrinter
{
    internal sealed record PaperChoice(string Name, int Width, int Height)
    {
        public string Label => Name + " (" + Width / 100m + " x " + Height / 100m + " in)";
    }

    internal static string[] Installed() => PrinterSettings.InstalledPrinters.Cast<string>()
        .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal static PaperChoice[] Papers(string printer, string layout)
    {
        using var document = new PrintDocument();
        document.PrinterSettings.PrinterName = printer;
        if (!document.PrinterSettings.IsValid) throw new InvalidOperationException("Selected printer is unavailable.");
        return document.PrinterSettings.PaperSizes.Cast<PaperSize>()
            .Where(p => Compatible(layout, p.Width, p.Height))
            .Select(p => new PaperChoice(p.PaperName, p.Width, p.Height)).Distinct().ToArray();
    }

    private static bool Compatible(string layout, int width, int height)
    {
        try { InvoiceRenderer.ValidatePaper(layout, width, height); return true; }
        catch (ArgumentException) { return false; }
    }

    internal static void Print(InvoiceSnapshot invoice, string layout, string printer, PaperChoice paper)
    {
        InvoiceRenderer.ValidatePaper(layout, paper.Width, paper.Height);
        using var document = new PrintDocument();
        document.PrinterSettings.PrinterName = printer;
        if (!document.PrinterSettings.IsValid)
            throw new InvalidOperationException("Selected printer is unavailable.");
        var size = document.PrinterSettings.PaperSizes.Cast<PaperSize>().FirstOrDefault(p =>
            p.PaperName == paper.Name && p.Width == paper.Width && p.Height == paper.Height)
            ?? throw new InvalidOperationException("Selected paper is no longer available.");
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
