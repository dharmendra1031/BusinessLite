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
        Loaded += async (_, _) =>
        {
            await RunAsync(async () =>
            {
                await ResolveAsync();
                if (!AccessDenied) await ResolveAdjustmentAsync();
                await LoadAsync(0);
            });
            if (!AccessDenied) search.Focus();
        };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private bool Accepted<T>(ProductOperationResult<T> result)
    {
        if (result.Succeeded) return true;
        AccessDenied = result.Error == ProductOperationError.AccessDenied;
        status.Text = result.Message ?? ShopUi.Text("Inventory operation unavailable.", "माल का हिसाब अभी नहीं दिख सका।");
        return false;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy || AccessDenied) return;
        busy = true;
        workspacePanel.IsEnabled = false;
        await ActionFeedback.RunWorkspaceActionAsync(action, error => status.Text = error,
            () => { busy = false; workspacePanel.IsEnabled = true; next.IsEnabled = hasNext; if (AccessDenied) Close(); });
    }

    private void ResetSelection()
    {
        openingPanel.IsEnabled = false;
        selectedName.Text = ShopUi.Text("Select a product", "सामान चुनें");
        quantity.Clear(); cost.Clear(); reason.Clear();
        reasonPanel.Visibility = Visibility.Collapsed;
        costLabel.Visibility = cost.Visibility = Visibility.Visible;
        difference.Text = "";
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
        status.Text = list.Length == 0 ? ShopUi.Text("No matching products.", "सामान नहीं मिला।") :
            list.Length + ShopUi.Text(" products. Select a product to view movements or enter actual stock.", " सामान मिले। हिसाब देखने या गिनती भरने के लिए सामान चुनें।");
    }

    private async void SearchClick(object sender, RoutedEventArgs e)
    {
        if (busy || AccessDenied) return;
        await RunAsync(async () =>
        {
            term = search.Text.Trim();
            await LoadAsync(0);
        });
        if (!AccessDenied && stock.Items.Count == 1) stock.SelectedIndex = 0;
    }
    private async void NextClick(object sender, RoutedEventArgs e) => await RunAsync(() => LoadAsync(cursor));

    private async void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (busy) return;
        ResetSelection();
        if (stock.SelectedItem is not StockDisplay selected) return;
        await RunAsync(async () =>
        {
            selectedName.Text = selected.Name;
            bool count = selected.Source.EpochCount == 1;
            quantityLabel.Text = (count ? ShopUi.Text("Physical quantity (", "गिनकर मिली मात्रा (") : ShopUi.Text("Opening quantity (", "शुरू का माल (")) + selected.Unit + ")";
            openingPanel.IsEnabled = selected.Source.EpochCount <= 1;
            reasonPanel.Visibility = Visibility.Collapsed;
            save.Content = count ? ShopUi.Text("Save stock count", "गिनती सेव करें") : ShopUi.Text("Save opening stock", "शुरू का माल सेव करें");
            costLabel.Text = count ? ShopUi.Text("Cost of added units (optional; blank uses existing average if known)", "बढ़े हुए माल की लागत प्रति इकाई (खाली छोड़ने पर उपलब्ध औसत लागत)") :
                ShopUi.Text("Purchase cost per base unit (optional)", "एक इकाई की खरीद लागत (जरूरी नहीं)");
            quantity.Text = "";
            UpdateDifference();
            var result = await workspace.ReadInventoryMovementsAsync(scope, selected.Source.Id);
            if (Accepted(result)) movements.ItemsSource = result.Value;
        });
        if (!AccessDenied && openingPanel.IsEnabled) PageElements.FocusAndSelect(quantity);
    }

    private void CountChanged(object sender, TextChangedEventArgs e)
    {
        if (difference is not null && cost is not null && costLabel is not null && reasonPanel is not null && stock is not null)
            UpdateDifference();
    }

    private void UpdateDifference()
    {
        if (stock.SelectedItem is not StockDisplay row || row.Source.Ticks is not long before)
        {
            difference.Text = ShopUi.Text("Enter opening quantity.", "शुरू में मौजूद माल की मात्रा भरें।");
            reasonPanel.Visibility = Visibility.Collapsed;
            costLabel.Visibility = cost.Visibility = Visibility.Visible;
            cost.IsEnabled = true;
            return;
        }
        difference.Text = ShopUi.Text("System stock: ", "सॉफ्टवेयर में बचा माल: ") + row.Quantity + " " + row.Unit;
        reasonPanel.Visibility = Visibility.Collapsed;
        costLabel.Visibility = cost.Visibility = Visibility.Collapsed;
        cost.IsEnabled = false;
        if (string.IsNullOrWhiteSpace(quantity.Text))
        {
            difference.Text += ShopUi.Text("\nEnter the actual counted quantity.", "\nगिनकर मिली मात्रा भरें।");
            return;
        }
        try
        {
            long counted = QuantityConversion.ParseScaled(quantity.Text, row.Source.Scale, QuantityConversion.MaximumQuantityTicks);
            long delta = counted - before;
            difference.Text += ShopUi.Text("\nDifference: ", "\nअंतर: ") +
                ((decimal)delta / row.Source.Scale).ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture) +
                " " + row.Unit;
            if (delta == 0) difference.Text += ShopUi.Text(" • Stock matches", " • हिसाब सही है");
            reasonPanel.Visibility = delta == 0 ? Visibility.Collapsed : Visibility.Visible;
            costLabel.Visibility = cost.Visibility = delta > 0 ? Visibility.Visible : Visibility.Collapsed;
            cost.IsEnabled = delta > 0;
            if (delta <= 0) cost.Clear();
        }
        catch (ArgumentException) { difference.Text += ShopUi.Text("\nEnter a valid physical quantity.", "\nसही मात्रा भरें।"); }
    }

    private async Task<bool> ResolveAdjustmentAsync()
    {
        var result = await workspace.ResolveAdjustmentAsync(scope);
        if (!Accepted(result)) return false;
        if (result.Value is not { } pending) return true;
        await FinishAdjustmentAsync(pending);
        return false;
    }

    private async Task FinishAdjustmentAsync(PendingAdjustment pending)
    {
        string message = pending.Receipt is { } receipt
            ? "Stock adjustment " + receipt.Series + "-" + receipt.Number + " saved."
            : "Pending adjustment was not saved. Refresh stock and recount.";
        ActionFeedback.Notify(this, message, ShopUi.Text("Stock count", "माल की गिनती"), pending.Receipt is not null);
        if (Accepted(await workspace.AcknowledgeAdjustmentAsync(scope, pending)))
        {
            await LoadAsync(0);
            status.Text = message;
        }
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
        ActionFeedback.Notify(this, message, ShopUi.Text("Opening stock", "शुरू का माल"), pending.Receipt is not null);
        if (Accepted(await workspace.AcknowledgeOpeningAsync(scope, pending)))
        {
            await LoadAsync(0);
            status.Text = message;
        }
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!await ResolveAsync() || !await ResolveAdjustmentAsync()) return;
        if (stock.SelectedItem is not StockDisplay row || row.Source.EpochCount > 1)
            throw new ArgumentException(ShopUi.Text("Select a product with a valid stock record.", "सही माल रिकॉर्ड वाला सामान चुनें।"));
        long ticks = QuantityConversion.ParseScaled(quantity.Text, row.Source.Scale, QuantityConversion.MaximumQuantityTicks);
        if (row.Source.EpochCount == 1)
        {
            if (row.Source.Ticks == ticks) { status.Text = ShopUi.Text("Physical count matches system stock. No adjustment needed.", "माल का हिसाब सही है। बदलाव की जरूरत नहीं।"); return; }
            if (reason.Text.Trim().Length < 3) throw new ArgumentException(ShopUi.Text("Enter the reason for the difference.", "अंतर का कारण भरें।"));
            long? addedCost = ticks > row.Source.Ticks && !string.IsNullOrWhiteSpace(cost.Text)
                ? QuantityConversion.ParseScaled(cost.Text, 100, 100_000_000_000) : null;
            if (!ActionFeedback.Confirm(this, difference.Text + "\nReason: " + reason.Text.Trim() +
                "\nSave this stock adjustment? No payment will be created.", ShopUi.Text("Confirm stock count", "माल की गिनती की पुष्टि"))) return;
            var adjusted = await workspace.PostAdjustmentAsync(scope, row.Source, ticks, reason.Text, addedCost);
            if (Accepted(adjusted) && adjusted.Value is { } adjustment) await FinishAdjustmentAsync(adjustment);
            else if (!AccessDenied) status.Text += " Refresh and check the count before retrying.";
            return;
        }
        if (ticks <= 0) throw new ArgumentException(ShopUi.Text("Enter a positive opening quantity.", "शुरू के माल की मात्रा शून्य से अधिक भरें।"));
        long? price = string.IsNullOrWhiteSpace(cost.Text) ? null : QuantityConversion.ParseScaled(cost.Text, 100, 100_000_000_000);
        if (!ActionFeedback.Confirm(this, "Record " + quantity.Text + " " + row.Unit + " opening stock for " + row.Name +
            "? This is recorded only once and does not create a purchase or payment.", ShopUi.Text("Confirm opening stock", "शुरू के माल की पुष्टि"))) return;
        var result = await workspace.PostOpeningAsync(scope,
            new ReceiptInput(row.Source.Id, row.Source.Revision, row.Source.UnitId, ticks, price));
        if (Accepted(result) && result.Value is { } pending) await FinishAsync(pending);
        else if (!AccessDenied) status.Text += " Review pending opening stock before another save.";
    });

    private void KeyboardShortcut(object sender, KeyEventArgs e)
    {
        if (busy) return;
        if (PageElements.HandleSearchShortcut(e, search)) return;
        if (e.Key == Key.Enter && search.IsKeyboardFocusWithin) { SearchClick(sender, e); e.Handled = true; }
        else if (e.Key == Key.F8 && openingPanel.IsEnabled && stock.SelectedItem is StockDisplay)
        {
            e.Handled = true;
            if (!e.IsRepeat) SaveClick(sender, e);
        }
    }

    private void CloseClick(object sender, RoutedEventArgs e) { if (!busy) Close(); }

    private sealed record StockDisplay(InventoryRow Source)
    {
        public string Name => Source.Name;
        public string Unit => Source.Unit;
        public string State => Source.EpochCount == 0 ? ShopUi.Text("Not initialized", "शुरू का माल नहीं भरा") : Source.EpochCount == 1 ? ShopUi.Text("Available", "हिसाब चालू") : ShopUi.Text("Review required", "जांच जरूरी");
        public string Quantity => Source.Ticks is long ticks ? QuantityConversion.FormatQuantity((decimal)ticks / Source.Scale) : "—";
        public string Value => Source.ValuePaise is long value ? ProductApplicationService.FormatPrice(value) : "—";
    }
}
