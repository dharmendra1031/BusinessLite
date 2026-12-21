using System.IO;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal static class InvoiceCashLayoutSmoke
{
    internal static async Task VerifyAsync(Window owner, DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        string? root = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if (string.IsNullOrWhiteSpace(root)) return;
        bool originalHindi = ShopUi.Hindi;
        ShopUi.SelectLanguage(true);
        try
        {
            // Synthetic display data only. CaptureAsync detaches the XAML so
            // actual invoice queries, printer enumeration and cash writes cannot run.
            var history = new InvoiceHistoryWindow(workspace, scope with { Modules = scope.Modules | ShopModules.CustomerCredit });
            var register = (DataGrid)history.FindName("register");
            register.ItemsSource = new[]
            {
                new { Number = "S-105", Date = "21-12-2026", Customer = "नमूना ग्राहक", Total = "195.00", Received = "195.00", Balance = "0.00", PaymentStatus = "Cash" },
                new { Number = "S-104", Date = "21-12-2026", Customer = "नमूना ग्राहक", Total = "450.00", Received = "200.00", Balance = "250.00", PaymentStatus = "Partial" }
            };
            register.SelectedIndex = 0;
            var number = (TextBlock)history.FindName("selectedNumber");
            var amount = (TextBlock)history.FindName("selectedAmount");
            number.GetBindingExpression(TextBlock.TextProperty)?.UpdateTarget();
            amount.GetBindingExpression(TextBlock.TextProperty)?.UpdateTarget();
            if (number.Text != "S-105" || amount.Text != "195.00")
                throw new InvalidOperationException("Selected invoice identity or amount not displayed.");
            SetText(history, "count", "2");
            SetText(history, "total", "645.00");
            SetText(history, "received", "395.00");
            SetText(history, "balance", "250.00");
            await InventoryPartyLayoutSmoke.CaptureAsync(owner, history, Path.Combine(root, "invoice-history"), [register],
                Elements(history, "viewOrder", "collectPayment", "print", "export", "closeHistory"),
                Elements(history, "search", "paymentFilter", "fromDate", "toDate", "paper", "printerSettings"));

            foreach (bool open in new[] { true, false })
            {
                var cash = new CashRegisterWindow(workspace, scope with { Modules = scope.Modules | ShopModules.CashRegister });
                cash.ShowState(new CashRegisterState(1, open, 100000, 720000, 40000, open ? null : 780000));
                if (open) ((TextBox)cash.FindName("amount")).Text = "7800";
                SetText(cash, "status", "गल्ले का हिसाब अपडेट है। UPI नकद में नहीं जुड़ता।");
                string expected = (scope.Currency == "INR" ? "₹" : scope.Currency + " ") + ProductApplicationService.FormatPrice(780000);
                if (((TextBlock)cash.FindName("expectedValue")).Text != expected)
                    throw new InvalidOperationException("Cash summary does not display expected drawer cash.");
                await InventoryPartyLayoutSmoke.CaptureAsync(owner, cash, Path.Combine(root, open ? "cash-open" : "cash-closed"), [],
                    open ? Elements(cash, "save", "refresh", "cashIn", "cashOut") : Elements(cash, "save", "refresh"),
                    open ? Elements(cash, "amount", "moveAmount", "reason", "expectedValue") : Elements(cash, "amount", "closedDetails", "expectedValue"));
            }
        }
        finally { ShopUi.SelectLanguage(originalHindi); }
    }

    private static FrameworkElement[] Elements(Window window, params string[] names) =>
        names.Select(name => (FrameworkElement)window.FindName(name)).ToArray();

    private static void SetText(Window window, string name, string text) =>
        ((TextBlock)window.FindName(name)).Text = text;
}
