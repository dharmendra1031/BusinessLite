using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using BusinessLite.Core.Products;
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
    private string activeSearch = "";
    private string activePayment = "All";
    private DateOnly? activeFrom, activeTo;
    private readonly Stack<long> pageHistory = new();
    private long currentBefore = long.MaxValue;
    internal bool AccessDenied { get; private set; }
    internal sealed record PrintChoice(string Printer, string Layout, InvoicePrinter.PaperChoice Paper);
    internal PrintChoice? AutoPrintChoice { get; private set; }

    internal InvoiceHistoryWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope, bool allowAutoPrint = true)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        selectedNumber.SetBinding(TextBlock.TextProperty, new Binding("SelectedItem.Number") { Source = register, TargetNullValue = "—", FallbackValue = "—" });
        selectedAmount.SetBinding(TextBlock.TextProperty, new Binding("SelectedItem.Total") { Source = register, TargetNullValue = "—", FallbackValue = "—" });
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        useAutoPrint.Visibility = allowAutoPrint ? Visibility.Visible : Visibility.Collapsed;
        collectPayment.Visibility = scope.Modules.HasFlag(ShopModules.CustomerCredit) ? Visibility.Visible : Visibility.Collapsed;
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " • " + scope.Currency;
        Loaded += async (_, _) =>
        {
            await LoadAsync(long.MaxValue);
            if (!AccessDenied) { await LoadPrintersAsync(); search.Focus(); }
        };
        Closing += (_, args) => { if (busy) args.Cancel = true; };
    }

    private void SetBusy(bool value)
    {
        busy = value;
        refresh.IsEnabled = export.IsEnabled = register.IsEnabled = paper.IsEnabled =
            printer.IsEnabled = printerPaper.IsEnabled = refreshPrinters.IsEnabled = print.IsEnabled = useAutoPrint.IsEnabled = !value;
        older.IsEnabled = !value && hasOlder;
        previous.IsEnabled = !value && pageHistory.Count > 0;
        fromDate.IsEnabled = toDate.IsEnabled = !value;
        search.IsEnabled = paymentFilter.IsEnabled = applyFilter.IsEnabled = resetFilter.IsEnabled = viewOrder.IsEnabled = collectPayment.IsEnabled = !value;
    }

    private async Task<bool> LoadAsync(long before)
    {
        if (busy) return false;
        SetBusy(true);
        try
        {
            var result = await workspace.ReadOrderRegisterAsync(scope, before, activeSearch, activePayment, activeFrom, activeTo);
            AccessDenied = result.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } page)
            {
                register.ItemsSource = null;
                count.Text = total.Text = received.Text = balance.Text = "—";
                hasOlder = false;
                status.Text = result.Message ?? "Order register unavailable.";
                return false;
            }
            currentBefore = before;
            count.Text = page.Count.ToString();
            total.Text = ProductApplicationService.FormatPrice(page.Total);
            received.Text = ProductApplicationService.FormatPrice(page.Received);
            balance.Text = ProductApplicationService.FormatPrice(page.Balance);
            hasOlder = page.Rows.Count > 50;
            var rows = page.Rows.Take(50).ToArray();
            cursor = rows.LastOrDefault()?.Id ?? long.MaxValue;
            register.ItemsSource = rows.Select(x => new DisplayRow(x)).ToArray();
            register.SelectedIndex = rows.Length > 0 ? 0 : -1;
            status.Text = rows.Length == 0 ? "No invoices on this page." :
                rows.Length + " shown of " + page.Count + " matching orders. Double-click or press Enter for details.";
            return true;
        }
        finally { SetBusy(false); if (AccessDenied) Close(); }
    }

    private async Task LatestAsync()
    {
        if (busy) return;
        pageHistory.Clear();
        await LoadAsync(long.MaxValue);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LatestAsync();
    private async void OlderClick(object sender, RoutedEventArgs e)
    {
        if (busy || !hasOlder) return;
        long prior = currentBefore;
        if (await LoadAsync(cursor)) pageHistory.Push(prior);
        previous.IsEnabled = pageHistory.Count > 0;
    }
    private async void PreviousClick(object sender, RoutedEventArgs e)
    {
        if (busy || pageHistory.Count == 0) return;
        if (await LoadAsync(pageHistory.Peek())) pageHistory.Pop();
        previous.IsEnabled = pageHistory.Count > 0;
    }

    private async void WindowKey(object sender, KeyEventArgs e)
    {
        if (busy || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.F3) { e.Handled = true; search.Focus(); search.SelectAll(); }
        else if (e.Key == Key.F4 && scope.Modules.HasFlag(ShopModules.CustomerCredit)) { e.Handled = true; await CollectAsync(); }
        else if (e.Key == Key.F5) { e.Handled = true; await LatestAsync(); }
        else if (e.Key == Key.Escape && !fromDate.IsDropDownOpen && !toDate.IsDropDownOpen &&
                 !paymentFilter.IsDropDownOpen && !paper.IsDropDownOpen &&
                 !printer.IsDropDownOpen && !printerPaper.IsDropDownOpen)
        { e.Handled = true; Close(); }
    }

    private async Task ApplyFilterAsync()
    {
        if (busy) return;
        DateOnly? from = fromDate.SelectedDate is { } first ? DateOnly.FromDateTime(first) : null;
        DateOnly? to = toDate.SelectedDate is { } last ? DateOnly.FromDateTime(last) : null;
        if ((!string.IsNullOrWhiteSpace(fromDate.Text) && from is null) ||
            (!string.IsNullOrWhiteSpace(toDate.Text) && to is null) ||
            (from.HasValue && to.HasValue && from.Value > to.Value))
        {
            status.Text = "Enter a valid date range. From date must not be after To date.";
            return;
        }
        activeSearch = search.Text;
        activePayment = (paymentFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? "All";
        activeFrom = from;
        activeTo = to;
        await LatestAsync();
    }

    private async void SearchClick(object sender, RoutedEventArgs e) => await ApplyFilterAsync();
    private async void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await ApplyFilterAsync(); }
    }
    private async void ResetClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        search.Clear();
        paymentFilter.SelectedIndex = 0;
        fromDate.SelectedDate = toDate.SelectedDate = null;
        await ApplyFilterAsync();
    }

    private async void ViewClick(object sender, RoutedEventArgs e) => await ViewOrderAsync();
    private async void RegisterDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            System.Windows.Controls.ItemsControl.ContainerFromElement(register, source) is DataGridRow)
            await ViewOrderAsync();
    }
    private async void RegisterKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await ViewOrderAsync(); }
    }

    private async Task ViewOrderAsync()
    {
        if (busy || register.SelectedItem is not DisplayRow selected) return;
        SetBusy(true);
        try
        {
            var result = await workspace.ReadPostedInvoiceAsync(scope, selected.Source.Id);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } invoice)
            {
                status.Text = result.Message ?? "Order details unavailable.";
                return;
            }
            var history = await workspace.ReadOrderPaymentHistoryAsync(scope, selected.Source.Id);
            AccessDenied = history.Error == ProductOperationError.AccessDenied;
            if (!history.Succeeded || history.Value is not { } settlement)
            {
                status.Text = history.Message ?? "Payment history unavailable.";
                return;
            }
            var details = new OrderDetailsWindow(workspace, scope, selected.Source.Id, invoice, settlement) { Owner = this };
            details.ShowDialog();
            AccessDenied = details.AccessDenied;
        }
        finally { SetBusy(false); if (AccessDenied) Close(); }
        if (!AccessDenied) await LatestAsync();
    }

    private async void CollectClick(object sender, RoutedEventArgs e) => await CollectAsync();

    private async Task CollectAsync()
    {
        if (busy || !scope.Modules.HasFlag(ShopModules.CustomerCredit) || register.SelectedItem is not DisplayRow selected) return;
        if (selected.Source.Balance <= 0) { status.Text = "This invoice has no outstanding balance."; return; }
        SetBusy(true);
        try
        {
            var result = await workspace.ReadOrderCollectionAsync(scope, selected.Source.Id);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } state)
            { status.Text = result.Message ?? "Invoice balance unavailable."; return; }
            if (state.Balance <= 0) { status.Text = "This invoice is already paid. Refresh orders."; return; }
            var dialog = new CollectOrderWindow(workspace, scope, state) { Owner = this };
            dialog.ShowDialog();
            AccessDenied = dialog.AccessDenied;
        }
        finally { SetBusy(false); if (AccessDenied) Close(); }
        if (!AccessDenied) await LatestAsync();
    }

    private async Task LoadPrintersAsync()
    {
        if (busy) return;
        SetBusy(true);
        try
        {
            var result = await workspace.ReadPrinterAsync(scope);
            AccessDenied = result.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
            if (!result.Succeeded) { status.Text = result.Message ?? "Printer setting unavailable."; return; }
            printer.ItemsSource = await Task.Run(InvoicePrinter.Installed);
            printer.SelectedItem = result.Value;
            printerPaper.ItemsSource = null;
            if (printer.Items.Count == 0) status.Text = "No Windows printers installed. PDF export remains available.";
        }
        catch (Exception) { status.Text = "Printer enumeration failed."; }
        finally { SetBusy(false); if (AccessDenied) Close(); }
        if (!AccessDenied) await LoadPapersAsync();
    }

    private async Task LoadPapersAsync()
    {
        if (busy) return;
        printerPaper.ItemsSource = null;
        if (printer.SelectedItem is not string name || paper.SelectedItem is not ComboBoxItem { Tag: string layout })
            return;
        SetBusy(true);
        try
        {
            printerPaper.ItemsSource = await Task.Run(() => InvoicePrinter.Papers(name, layout));
            if (printerPaper.Items.Count == 0) status.Text = "No compatible paper configured in this printer driver.";
            if (printerPaper.Items.Count == 1) printerPaper.SelectedIndex = 0;
        }
        catch (Exception) { status.Text = "Printer or paper information unavailable."; }
        finally { SetBusy(false); }
    }

    private async void RefreshPrintersClick(object sender, RoutedEventArgs e) => await LoadPrintersAsync();
    private async void PrinterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (printerPaper is not null && IsLoaded) await LoadPapersAsync();
    }

    private async void UseAutoPrintClick(object sender, RoutedEventArgs e)
    {
        if (busy || printer.SelectedItem is not string name ||
            paper.SelectedItem is not ComboBoxItem { Tag: string layout } ||
            printerPaper.SelectedItem is not InvoicePrinter.PaperChoice size)
        {
            status.Text = "Select printer and compatible paper first.";
            return;
        }
        SetBusy(true);
        try
        {
            // Revalidate exact selection against the current driver before saving.
            if (!(await Task.Run(() => InvoicePrinter.Papers(name, layout))).Contains(size))
            {
                status.Text = "Selected paper is no longer available.";
                return;
            }
            var saved = await workspace.SavePrinterAsync(scope, name);
            AccessDenied = saved.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
            if (!saved.Succeeded) { status.Text = saved.Message ?? "Printer setting not saved."; return; }
            AutoPrintChoice = new(name, layout, size);
        }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            status.Text = "Unable to configure auto-print. No receipt submitted.";
        }
        finally { SetBusy(false); if (AccessDenied || AutoPrintChoice is not null) Close(); }
    }

    private async void PrintClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (register.SelectedItem is not DisplayRow selected)
        {
            status.Text = ShopUi.Text("Select an invoice first.", "पहले बिल चुनें।");
            return;
        }
        if (printer.SelectedItem is not string name ||
            paper.SelectedItem is not ComboBoxItem { Tag: string layout } ||
            printerPaper.SelectedItem is not InvoicePrinter.PaperChoice size)
        {
            printerSettings.IsExpanded = true;
            status.Text = ShopUi.Text("Select printer and compatible paper.", "प्रिंटर और सही कागज चुनें।");
            return;
        }
        if (!ActionFeedback.Confirm(this, "Print original invoice " + selected.Number + " to " + name +
            "? If already printed, this will be another copy.", "Confirm print")) return;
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
            var saved = await workspace.SavePrinterAsync(scope, name);
            AccessDenied = saved.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
            if (!saved.Succeeded) { status.Text = saved.Message ?? "Printer setting not saved."; return; }
            await Task.Run(() => InvoicePrinter.Print(invoice, layout, name, size));
            status.Text = "Print job submitted to Windows. Check the printer for physical output.";
        }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            status.Text = "Printing failed or outcome is unknown. Invoice remains saved; check printer before retrying.";
        }
        finally { SetBusy(false); if (AccessDenied) Close(); }
    }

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

    private sealed record DisplayRow(OrderRegisterRow Source)
    {
        public string Number => Source.Number;
        public string Date => DateOnly.TryParseExact(Source.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : Source.Date;
        public string Customer => string.IsNullOrWhiteSpace(Source.Customer) ? "Walk-in customer" : Source.Customer;
        public string Total => ProductApplicationService.FormatPrice(Source.Total);
        public string Received => ProductApplicationService.FormatPrice(Source.Received);
        public string Balance => ProductApplicationService.FormatPrice(Source.Balance);
        public string PaymentStatus => Source.PaymentStatus switch
        {
            "Paid" => ShopUi.Text("Paid", "पूरे पैसे मिले"),
            "Partial" => ShopUi.Text("Partial", "कुछ पैसे बाकी"),
            "Unpaid" => ShopUi.Text("Unpaid", "पूरा उधार"),
            "Returned" => ShopUi.Text("Returned", "वापस हुआ"),
            _ => Source.PaymentStatus
        };
    }
}
