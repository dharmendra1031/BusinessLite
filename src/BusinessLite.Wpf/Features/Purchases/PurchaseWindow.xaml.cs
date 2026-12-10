using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessLite.Core.Parties;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class PurchaseWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private readonly List<PurchaseRow> rows = [];
    private PosPreviewProduct? selected;
    private bool busy;
    private bool paymentEdited, refreshingPayment;
    private PurchaseItemInfo? currentInfo;
    internal bool AccessDenied { get; private set; }

    internal PurchaseWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " • " + scope.Currency +
            (scope.Modules.HasFlag(ShopModules.Inventory) ? " • Inventory ON" : " • Inventory OFF");
        supplierPanel.Visibility = scope.Modules.HasFlag(ShopModules.Supplier) ? Visibility.Visible : Visibility.Collapsed;
        credit.Visibility = scope.Modules.HasFlag(ShopModules.SupplierPayables) ? Visibility.Visible : Visibility.Collapsed;
        Loaded += async (_, _) => await RunAsync(async () => { await ResolveAsync(); await SearchAsync(); await HistoryAsync(); });
        Closing += (_, e) =>
        {
            if (busy) { e.Cancel = true; return; }
            if (!AccessDenied && rows.Count > 0 && !ActionFeedback.Confirm(this, "Discard unsaved purchase lines? Pending posting remains recoverable.",
                "Close purchases")) e.Cancel = true;
        };
        cash.TextChanged += (_, _) => { if (!refreshingPayment) paymentEdited = true; credit.IsChecked = false; UpdateBalance(); };
        upi.TextChanged += (_, _) => { if (!refreshingPayment) paymentEdited = true; upiConfirmed.IsChecked = false; credit.IsChecked = false; UpdateBalance(); };
        suppliers.SelectionChanged += (_, _) => credit.IsChecked = false;
        quantity.TextChanged += (_, _) => UpdateLinePreview();
        rate.TextChanged += (_, _) => UpdateLinePreview();
        Refresh();
        UpdateLinePreview();
    }

    private bool Accepted<T>(ProductOperationResult<T> result)
    {
        if (result.Succeeded) return true;
        AccessDenied = result.Error == ProductOperationError.AccessDenied;
        status.Text = result.Message ?? "Purchase operation unavailable.";
        return false;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy || AccessDenied) return;
        busy = true;
        tabs.IsEnabled = false;
        try { await action(); }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
        finally { busy = false; tabs.IsEnabled = true; if (AccessDenied) Close(); }
    }

    private static long Parse(string value, int scale, long max)
    {
        if (!decimal.TryParse(value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number)
            || number < 0 || number > (decimal)max / scale || number * scale != decimal.Truncate(number * scale))
            throw new ArgumentException("Enter a valid amount or quantity with supported precision.");
        return (long)(number * scale);
    }

    private static string Money(long amount) => (amount / 100m).ToString("0.00", CultureInfo.InvariantCulture);
    private long Total => rows.Sum(r => r.AmountPaise);
    private void Refresh()
    {
        basket.ItemsSource = rows.ToArray();
        total.Text = scope.Currency + " " + Money(Total);
        lineCount.Text = rows.Count + " lines";
        refreshingPayment = true;
        try
        {
            if (!paymentEdited) { cash.Text = Money(Total); upi.Text = "0.00"; }
            // A changed basket must be explicitly reconfirmed, even when payment amounts are retained.
            upiConfirmed.IsChecked = credit.IsChecked = false;
        }
        finally { refreshingPayment = false; }
        UpdateBalance();
    }

    private void UpdateBalance()
    {
        try
        {
            long paid = Parse(cash.Text, 100, QuantityConversion.MaximumLinePaise) +
                Parse(upi.Text, 100, QuantityConversion.MaximumLinePaise);
            balance.Text = paid > Total ? "Payment exceeds total by " + Money(paid - Total) :
                "Remaining to pay: " + scope.Currency + " " + Money(Total - paid);
        }
        catch (ArgumentException) { balance.Text = "Enter valid payment amounts."; }
    }

    private void UpdateLinePreview()
    {
        linePreview.Text = "";
        if (selected is null || units.SelectedItem is not UnitChoice choice ||
            string.IsNullOrWhiteSpace(rate.Text)) return;
        try
        {
            var unit = choice.Source;
            var baseUnit = selected.Units.Single(u => u.IsBase);
            long ticks = Parse(quantity.Text, unit.TicksPerUnit, QuantityConversion.MaximumQuantityTicks);
            long cost = Parse(rate.Text, 100, 100_000_000_000);
            long baseTicks = QuantityConversion.ToBaseTicks(ticks, unit.TicksPerUnit, baseUnit.TicksPerUnit,
                unit.Numerator, unit.Denominator);
            long amount = cost == 0 ? 0 : QuantityConversion.CalculateGross(ticks, unit.TicksPerUnit, cost);
            linePreview.Text = "Line total: " + scope.Currency + " " + Money(amount) +
                " • " + ((decimal)baseTicks / baseUnit.TicksPerUnit).ToString("0.######", CultureInfo.InvariantCulture) +
                " " + baseUnit.UnitCode;
        }
        catch (ArgumentException) { linePreview.Text = "Check quantity and purchase rate."; }
        catch (InvalidOperationException) { linePreview.Text = "Check unit and quantity."; }
    }

    private async Task LoadItemInfoAsync()
    {
        currentInfo = null;
        useLastRate.IsEnabled = false;
        itemInfo.Text = "";
        UpdateLinePreview();
        if (selected is null || units.SelectedItem is not UnitChoice choice) return;
        var result = await workspace.ReadPurchaseItemInfoAsync(scope, selected.Id, choice.Source.Id);
        if (!Accepted(result) || result.Value is not { } info) return;
        currentInfo = info;
        itemInfo.Text = info.LastRatePaise is long last
            ? "Last rate: " + scope.Currency + " " + Money(last) + " • " + info.LastDate +
                (string.IsNullOrEmpty(info.LastSupplier) ? "" : " • " + info.LastSupplier)
            : "No previous purchase for this unit.";
        if (info.Stock is decimal stock)
            itemInfo.Text += "\nCurrent stock: " + stock.ToString("0.######", CultureInfo.InvariantCulture) + " " + info.BaseUnit;
        useLastRate.IsEnabled = info.LastRatePaise.HasValue;
    }

    private async void UnitChanged(object sender, SelectionChangedEventArgs e)
    {
        if (busy || selected is null) return;
        rate.Clear(); // A rate for a BAG must not be silently carried to KG.
        await RunAsync(LoadItemInfoAsync);
    }

    private void UseLastRateClick(object sender, RoutedEventArgs e)
    {
        if (!busy && currentInfo?.LastRatePaise is long last) { rate.Text = Money(last); quantity.Focus(); }
    }

    private async Task SearchAsync()
    {
        if (AccessDenied) return;
        selected = null;
        units.ItemsSource = null;
        selection.Text = "Select product";
        currentInfo = null; useLastRate.IsEnabled = false; itemInfo.Text = ""; rate.Clear();
        UpdateLinePreview();
        var result = await workspace.SearchProductsAsync(search.Text);
        if (Accepted(result))
        {
            products.ItemsSource = result.Value.ToArray();
            status.Text = result.Value.Count == 0 ? "No matching products. Try another search." :
                result.Value.Count + " matching products";
        }
    }

    private async void SearchClick(object sender, RoutedEventArgs e) => await RunAsync(SearchAsync);
    private async void ProductSelected(object sender, SelectionChangedEventArgs e)
    {
        if (busy || products.SelectedItem is not StagedProduct row) return;
        await RunAsync(async () =>
        {
            selected = null;
            units.ItemsSource = null;
            rate.Clear();
            var result = await workspace.ReadPurchaseProductAsync(scope, row.Id);
            if (!Accepted(result) || result.Value is not { } product) return;
            selected = product;
            selection.Text = product.Name;
            units.ItemsSource = product.Units.Select(u => new UnitChoice(u)).ToArray();
            units.SelectedItem = units.Items.Cast<UnitChoice>().Single(u => u.Source.IsBase);
            quantity.Text = "1";
            await LoadItemInfoAsync();
        });
        if (!AccessDenied) quantity.Focus();
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        if (busy || selected is null || units.SelectedItem is not UnitChoice choice) return;
        try
        {
            var unit = choice.Source;
            long ticks = Parse(quantity.Text, unit.TicksPerUnit, QuantityConversion.MaximumQuantityTicks);
            long cost = Parse(rate.Text, 100, 100_000_000_000);
            QuantityConversion.ToBaseTicks(ticks, unit.TicksPerUnit, selected.Units.Single(u => u.IsBase).TicksPerUnit,
                unit.Numerator, unit.Denominator);
            long amount = cost == 0 ? 0 : QuantityConversion.CalculateGross(ticks, unit.TicksPerUnit, cost);
            int index = rows.FindIndex(r => r.Input.ProductId == selected.Id && r.Input.UnitId == unit.Id);
            if (rows.Any(r => r.Input.ProductId == selected.Id && r.Input.ProductRevision != selected.Revision))
                throw new ArgumentException("Product changed. Remove its old lines before adding again.");
            if ((index < 0 && rows.Count >= 200) || Total - (index < 0 ? 0 : rows[index].AmountPaise) + amount > QuantityConversion.MaximumLinePaise)
                throw new ArgumentException("Purchase exceeds supported limits.");
            var row = new PurchaseRow(new ReceiptInput(selected.Id, selected.Revision, unit.Id, ticks, cost),
                selected.Name, choice.Label, (decimal)ticks / unit.TicksPerUnit, amount);
            if (index < 0) rows.Add(row);
            else rows[index] = row;
            Refresh();
            status.Text = "Item added. " + (paymentEdited ? "Review payment amounts before saving." : "Search the next item.");
            search.Focus(); search.SelectAll();
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
    }

    private async void EditClick(object sender, RoutedEventArgs e)
    {
        if (busy || basket.SelectedItem is not PurchaseRow row) return;
        await RunAsync(async () =>
        {
            selected = null; units.ItemsSource = null; rate.Clear();
            var result = await workspace.ReadPurchaseProductAsync(scope, row.Input.ProductId);
            if (!Accepted(result) || result.Value is not { } product) return;
            if (product.Revision != row.Input.ProductRevision)
                throw new ArgumentException("Product changed. Remove the old line and select it again.");
            selected = product; selection.Text = product.Name;
            units.ItemsSource = product.Units.Select(u => new UnitChoice(u)).ToArray();
            units.SelectedItem = units.Items.Cast<UnitChoice>().Single(u => u.Source.Id == row.Input.UnitId);
            quantity.Text = row.Quantity.ToString("0.######", CultureInfo.InvariantCulture);
            rate.Text = row.Rate;
            await LoadItemInfoAsync();
            status.Text = "Change quantity or rate, then select Add / update line.";
        });
        if (!AccessDenied) quantity.Focus();
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (!busy && basket.SelectedItem is PurchaseRow row) { rows.Remove(row); Refresh(); }
    }

    private async void SupplierSearchClick(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        suppliers.ItemsSource = null;
        var result = await workspace.SearchPurchaseSuppliersAsync(scope, supplierSearch.Text);
        if (Accepted(result))
        {
            suppliers.ItemsSource = result.Value.Take(50).Select(p => new SupplierChoice(p)).ToArray();
            status.Text = result.Value.Count > 50 ? "Refine supplier search." : "Select a supplier.";
        }
    });
    private void SupplierClearClick(object sender, RoutedEventArgs e)
    { if (!busy) { suppliers.ItemsSource = null; supplierSearch.Clear(); reference.Clear(); } }
    private void FullCash(object sender, RoutedEventArgs e) { if (!busy) { cash.Text = Money(Total); upi.Text = "0.00"; paymentEdited = false; } }
    private void FullUpi(object sender, RoutedEventArgs e) { if (!busy) { cash.Text = "0.00"; upi.Text = Money(Total); } }

    private async Task<bool> ResolveAsync()
    {
        var result = await workspace.ResolvePurchaseAsync(scope);
        if (!Accepted(result)) return false;
        if (result.Value is { } pending) { await FinishAsync(pending); return false; }
        return true;
    }

    private async Task FinishAsync(PendingPurchase pending)
    {
        string message = pending.Receipt is { } receipt
            ? $"Purchase {receipt.Series}-{receipt.Number} saved: {scope.Currency} {Money(receipt.TotalPaise)}."
            : "Pending purchase was not committed. Review the lines before trying again.";
        ActionFeedback.Notify(this, message, "Purchase result", pending.Receipt is not null);
        var ack = await workspace.AcknowledgePurchaseAsync(scope, pending);
        if (!Accepted(ack)) return;
        if (pending.Receipt is not null)
        {
            rows.Clear(); reference.Clear(); suppliers.ItemsSource = null; supplierSearch.Clear(); paymentEdited = false; Refresh();
        }
        status.Text = message;
        await HistoryAsync();
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!await ResolveAsync()) return;
        if (rows.Count == 0) throw new ArgumentException("Add purchase items first.");
        long cashAmount = Parse(cash.Text, 100, QuantityConversion.MaximumLinePaise);
        long upiAmount = Parse(upi.Text, 100, QuantityConversion.MaximumLinePaise);
        bool isCredit = cashAmount + upiAmount < Total;
        long? supplier = (suppliers.SelectedItem as SupplierChoice)?.Source.Id;
        if (isCredit && (!scope.Modules.HasFlag(ShopModules.SupplierPayables) || credit.IsChecked != true || supplier is null))
            throw new ArgumentException("Confirm supplier payable and select an active supplier.");
        if (!string.IsNullOrWhiteSpace(reference.Text) && supplier is null)
            throw new ArgumentException("Select supplier for invoice reference.");
        var quote = SaleSettlement.Calculate(Total, cashAmount, upiAmount, cashAmount, isCredit, upiConfirmed.IsChecked == true);
        if (!ActionFeedback.Confirm(this, "Save purchase " + scope.Currency + " " + Money(Total) +
            "?\nCash: " + Money(cashAmount) + "\nUPI: " + Money(upiAmount) + "\nPayable: " + Money(quote.OutstandingPaise),
            "Confirm purchase")) return;
        var result = await workspace.PostPurchaseAsync(scope, rows.Select(r => r.Input).ToArray(), Total,
            supplier, reference.Text, cashAmount, upiAmount, upiConfirmed.IsChecked == true, isCredit);
        if (Accepted(result) && result.Value is { } pending) await FinishAsync(pending);
        else if (!AccessDenied) status.Text += " Resolve pending purchase before another save.";
    });

    private async Task HistoryAsync()
    {
        if (AccessDenied) return;
        var result = await workspace.ReadPurchaseHistoryAsync(scope);
        if (Accepted(result))
        {
            history.ItemsSource = result.Value.Select(r => new HistoryRow(r)).ToArray();
            historySummary.Text = result.Value.Count == 0 ? "No purchases recorded." : result.Value.Count + " recent purchases";
        }
        else historySummary.Text = "Purchase history unavailable.";
    }
    private async void HistoryClick(object sender, RoutedEventArgs e) => await RunAsync(HistoryAsync);
    private void KeyboardShortcut(object sender, KeyEventArgs e)
    {
        if (busy) return;
        if (e.Key == Key.F2) { search.Focus(); search.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.F8 && tabs.SelectedIndex == 0) { e.Handled = true; SaveClick(sender, e); }
        else if (e.Key == Key.Enter && search.IsKeyboardFocusWithin) { e.Handled = true; SearchClick(sender, e); }
        else if (e.Key == Key.Enter && (quantity.IsKeyboardFocusWithin || rate.IsKeyboardFocusWithin))
        {
            e.Handled = true;
            if (quantity.IsKeyboardFocusWithin) rate.Focus(); else AddClick(sender, e);
        }
        else if (e.Key == Key.Enter && supplierSearch.IsKeyboardFocusWithin) { e.Handled = true; SupplierSearchClick(sender, e); }
    }
    private void CloseClick(object sender, RoutedEventArgs e) { if (!busy) Close(); }

    private sealed record UnitChoice(StagedProductUnit Source)
    { public string Label => Source.UnitCode + " (" + Source.Numerator + "/" + Source.Denominator + ")"; }
    private sealed record SupplierChoice(PartyContact Source)
    { public string Label => Source.Name + " • " + (Source.Phone ?? "No phone") + " • #" + Source.Id; }
    private sealed record PurchaseRow(ReceiptInput Input, string Name, string Unit, decimal Quantity, long AmountPaise)
    { public string Rate => Money(Input.UnitCostPaise ?? 0); public string Amount => Money(AmountPaise); }
    private sealed record HistoryRow(InvoiceListRow Source)
    { public string Number => Source.Number; public string Date => Source.Date; public string Supplier => Source.Customer; public string Total => Money(Source.TotalPaise); }
}
