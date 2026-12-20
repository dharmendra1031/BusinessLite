using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;

namespace BusinessLite.Wpf;

// Renders only an already authorized business snapshot.
internal sealed partial class DashboardView : UserControl
{
    private DevelopmentWorkspace? workspace;
    private OwnerBusinessPreview? scope;
    private bool reading;

    public DashboardView()
    {
        InitializeComponent();
    }

    internal DashboardView(OwnerBusinessPreview selected, Button billing, Button purchase, Button inventory,
        Button parties, Button products, Button orders, Button cash, Button reports, DevelopmentWorkspace workspace) : this()
    {
        this.workspace = workspace;
        scope = selected;
        DataContext = new DashboardViewModel(selected);
        bool completed = selected.InstallationSetupComplete && selected.BusinessSetupComplete;
        dailyTitle.Text = ShopUi.Text("Daily work", "रोज का काम");
        dailyDescription.Text = ShopUi.Text("Choose what you want to do.", "जो काम करना है, उसका बटन दबाएं।");
        technicalIdentity.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
        modulesCard.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
        if (selected.Modules.HasFlag(ShopModules.Billing))
            AddAction(completed ? "New bill" : "Billing preview", completed ? "नया बिल" : "बिल का अभ्यास", "\uE7BF", billing, true);
        if (selected.Modules.HasFlag(ShopModules.Purchase))
            AddAction("New purchase", "माल खरीदें", "\uE7B8", purchase, completed);
        if (selected.Modules.HasFlag(ShopModules.Inventory))
            AddAction("View stock", "बचा हुआ माल", "\uE7B8", inventory, completed);
        AddAction("Products", "सामान", "\uE8B7", products, true);
        if ((selected.Modules & (ShopModules.Customer | ShopModules.Supplier)) != 0)
            AddAction("Customers / suppliers", "ग्राहक / सप्लायर", "\uE716", parties, true);
        if (completed && selected.Modules.HasFlag(ShopModules.Billing))
            AddAction("Old bills / returns", "पुराने बिल / वापसी", "\uE81C", orders, true);
        if (completed && selected.Modules.HasFlag(ShopModules.CashRegister))
            AddAction("Cash register", "गल्ले का हिसाब", "\uE8C7", cash, true);
        if (completed && selected.Modules.HasFlag(ShopModules.SalesReports))
            AddAction("Reports", "दुकान का हिसाब", "\uE9D9", reports, true);
        if (completed && selected.Modules.HasFlag(ShopModules.Billing | ShopModules.SalesReports))
        {
            dailySalesCard.Visibility = Visibility.Visible;
            Loaded += async (_, _) => await RefreshDailyAsync();
        }
    }

    private void AddAction(string label, string hindi, string glyph, Button source, bool enabled)
    {
        var action = new Button
        {
            Content = label,
            Style = (Style)FindResource("CommonPrimaryButton"),
            Margin = new Thickness(0, 0, 8, 8),
            IsEnabled = enabled
        };
        // Resolve the shared template from the view before attaching the button.
        action.Content = ShopUi.Text(label, hindi);
        action.Tag = glyph;
        action.ContentTemplate = (DataTemplate)FindResource("ShopActionTemplate");
        action.MinHeight = 56;
        action.MinWidth = 148;
        action.FontSize = 16;
        System.Windows.Automation.AutomationProperties.SetName(action, (string)action.Content);
        if (source.Command is not null)
        {
            action.Command = source.Command;
            action.CommandParameter = source.CommandParameter;
        }
        else
        {
            action.Click += async (_, _) =>
            {
                if (!source.IsEnabled) return;
                source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, source));
                if (dailySalesCard.Visibility == Visibility.Visible) await RefreshDailyAsync();
            };
        }
        quickActions.Children.Add(action);
    }

    private async void RefreshDailyClick(object sender, RoutedEventArgs e) => await RefreshDailyAsync();

    private async Task RefreshDailyAsync()
    {
        if (reading || !IsLoaded || workspace is not { } currentWorkspace || scope is not { } selected ||
            !currentWorkspace.HasProductScope || currentWorkspace.SelectedBusiness != selected) return;
        reading = true;
        refreshDaily.IsEnabled = false;
        todaySales.Text = todayBills.Text = todayCash.Text = todayUpi.Text = "—";
        dailyDate.Text = "";
        dailyStatus.Text = ShopUi.Text("Reading today's figures...", "आज का हिसाब पढ़ रहे हैं...");
        try
        {
            var date = DateOnly.FromDateTime(DateTime.UtcNow);
            var result = await currentWorkspace.ReadEssentialSalesReportAsync(selected, date, date, ReportSection.Sales);
            if (!IsLoaded || currentWorkspace.SelectedBusiness != selected) return;
            if (result.Succeeded && result.Value is { } first && first.BusinessToday != date)
            {
                date = first.BusinessToday;
                result = await currentWorkspace.ReadEssentialSalesReportAsync(selected, date, date, ReportSection.Sales);
            }
            if (!IsLoaded || currentWorkspace.SelectedBusiness != selected) return;
            if (!result.Succeeded || result.Value is not { } report || report.Days.Count != 1 ||
                report.Days[0].Day != report.BusinessToday)
            {
                dailyStatus.Text = ShopUi.Text("Today's figures unavailable. Refresh or open Reports.", "आज का हिसाब नहीं दिख सका। फिर देखें या रिपोर्ट खोलें।");
                return;
            }
            var day = report.Days[0];
            string Money(long amount) => (selected.Currency == "INR" ? "₹" : selected.Currency + " ") + ProductApplicationService.FormatPrice(amount);
            dailyDate.Text = report.BusinessToday.ToString("dd-MM-yyyy", System.Globalization.CultureInfo.InvariantCulture);
            todaySales.Text = Money(day.NetSales);
            todayBills.Text = day.Invoices.ToString(System.Globalization.CultureInfo.InvariantCulture);
            todayCash.Text = Money(checked(day.CashSales + day.CashCollections - day.CashRefunds));
            todayUpi.Text = Money(checked(day.UpiSales + day.UpiCollections - day.UpiRefunds));
            dailyStatus.Text = ShopUi.Text("Receipts include old debt collections and refunds; not the cash drawer balance.",
                "प्राप्ति में पुराने उधार की वसूली और वापसी शामिल हैं। यह गल्ले में मौजूद रकम नहीं है।");
        }
        catch (InvalidOperationException)
        {
            dailyStatus.Text = ShopUi.Text("Today's figures unavailable.", "आज का हिसाब नहीं दिख सका।");
        }
        catch (OverflowException)
        {
            todaySales.Text = todayBills.Text = todayCash.Text = todayUpi.Text = "—";
            dailyStatus.Text = ShopUi.Text("Figures exceed supported limits. Review Reports.", "रकम की सीमा से अधिक है। रिपोर्ट जांचें।");
        }
        finally
        {
            reading = false;
            refreshDaily.IsEnabled = true;
        }
    }

    internal void ResizeFor(StackPanel body)
    {
        double width = NativeLayout.FitWidth(body, 1100);
        businessCard.Width = quickCard.Width = modulesCard.Width = dailySalesCard.Width = width;
        // One horizontal summary row on desktop; keep two columns on a small screen.
        dailyMetrics.Columns = width >= 830 ? 4 : width >= 450 ? 2 : 1;
        quickActions.Columns = width >= 730 ? 3 : width >= 390 ? 2 : 1;
    }
}
