using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Non-secret setup draft; credentials are supplied only to the protected operation.
internal sealed class BusinessSetupViewModel : ObservableViewModel
{
    private string businessName = "";
    private string? businessType;
    private string ownerUsername = "";
    private string ownerName = "";
    private bool existingOwner;
    private ShopModules selectedModules;

    public IReadOnlyList<string> BusinessTypes { get; } =
    [
        ShopUi.Text("Kirana / Grocery", "किराना"), ShopUi.Text("Mobile Shop", "मोबाइल"),
        ShopUi.Text("Garments", "कपड़े"), ShopUi.Text("Electronics", "इलेक्ट्रॉनिक्स"),
        ShopUi.Text("Hardware", "हार्डवेयर"), ShopUi.Text("Cosmetics", "कॉस्मेटिक्स"),
        ShopUi.Text("Stationery", "स्टेशनरी"), ShopUi.Text("Footwear", "जूते"),
        ShopUi.Text("General Store", "जनरल स्टोर"), ShopUi.Text("Sweet Shop", "हलवाई"),
        ShopUi.Text("Other", "अन्य")
    ];
    public string BusinessName { get => businessName; set => SetField(ref businessName, value); }
    public string? BusinessType { get => businessType; set => SetField(ref businessType, value); }
    public string OwnerUsername { get => ownerUsername; set => SetField(ref ownerUsername, value); }
    public string OwnerName { get => ownerName; set => SetField(ref ownerName, value); }
    public bool ExistingOwner { get => existingOwner; set => SetField(ref existingOwner, value); }
    public ShopModules SelectedModules { get => selectedModules; set => SetField(ref selectedModules, value); }

    internal void ResetDraft()
    {
        BusinessName = "";
        BusinessType = null;
        OwnerUsername = "";
        OwnerName = "";
        ExistingOwner = false;
        SelectedModules = ShopModules.None;
    }

}
