namespace BusinessLite.WinForms;

internal enum SetupPage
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
    ProductPrice
}

// Page identity is independent of display text.
internal static class SetupNavigation
{
    internal static string Title(SetupPage page) => page switch
    {
        SetupPage.Commission => "Set up your installation",
        SetupPage.DeveloperLogin => "Welcome back",
        SetupPage.OwnerLogin => "Owner sign in",
        SetupPage.OwnerSelection => "Select your business",
        SetupPage.Dashboard => "Owner dashboard",
        SetupPage.BusinessSetup => "New business",
        SetupPage.BusinessModules => "Businesses & modules",
        SetupPage.Licence => "Software licence",
        SetupPage.Products => "Products",
        SetupPage.ProductCreate => "New product",
        SetupPage.ProductPrice => "Edit selling price",
        _ => throw new ArgumentOutOfRangeException(nameof(page))
    };

    internal static bool IsProductPage(SetupPage page) =>
        page is SetupPage.Products or SetupPage.ProductCreate or SetupPage.ProductPrice;
}
