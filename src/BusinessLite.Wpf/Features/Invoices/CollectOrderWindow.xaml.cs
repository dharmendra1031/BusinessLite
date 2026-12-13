using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class CollectOrderWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private readonly OrderCollectionState state;
    private readonly string key = Guid.NewGuid().ToString("N");
    private bool busy, attempted;
    internal bool AccessDenied { get; private set; }

    internal CollectOrderWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope, OrderCollectionState state)
    {
        this.workspace = workspace;
        this.scope = scope;
        this.state = state;
        InitializeComponent();
        heading.Text = "Invoice " + state.Number;
        balance.Text = "Outstanding: " + state.Currency + " " + ProductApplicationService.FormatPrice(state.Balance);
        amount.Text = ProductApplicationService.FormatPrice(state.Balance);
        if (scope.Modules.HasFlag(ShopModules.CashRegister))
        {
            ((ComboBoxItem)method.Items[0]).IsEnabled = false;
            method.SelectedIndex = 1;
            status.Text = "Cash collection is unavailable until cash-register integration is completed.";
        }
        Loaded += (_, _) => { amount.Focus(); amount.SelectAll(); };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        string mode = (method.SelectedItem as ComboBoxItem)?.Content as string ?? "";
        if (!decimal.TryParse(amount.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            || value <= 0 || value > state.Balance / 100m || decimal.Truncate(value * 100m) != value * 100m
            || received.IsChecked != true || mode is not ("Cash" or "UPI"))
        { status.Text = "Enter a positive amount within outstanding (maximum two decimals) and confirm receipt."; return; }
        long paise = (long)(value * 100m);
        busy = true;
        attempted = true;
        amount.IsEnabled = method.IsEnabled = received.IsEnabled = save.IsEnabled = cancel.IsEnabled = false;
        status.Text = "Saving payment...";
        bool done = false;
        try
        {
            var result = await workspace.CollectOrderPaymentAsync(scope, state.PartyId, state.DocumentId, key,
                paise, state.Balance, mode, mode == "UPI");
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            done = result.Succeeded && result.Value is not null;
            if (!done) status.Text = (result.Message ?? "Payment not confirmed.") +
                " Retry uses the same request. Or close and reconcile the updated invoice before collecting again.";
        }
        finally
        {
            busy = false;
            save.IsEnabled = cancel.IsEnabled = true;
            if (attempted) save.Content = "Retry same request";
        }
        if (done) DialogResult = true;
        else if (AccessDenied) Close();
    }
}
