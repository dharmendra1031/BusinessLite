using System.Globalization;
using System.Windows;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class CashRegisterWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private CashRegisterState? state;
    private bool busy, loaded;
    internal bool AccessDenied { get; private set; }

    internal CashRegisterWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " • " + scope.Currency;
        Loaded += async (_, _) => await RefreshAsync();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private void Busy(bool value)
    {
        busy = value;
        refresh.IsEnabled = !value;
        save.IsEnabled = amount.IsEnabled = !value && loaded;
        manualPanel.IsEnabled = !value && loaded && state?.IsOpen == true;
    }

    private string Money(long value) => scope.Currency + " " + ProductApplicationService.FormatPrice(value);

    private void ShowState(CashRegisterState? next)
    {
        state = next;
        loaded = true;
        bool open = state?.IsOpen == true;
        summary.Text = state is null ? "No register session yet." :
            $"Session #{state.Id} — {(open ? "OPEN" : "CLOSED")}\nOpening cash: {Money(state.Opening)}\nCash in: {Money(state.CashIn)}\nCash out: {Money(state.CashOut)}\nExpected cash: {Money(state.Expected)}" +
            (state.Counted is long counted && state.Difference is long diff ? $"\nCounted cash: {Money(counted)}\nDifference (counted − expected): {Money(diff)}" : "");
        manualPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        moveAmount.Clear();
        reason.Clear();
        amountLabel.Text = open ? "Physically counted cash" : "Opening cash";
        save.Content = open ? "Close register" : "Open register";
        amount.Clear();
        amount.Focus();
    }

    private async Task RefreshAsync()
    {
        if (busy) return;
        loaded = false;
        Busy(true);
        try
        {
            var result = await workspace.ReadCashRegisterAsync(scope);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (result.Succeeded) { ShowState(result.Value); status.Text = "Register refreshed. UPI is not physical cash."; }
            else { summary.Text = "Register unavailable."; status.Text = result.Message ?? "Unable to read register."; }
        }
        finally { Busy(false); if (AccessDenied) Close(); }
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void CashInClick(object sender, RoutedEventArgs e) => await MoveAsync(true);
    private async void CashOutClick(object sender, RoutedEventArgs e) => await MoveAsync(false);

    private async Task MoveAsync(bool incoming)
    {
        if (busy || !loaded || state is not { IsOpen: true } current) return;
        string memo = reason.Text.Trim();
        if (!decimal.TryParse(moveAmount.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
            value <= 0 || value > CashRegisterPosting.Maximum / 100m || decimal.Truncate(value * 100m) != value * 100m ||
            memo.Length is < 1 or > 200)
        { status.Text = "Enter a positive cash amount (maximum two decimals) and a reason."; return; }
        long paise = (long)(value * 100m);
        if (!ActionFeedback.Confirm(this, (incoming ? "Record cash in " : "Record cash out ") + Money(paise) +
            "? This does not settle any invoice.", "Confirm cash movement")) return;
        loaded = false;
        Busy(true);
        try
        {
            var result = await workspace.MoveCashAsync(scope, current.Id, current.Expected, Guid.NewGuid().ToString("N"),
                paise, incoming, memo);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (result.Succeeded && result.Value is { } updated)
            {
                ShowState(updated);
                status.Text = "Cash movement recorded.";
            }
            else status.Text = (result.Message ?? "Cash movement not confirmed.") + " Refresh and reconcile before retrying.";
        }
        finally { Busy(false); if (AccessDenied) Close(); }
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (busy || !loaded) return;
        if (!decimal.TryParse(amount.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
            value < 0 || value > CashRegisterPosting.Maximum / 100m || decimal.Truncate(value * 100m) != value * 100m)
        { status.Text = "Enter a valid nonnegative cash amount (maximum two decimals)."; return; }
        long paise = (long)(value * 100m);
        var current = state;
        if (!ActionFeedback.Confirm(this, current?.IsOpen == true
            ? "Close register with counted cash " + Money(paise) + "?"
            : "Open register with " + Money(paise) + "?", "Confirm cash register")) return;
        loaded = false;
        Busy(true);
        try
        {
            var result = current?.IsOpen == true
                ? await workspace.CloseCashRegisterAsync(scope, current.Id, current.Expected, paise)
                : await workspace.OpenCashRegisterAsync(scope, paise);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (result.Succeeded && result.Value is { } updated)
            {
                ShowState(updated);
                status.Text = updated.IsOpen ? "Cash register opened." : "Cash register closed. Difference recorded.";
            }
            else status.Text = (result.Message ?? "Operation not confirmed.") + " Refresh before retrying.";
        }
        finally { Busy(false); if (AccessDenied) Close(); }
    }
}
