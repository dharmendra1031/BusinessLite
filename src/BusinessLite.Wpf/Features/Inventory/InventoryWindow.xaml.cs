using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class InventoryWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private bool busy, hasNext;
    private long cursor;
    private string term = "";
    internal bool AccessDenied { get; private set; }

    internal InventoryWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " • " + scope.Currency;
        openingPanel.IsEnabled = false;
        Loaded += async (_, _) => await RunAsync(async () => { await ResolveAsync(); await LoadAsync(0); });
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private bool Accepted<T>(ProductOperationResult<T> result)
    {
        if (result.Succeeded) return true;
        AccessDenied = result.Error == ProductOperationError.AccessDenied;
        status.Text = result.Message ?? "Inventory operation unavailable.";
        return false;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy || AccessDenied) return;
        busy = true;
        workspacePanel.IsEnabled = false;
        try { await action(); }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
        finally { busy = false; workspacePanel.IsEnabled = true; next.IsEnabled = hasNext; if (AccessDenied) Close(); }
    }

    private void ResetSelection()
    {
        openingPanel.IsEnabled = false;
        selectedName.Text = "Select a product";
        quantity.Clear(); cost.Clear();
        movements.ItemsSource = null;
    }

    private async Task LoadAsync(long after)
    {
        if (AccessDenied) return;
        ResetSelection();
        var result = await workspace.ReadInventoryAsync(scope, term, after);
        if (!Accepted(result)) return;
        var list = result.Value.Take(50).ToArray();
        hasNext = result.Value.Count > 50;
        cursor = list.LastOrDefault()?.Id ?? 0;
        stock.ItemsSource = list.Select(x => new StockDisplay(x)).ToArray();
        stock.SelectedIndex = -1;
        status.Text = list.Length + " products. Select a product to view movements or record opening stock.";
    }

    private async void SearchClick(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    { term = search.Text.Trim(); await LoadAsync(0); });
    private async void NextClick(object sender, RoutedEventArgs e) => await RunAsync(() => LoadAsync(cursor));

    private async void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (busy) return;
        ResetSelection();
        if (stock.SelectedItem is not StockDisplay selected) return;
        await RunAsync(async () =>
        {
            selectedName.Text = selected.Name;
            quantityLabel.Text = "Opening quantity (" + selected.Unit + ")";
            openingPanel.IsEnabled = selected.Source.EpochCount == 0;
            var result = await workspace.ReadInventoryMovementsAsync(scope, selected.Source.Id);
            if (Accepted(result)) movements.ItemsSource = result.Value;
        });
    }

    private static long Parse(string text, int scale, long max)
    {
        if (!decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            || amount < 0 || amount > (decimal)max / scale || amount * scale != decimal.Truncate(amount * scale))
            throw new ArgumentException("Enter a valid quantity or amount.");
        return (long)(amount * scale);
    }

    private async Task<bool> ResolveAsync()
    {
        var result = await workspace.ResolveOpeningAsync(scope);
        if (!Accepted(result)) return false;
        if (result.Value is not { } pending) return true;
        await FinishAsync(pending);
        return false;
    }

    private async Task FinishAsync(PendingOpening pending)
    {
        string message = pending.Receipt is { } receipt
            ? "Opening stock " + receipt.Series + "-" + receipt.Number + " saved."
            : "Pending opening stock was not saved. Review the quantity before trying again.";
        MessageBox.Show(this, message, "Opening stock", MessageBoxButton.OK, MessageBoxImage.Information);
        if (Accepted(await workspace.AcknowledgeOpeningAsync(scope, pending)))
        {
            await LoadAsync(0);
            status.Text = message;
        }
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!await ResolveAsync()) return;
        if (stock.SelectedItem is not StockDisplay row || row.Source.EpochCount != 0)
            throw new ArgumentException("Select a product without an opening stock record.");
        long ticks = Parse(quantity.Text, row.Source.Scale, QuantityConversion.MaximumQuantityTicks);
        if (ticks <= 0) throw new ArgumentException("Enter a positive opening quantity.");
        long? price = string.IsNullOrWhiteSpace(cost.Text) ? null : Parse(cost.Text, 100, 100_000_000_000);
        if (MessageBox.Show(this, "Record " + quantity.Text + " " + row.Unit + " opening stock for " + row.Name +
            "? This is recorded only once and does not create a purchase or payment.", "Confirm opening stock",
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var result = await workspace.PostOpeningAsync(scope,
            new ReceiptInput(row.Source.Id, row.Source.Revision, row.Source.UnitId, ticks, price));
        if (Accepted(result) && result.Value is { } pending) await FinishAsync(pending);
        else if (!AccessDenied) status.Text += " Review pending opening stock before another save.";
    });

    private void KeyboardShortcut(object sender, KeyEventArgs e)
    {
        if (busy) return;
        if (e.Key == Key.F2) { search.Focus(); search.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Enter && search.IsKeyboardFocusWithin) { SearchClick(sender, e); e.Handled = true; }
    }

    private void CloseClick(object sender, RoutedEventArgs e) { if (!busy) Close(); }

    private sealed record StockDisplay(InventoryRow Source)
    {
        public string Name => Source.Name;
        public string Unit => Source.Unit;
        public string State => Source.EpochCount == 0 ? "Not initialized" : Source.EpochCount == 1 ? "Available" : "Review required";
        public string Quantity => Source.Ticks is long ticks ? ((decimal)ticks / Source.Scale).ToString("0.######", CultureInfo.InvariantCulture) : "—";
        public string Value => Source.ValuePaise is long value ? (value / 100m).ToString("0.00", CultureInfo.InvariantCulture) : "—";
    }
}
