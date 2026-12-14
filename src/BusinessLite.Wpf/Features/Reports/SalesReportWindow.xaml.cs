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
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " | " + scope.Currency;
        Loaded += async (_, _) => await ReadAsync(true);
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
        filters.IsEnabled = false;
        rows.ItemsSource = null;
        summary.Text = "";
        try
        {
            DateOnly start = initial ? DateOnly.FromDateTime(DateTime.UtcNow) : DateOnly.FromDateTime(from.SelectedDate!.Value);
            DateOnly end = initial ? start : DateOnly.FromDateTime(to.SelectedDate!.Value);
            var result = await workspace.ReadEssentialSalesReportAsync(scope, start, end);
            if (initial && result.Succeeded && result.Value is { } first && first.BusinessToday != start)
            {
                start = end = first.BusinessToday;
                result = await workspace.ReadEssentialSalesReportAsync(scope, start, end);
            }
            from.SelectedDate = start.ToDateTime(TimeOnly.MinValue);
            to.SelectedDate = end.ToDateTime(TimeOnly.MinValue);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } report)
            {
                status.Text = result.Message ?? "Report unavailable.";
                return;
            }
            rows.ItemsSource = report.Days.Select(x => new ReportRow(x)).ToArray();
            summary.Text = "Sales: " + Money(report.Days.Sum(x => x.Sales)) + " | Returns: " + Money(report.Days.Sum(x => x.Returns)) +
                " | Net sales: " + Money(report.Days.Sum(x => x.NetSales)) +
                "\nNet collections: " + Money(report.Days.Sum(x => x.NetCollections)) +
                " | Current invoice outstanding (all dates): " + Money(report.CurrentOutstanding);
            status.Text = "Read-only report. Refunds include payment corrections; purchase and manual drawer movements are excluded.";
        }
        finally { busy = false; filters.IsEnabled = true; if (AccessDenied) Close(); }
    }

    private sealed record ReportRow(SalesReportDay Source)
    {
        private static string Format(long value) => ProductApplicationService.FormatPrice(value);
        public string Date => Source.Day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
        public long Invoices => Source.Invoices;
        public string Sales => Format(Source.Sales);
        public string Returns => Format(Source.Returns);
        public string NetSales => Format(Source.NetSales);
        public string CashSales => Format(Source.CashSales);
        public string UpiSales => Format(Source.UpiSales);
        public string CashCollections => Format(Source.CashCollections);
        public string UpiCollections => Format(Source.UpiCollections);
        public string CashRefunds => Format(Source.CashRefunds);
        public string UpiRefunds => Format(Source.UpiRefunds);
        public string NetCollections => Format(Source.NetCollections);
    }
}
