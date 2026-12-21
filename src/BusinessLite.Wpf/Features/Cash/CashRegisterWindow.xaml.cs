using System.Globalization;
using System.Windows;
using System.Windows.Controls;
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
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        identity.Text = scope.BusinessName + " / " + scope.LocationName + " • " + scope.Currency;
        amount.TextChanged += (_, _) => ShowDifference();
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

    private string Money(long value) => (scope.Currency == "INR" ? "₹" : scope.Currency + " ") + ProductApplicationService.FormatPrice(value);

    private void ShowDifference()
    {
        differencePreview.Text = "";
        if (!loaded || state is not { IsOpen: true } current ||
            !decimal.TryParse(amount.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) ||
            value < 0 || value > CashRegisterPosting.Maximum / 100m || decimal.Truncate(value * 100m) != value * 100m) return;
        long difference = (long)(value * 100m) - current.Expected;
        differencePreview.Text = difference == 0 ? ShopUi.Text("Cash matches.", "गल्ले का हिसाब सही है।") :
            (difference < 0 ? ShopUi.Text("Cash short: ", "पैसे कम मिले: ") : ShopUi.Text("Extra cash: ", "पैसे ज्यादा मिले: ")) + Money(Math.Abs(difference));
    }

    internal void ShowState(CashRegisterState? next)
    {
        state = next;
        loaded = true;
        bool open = state?.IsOpen == true;
        summary.Text = state is null ? ShopUi.Text("No register session yet.", "गल्ला अभी नहीं खोला गया है।") :
            ShopUi.Text("Register ", "गल्ला ") + "#" + state.Id + " — " + (open ? ShopUi.Text("OPEN", "खुला") : ShopUi.Text("CLOSED", "बंद"));
        openingValue.Text = state is null ? "—" : Money(state.Opening);
        cashInValue.Text = state is null ? "—" : Money(state.CashIn);
        cashOutValue.Text = state is null ? "—" : Money(state.CashOut);
        expectedValue.Text = state is null ? "—" : Money(state.Expected);
        closedDetails.Text = state?.Counted is long counted && state.Difference is long diff
            ? ShopUi.Text("Counted cash: ", "गिने हुए पैसे: ") + Money(counted) +
              ShopUi.Text("\nDifference: ", "\nअंतर: ") + Money(diff) : "";
        manualPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(drawerPanel, open ? 1 : 2);
        moveAmount.Clear();
        reason.Clear();
        amountLabel.Text = open ? ShopUi.Text("Physically counted cash", "गिनकर बताएं कितने नकद पैसे हैं?") : ShopUi.Text("Opening cash", "सुबह गल्ले में कितने पैसे हैं?");
        save.Content = open ? ShopUi.Text("Close register", "गल्ले का हिसाब बंद करें") : ShopUi.Text("Open register", "गल्ला खोलें");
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
            if (result.Succeeded) { ShowState(result.Value); status.Text = ShopUi.Text("Register refreshed. UPI is not physical cash.", "गल्ले का हिसाब अपडेट है। UPI नकद में नहीं जुड़ता।"); }
            else
            {
                summary.Text = "Register unavailable.";
                openingValue.Text = cashInValue.Text = cashOutValue.Text = expectedValue.Text = "—";
                closedDetails.Text = differencePreview.Text = "";
                status.Text = result.Message ?? "Unable to read register.";
            }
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
                status.Text = ShopUi.Text("Cash movement recorded.", "गल्ले का लेनदेन दर्ज हुआ।");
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
                status.Text = updated.IsOpen ? ShopUi.Text("Cash register opened.", "गल्ला खुल गया।") : ShopUi.Text("Cash register closed. Difference recorded.", "गल्ला बंद हुआ। अंतर दर्ज कर लिया गया।");
            }
            else status.Text = (result.Message ?? "Operation not confirmed.") + " Refresh before retrying.";
        }
        finally { Busy(false); if (AccessDenied) Close(); }
    }
}
