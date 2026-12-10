namespace BusinessLite.Core.Presentation;

using BusinessLite.Core.Setup;

public enum SetupPage
{
    Commission,
    DeveloperLogin,
    OwnerLogin,
    OwnerSelection,
    Dashboard,
    BusinessSetup,
    BusinessModules,
    Licence,
    Products,
    ProductCreate,
    ProductPrice,
    DeveloperDashboard
}

public enum SetupWorkspaceKind
{
    SignedOut,
    Developer,
    OwnerSelection,
    OwnerBusiness
}

// Page identity is independent of display text.
public static class SetupNavigation
{
    public static string Title(SetupPage page) => page switch
    {
        SetupPage.Commission => "Set up your installation",
        SetupPage.DeveloperLogin => "Welcome back",
        SetupPage.OwnerLogin => "Owner sign in",
        SetupPage.OwnerSelection => "Select your business",
        SetupPage.Dashboard => "Owner dashboard",
        SetupPage.DeveloperDashboard => "Installation overview",
        SetupPage.BusinessSetup => "New business",
        SetupPage.BusinessModules => "Businesses & modules",
        SetupPage.Licence => "Software licence",
        SetupPage.Products => "Products",
        SetupPage.ProductCreate => "New product",
        SetupPage.ProductPrice => "Edit selling price",
        _ => throw new ArgumentOutOfRangeException(nameof(page))
    };

    public static bool IsProductPage(SetupPage page) =>
        page is SetupPage.Products or SetupPage.ProductCreate or SetupPage.ProductPrice;

    public static SetupWorkspaceKind WorkspaceKind(bool developerSignedIn, bool ownerMode, bool hasBusiness) =>
        developerSignedIn ? SetupWorkspaceKind.Developer :
        !ownerMode ? SetupWorkspaceKind.SignedOut :
        hasBusiness ? SetupWorkspaceKind.OwnerBusiness : SetupWorkspaceKind.OwnerSelection;

    public static string WorkspaceLabel(bool developerSignedIn, bool ownerMode) =>
        developerSignedIn ? "DEVELOPER WORKSPACE" : ownerMode ? "OWNER WORKSPACE" : "OFFLINE RETAIL SOFTWARE";

    public static string Breadcrumb(SetupPage page, bool developerSignedIn, bool hasBusiness)
    {
        string title = Title(page).ToUpperInvariant();
        return developerSignedIn ? "SETTINGS  /  " + title :
            hasBusiness ? "WORKSPACE  /  " + title : "SECURE LOCAL ACCESS";
    }

    public static string Description(bool developerSignedIn, bool ownerMode, OwnerBusinessPreview? business) =>
        developerSignedIn ? "Configure your installation and business settings." :
        ownerMode ? (business is not null ? business.BusinessName + "  /  " + business.LocationName + "  •  Development"
            : "Owner access • development preview only") :
        "Sign in with your installation-specific developer account.";

    public static string ProfileLabel(ShopProfile value) => value switch
    {
        ShopProfile.BillingOnly => "Billing only",
        ShopProfile.BillingCredit => "Billing + Udhar",
        ShopProfile.BillingPurchase => "Billing + Purchase",
        ShopProfile.BillingInventory => "Billing + Inventory",
        ShopProfile.FullRetail => "Full retail",
        ShopProfile.PurchaseOnly => "Purchase only",
        ShopProfile.InventoryOnly => "Inventory only",
        ShopProfile.ProductOnly => "Product master only",
        ShopProfile.CustomerOnly => "Customer master only",
        ShopProfile.SupplierOnly => "Supplier master only",
        ShopProfile.CashOnly => "Cash only",
        _ => value.ToString()
    };

    public static string ModuleLabel(ShopModules value) => value switch
    {
        ShopModules.Billing => "POS billing",
        ShopModules.SupplierPayables => "Supplier outstanding",
        ShopModules.CustomerCredit => "Customer credit / Udhar",
        ShopModules.SalesReturn => "Sales return",
        ShopModules.PurchaseReturn => "Purchase return",
        ShopModules.CashRegister => "Cash register",
        ShopModules.SalesReports => "Sales reports",
        _ => value.ToString()
    };
}
