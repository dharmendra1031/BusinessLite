using System.Globalization;
using System.Windows;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class SalesReportWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private bool busy;
    internal bool AccessDenied { get; private set; }

    internal SalesReportWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        purchaseTab.Visibility = scope.Modules.HasFlag(ShopModules.Purchase) ? Visibility.Visible : Visibility.Collapsed;
        stockTab.Visibility = scope.Modules.HasFlag(ShopModules.Inventory) ? Visibility.Visible : Visibility.Collapsed;
        closingTab.Visibility = scope.Modules.HasFlag(ShopModules.CashRegister) ? Visibility.Visible : Visibility.Collapsed;
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " | " + scope.Currency;
        Loaded += async (_, _) => await ReadAsync(true);
        reportTabs.SelectionChanged += async (_, e) =>
        {
            if (IsLoaded && e.Source == reportTabs && !busy) await ReadAsync(false);
        };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private string Money(long value) => scope.Currency + " " + ProductApplicationService.FormatPrice(value);
    private async void SearchClick(object sender, RoutedEventArgs e) => await ReadAsync(false);

    private async Task ReadAsync(bool initial)
    {
        if (busy) return;
        if (!initial && (from.SelectedDate is null || to.SelectedDate is null))
        {
            status.Text = "Select both dates.";
            return;
        }
        busy = true;
        filters.IsEnabled = reportTabs.IsEnabled = false;
        rows.ItemsSource = purchaseRows.ItemsSource = profitRows.ItemsSource = stockRows.ItemsSource = null;
        outstandingRows.ItemsSource = closingRows.ItemsSource = null;
        summary.Text = profitSummary.Text = stockSummary.Text = outstandingSummary.Text = closingSummary.Text = "";
        try
        {
            DateOnly start = initial ? DateOnly.FromDateTime(DateTime.UtcNow) : DateOnly.FromDateTime(from.SelectedDate!.Value);
            DateOnly end = initial ? start : DateOnly.FromDateTime(to.SelectedDate!.Value);
            var section = reportTabs.SelectedIndex switch
            {
                0 => ReportSection.Sales,
                1 => ReportSection.Purchase,
                2 => ReportSection.Profit,
                3 => ReportSection.Stock,
                4 => ReportSection.Outstanding,
                5 => ReportSection.Closing,
                _ => throw new InvalidOperationException("Select a report.")
            };
            var result = await workspace.ReadEssentialSalesReportAsync(scope, start, end, section);
            if (initial && result.Succeeded && result.Value is { } first && first.BusinessToday != start)
            {
                start = end = first.BusinessToday;
                result = await workspace.ReadEssentialSalesReportAsync(scope, start, end, section);
            }
            from.SelectedDate = start.ToDateTime(TimeOnly.MinValue);
            to.SelectedDate = end.ToDateTime(TimeOnly.MinValue);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } report)
            {
                status.Text = result.Message ?? "Report unavailable.";
                return;
            }
            var daily = report.Days.Select(x => new ReportRow(x)).ToArray();
            switch (section)
            {
                case ReportSection.Sales:
                    rows.ItemsSource = daily;
                    summary.Text = "Sales: " + Money(report.Days.Sum(x => x.Sales)) + " | Returns: " + Money(report.Days.Sum(x => x.Returns)) +
                        " | Round off: " + Money(report.Days.Sum(x => x.RoundOff)) +
                        " | Adjusted net sales: " + Money(report.Days.Sum(x => x.NetSales)) +
                        " | Net collections: " + Money(report.Days.Sum(x => x.NetCollections));
                    status.Text = "Refunds include payment corrections. See Outstanding for current invoice and Khata balances.";
                    break;
                case ReportSection.Purchase:
                    purchaseRows.ItemsSource = daily;
                    summary.Text = "Net purchases: " + Money(report.Days.Sum(x => x.NetPurchases));
                    break;
                case ReportSection.Profit:
                    profitRows.ItemsSource = daily;
                    long missing = report.Days.Sum(x => x.MissingCostLines);
                    profitSummary.Text = missing == 0
                        ? "Gross profit: " + Money(report.Days.Sum(x => x.GrossProfit!.Value)) + " (before operating expenses)"
                        : "Total gross profit unavailable: " + missing + " lines have unknown cost. Known-cost profit only: " +
                            Money(report.Days.Sum(x => x.KnownGrossProfit)) + " (before round off). Not net profit.";
                    break;
                case ReportSection.Stock:
                    stockRows.ItemsSource = report.Stock.Select(x => new StockRow(x)).ToArray();
                    stockSummary.Text = "Current snapshot (not historical stock) | Products: " + report.Stock.Count +
                        " | Known stock cost value: " + Money(report.Stock.Sum(x => x.Value ?? 0)) +
                        " | Unknown/reconcile: " + report.Stock.Count(x => !x.Value.HasValue);
                    break;
                case ReportSection.Outstanding:
                    outstandingRows.ItemsSource = report.Outstanding.Select(x => new OutstandingRow(x)).ToArray();
                    outstandingSummary.Text = "Current balances (all dates, selected location) | Receivable: " +
                        Money(report.Outstanding.Sum(x => x.Receivable)) + " | Invoice outstanding: " + Money(report.CurrentOutstanding) +
                        " | Supplier payable: " + Money(report.Outstanding.Sum(x => x.SupplierDue)) + ". Receivables include independent Khata.";
                    break;
                case ReportSection.Closing:
                    closingRows.ItemsSource = report.Closings.Select(x => new ClosingRow(x)).ToArray();
                    closingSummary.Text = "Closed sessions: " + report.Closings.Count + " | Shortage: " +
                        Money(report.Closings.Sum(x => Math.Max(0, -x.Difference))) + " | Excess: " +
                        Money(report.Closings.Sum(x => Math.Max(0, x.Difference))) + ". Open sessions are excluded.";
                    break;
            }
            if (section != ReportSection.Sales) status.Text = "Read-only report. Loaded for the selected tab.";
        }
        finally { busy = false; filters.IsEnabled = reportTabs.IsEnabled = true; if (AccessDenied) Close(); }
    }

    private sealed record ReportRow(SalesReportDay Source)
    {
        private static string Format(long value) => ProductApplicationService.FormatPrice(value);
        public string Date => Source.Day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
        public long Invoices => Source.Invoices;
        public string Sales => Format(Source.Sales);
        public string Returns => Format(Source.Returns);
        public string RoundOff => Format(Source.RoundOff);
        public string NetSales => Format(Source.NetSales);
        public string CashSales => Format(Source.CashSales);
        public string UpiSales => Format(Source.UpiSales);
        public string CashCollections => Format(Source.CashCollections);
        public string UpiCollections => Format(Source.UpiCollections);
        public string CashRefunds => Format(Source.CashRefunds);
        public string UpiRefunds => Format(Source.UpiRefunds);
        public string NetCollections => Format(Source.NetCollections);
        public string Purchases => Format(Source.Purchases);
        public string PurchaseReturns => Format(Source.PurchaseReturns);
        public string NetPurchases => Format(Source.NetPurchases);
        public string KnownCost => Format(Source.KnownCost);
        public string KnownProfit => Format(Source.KnownGrossProfit);
        public long MissingCosts => Source.MissingCostLines;
        public string GrossProfit => Source.GrossProfit is long amount ? Format(amount) : "Unavailable";
    }

    private sealed record OutstandingRow(OutstandingReportRow Source)
    {
        public string Name => Source.Name;
        public string Phone => Source.Phone;
        public string InvoiceDue => ProductApplicationService.FormatPrice(Source.InvoiceDue);
        public string KhataDue => ProductApplicationService.FormatPrice(Source.KhataDue);
        public string Receivable => ProductApplicationService.FormatPrice(Source.Receivable);
        public string SupplierDue => ProductApplicationService.FormatPrice(Source.SupplierDue);
    }

    private sealed record ClosingRow(ClosingReportRow Source)
    {
        public long Id => Source.Id;
        public string Date => Source.Day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
        public string Opened => Source.Opened.UtcDateTime.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
        public string Closed => Source.Closed.UtcDateTime.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
        public string Opening => ProductApplicationService.FormatPrice(Source.Opening);
        public string CashIn => ProductApplicationService.FormatPrice(Source.CashIn);
        public string CashOut => ProductApplicationService.FormatPrice(Source.CashOut);
        public string Expected => ProductApplicationService.FormatPrice(Source.Expected);
        public string Counted => ProductApplicationService.FormatPrice(Source.Counted);
        public string Difference => ProductApplicationService.FormatPrice(Source.Difference);
    }

    private sealed record StockRow(StockReportRow Source)
    {
        public string Name => Source.Name;
        public string Unit => Source.Unit;
        public string Quantity => Source.Quantity is decimal qty ? QuantityConversion.FormatQuantity(qty) : "Unknown";
        public string Value => Source.Value is long amount ? ProductApplicationService.FormatPrice(amount) : "Unknown";
        public string Status => Source.Status;
    }
}
