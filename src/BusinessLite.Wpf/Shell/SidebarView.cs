using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Sidebar rendering has no access to the database or application workspace.
internal static class SidebarView
{
    internal static void Render(StackPanel navigation,
        SetupPage page, bool developerSignedIn, bool isOwnerMode, OwnerBusinessPreview? preview,
        Button newShop, Button listShops, Button licencePage, Button logout,
        Button productsNav, Button ownerSwitch, Button ownerBack, Button databaseStudio, Button dashboardNav, Button posPreview, Button partiesNav, Button purchaseNav, Button inventoryNav, Button developerDashboardNav, Button cashNav, Button reportsNav, Button ordersNav, Button backupNav)
    {
        bool signedOutPage = page is SetupPage.Commission or SetupPage.DeveloperLogin or SetupPage.OwnerLogin;
        var kind = signedOutPage ? SetupWorkspaceKind.SignedOut :
            SetupNavigation.WorkspaceKind(developerSignedIn, isOwnerMode, preview is not null);
        navigation.Children.Add(Copy("BusinessLite", 29, Brushes.White, true));
        if (kind is SetupWorkspaceKind.OwnerBusiness or SetupWorkspaceKind.OwnerSelection)
        {
            var template = (DataTemplate)navigation.FindResource("ShopActionTemplate");
            // Existing native controls and commands are reused, not duplicated.
            ShopUi.Action(dashboardNav, "Home", "मुख्य पेज", "\uE80F", template);
            ShopUi.Action(posPreview, "New bill", "नया बिल", "\uE7BF", template);
            ShopUi.Action(ordersNav, "Old bills", "पुराने बिल", "\uE8A5", template);
            ShopUi.Action(purchaseNav, "Buy stock", "माल खरीदें", "\uE7B8", template);
            ShopUi.Action(inventoryNav, "Stock", "बचा हुआ माल", "\uE7B8", template);
            ShopUi.Action(cashNav, "Cash drawer", "गल्ला", "\uE8C7", template);
            ShopUi.Action(reportsNav, "Reports", "हिसाब देखें", "\uE9D2", template);
            ShopUi.Action(productsNav, "Products", "सामान", "\uE8B7", template);
            ShopUi.Action(partiesNav, "Customers / suppliers", "ग्राहक / सप्लायर", "\uE716", template);
            ShopUi.Action(backupNav, "Backup & restore", "डेटा की कॉपी", "\uE74E", template);
            ShopUi.Action(ownerSwitch, "Switch shop", "दुकान बदलें", "\uE8AB", template);
            ShopUi.Action(ownerBack, "Sign out", "बाहर निकलें", "\uE8AC", template);
        }
        if (developerSignedIn || page is SetupPage.Commission or SetupPage.DeveloperLogin)
        {
            var edition = Copy("WPF edition", 14, ThemePalette.Get("Edition"), true);
            edition.Name = "FrameworkLabel"; edition.Margin = new Thickness(0, 2, 0, 8); navigation.Children.Add(edition);
        }
        var subtitle = Copy(SetupNavigation.WorkspaceLabel(developerSignedIn, isOwnerMode && !signedOutPage), 12, ThemePalette.Get("Line"), true);
        subtitle.Margin = new Thickness(0, 5, 0, 16); navigation.Children.Add(subtitle);
        if (kind == SetupWorkspaceKind.Developer)
        {
            NavButton(navigation, developerDashboardNav, page == SetupPage.DeveloperDashboard);
            NavButton(navigation, newShop, page == SetupPage.BusinessSetup); NavButton(navigation, listShops, page == SetupPage.BusinessModules);
            NavButton(navigation, licencePage, page == SetupPage.Licence);
            NavButton(navigation, databaseStudio, false); NavButton(navigation, logout, false);
            var local = Copy("LOCAL INSTALLATION\nDevelopment build", 12, ThemePalette.Get("Line"));
            local.Margin = new Thickness(0, 26, 0, 0); navigation.Children.Add(local);
        }
        else if (kind is SetupWorkspaceKind.OwnerBusiness or SetupWorkspaceKind.OwnerSelection)
        {
            if (kind == SetupWorkspaceKind.OwnerBusiness && preview is not null)
            {
                var identity = new Border
                {
                    Background = ThemePalette.Get("Identity"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12),
                    Margin = new Thickness(0, 0, 0, 14),
                    Child = Copy(preview.BusinessName + "\n" + preview.LocationName, 14, Brushes.White, true)
                };
                navigation.Children.Add(identity);
                NavButton(navigation, dashboardNav, page == SetupPage.Dashboard);
                if ((preview.Modules & (ShopModules.Billing | ShopModules.Purchase | ShopModules.Inventory | ShopModules.CashRegister)) != 0)
                    Section(navigation, ShopUi.Text("DAILY WORK", "रोज का काम"));
                if (preview.Modules.HasFlag(ShopModules.Billing))
                {
                    NavButton(navigation, posPreview, false);
                    if (preview.InstallationSetupComplete && preview.BusinessSetupComplete)
                        NavButton(navigation, ordersNav, false);
                }
                if (preview.Modules.HasFlag(ShopModules.Purchase))
                    NavButton(navigation, purchaseNav, false);
                if (preview.Modules.HasFlag(ShopModules.Inventory))
                    NavButton(navigation, inventoryNav, false);
                if (preview.Modules.HasFlag(ShopModules.CashRegister))
                    NavButton(navigation, cashNav, false);
                if (preview.Modules.HasFlag(ShopModules.SalesReports))
                    NavButton(navigation, reportsNav, false);
                Section(navigation, ShopUi.Text("MASTERS", "सामान और लोग"));
                NavButton(navigation, productsNav, SetupNavigation.IsProductPage(page));
                if ((preview.Modules & (ShopModules.Customer | ShopModules.Supplier)) != 0)
                    NavButton(navigation, partiesNav, false);
                Section(navigation, ShopUi.Text("ACCOUNT", "दुकान की सेटिंग"));
                if (preview.InstallationSetupComplete && preview.BusinessSetupComplete)
                    NavButton(navigation, backupNav, false);
                NavButton(navigation, ownerSwitch, false);
            }
            NavButton(navigation, ownerBack, false);
        }
        else
        {
            var intro = Copy("Your business.\nYour data.\nAlways local.", 28, Brushes.White, true);
            intro.Margin = new Thickness(0, 32, 0, 18); navigation.Children.Add(intro);
            navigation.Children.Add(Copy("Private, offline Windows workspace", 14, ThemePalette.Get("Line")));
        }
    }

    private static TextBlock Copy(string text, double size, Brush color, bool bold = false) =>
        new()
        {
            Text = text,
            FontSize = size,
            Foreground = color,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };

    private static void Section(StackPanel navigation, string title)
    {
        var label = Copy(title, 11, ThemePalette.Get("Line"), true);
        label.Margin = new Thickness(8, 12, 0, 4);
        navigation.Children.Add(label);
    }

    private static void NavButton(StackPanel navigation, Button button, bool selected)
    {
        button.Background = selected ? ThemePalette.Get("Selected") : ThemePalette.Get("Navy");
        button.Foreground = Brushes.White; button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 2, 0, 2);
        button.Padding = new Thickness(12, 6, 8, 6);
        button.MinHeight = button.Tag is string ? 44 : 34;
        button.BorderThickness = new Thickness(selected ? 1 : 0);
        button.BorderBrush = ThemePalette.Get("Line");
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        navigation.Children.Add(button);
    }
}
