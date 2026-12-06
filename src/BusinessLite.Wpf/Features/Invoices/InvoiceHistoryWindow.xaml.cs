using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;
using Microsoft.Win32;

namespace BusinessLite.Wpf;

internal sealed partial class InvoiceHistoryWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private bool busy;
    private long cursor = long.MaxValue;
    private bool hasOlder;
    internal bool AccessDenied { get; private set; }

    internal InvoiceHistoryWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " • " + scope.Currency;
        Loaded += async (_, _) => await LoadAsync(long.MaxValue);
        Closing += (_, args) => { if (busy) args.Cancel = true; };
    }

    private void SetBusy(bool value)
    {
        busy = value;
        refresh.IsEnabled = export.IsEnabled = register.IsEnabled = paper.IsEnabled = !value;
        older.IsEnabled = !value && hasOlder;
    }

    private async Task LoadAsync(long before)
    {
        if (busy) return;
        SetBusy(true);
        try
        {
            var result = await workspace.ReadInvoiceHistoryAsync(scope, before);
            AccessDenied = result.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
            if (!result.Succeeded) { status.Text = result.Message ?? "Invoice history unavailable."; return; }
            hasOlder = result.Value.Count > 50;
            var rows = result.Value.Take(50).ToArray();
            cursor = rows.LastOrDefault()?.Id ?? long.MaxValue;
            register.ItemsSource = rows.Select(x => new DisplayRow(x)).ToArray();
            register.SelectedIndex = rows.Length > 0 ? 0 : -1;
            status.Text = rows.Length + " invoices. Select an invoice to export its original receipt.";
        }
        finally { SetBusy(false); if (AccessDenied) Close(); }
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync(long.MaxValue);
    private async void OlderClick(object sender, RoutedEventArgs e) => await LoadAsync(cursor);

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (busy || register.SelectedItem is not DisplayRow selected ||
            paper.SelectedItem is not ComboBoxItem { Tag: string layout }) return;
        SetBusy(true);
        try
        {
            var result = await workspace.ReadPostedInvoiceAsync(scope, selected.Source.Id);
            AccessDenied = result.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } invoice)
            {
                status.Text = result.Message ?? "Receipt unavailable.";
                return;
            }
            var dialog = new SaveFileDialog
            {
                Filter = "PDF document (*.pdf)|*.pdf",
                DefaultExt = ".pdf",
                AddExtension = true,
                FileName = "Invoice-" + invoice.Number
            };
            if (dialog.ShowDialog(this) != true) return;
            var bytes = await Task.Run(() => InvoiceRenderer.RenderPdf(invoice, layout));
            await File.WriteAllBytesAsync(dialog.FileName, bytes);
            status.Text = "Receipt PDF saved. No sale or payment was posted.";
        }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            status.Text = "Receipt export failed. The original invoice remains saved.";
        }
        finally { SetBusy(false); if (AccessDenied) Close(); }
    }

    private void CloseClick(object sender, RoutedEventArgs e) { if (!busy) Close(); }

    private sealed record DisplayRow(InvoiceListRow Source)
    {
        public string Number => Source.Number;
        public string Date => Source.Date;
        public string Customer => Source.Customer;
        public string Total => (Source.TotalPaise / 100m).ToString("0.00", CultureInfo.InvariantCulture);
    }
}
