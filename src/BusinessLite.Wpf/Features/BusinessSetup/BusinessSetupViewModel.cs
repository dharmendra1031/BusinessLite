using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Non-secret setup draft; credentials are supplied only to the protected operation.
internal sealed class BusinessSetupViewModel : ObservableViewModel
{
    private string businessName = "";
    private string businessType = "";
    private string ownerUsername = "";
    private string ownerName = "";
    private ShopProfile? selectedProfile = Enum.GetValues<ShopProfile>()[0];
    private bool existingOwner;

    public IReadOnlyList<ShopProfile> Profiles { get; } = Enum.GetValues<ShopProfile>();
    public string BusinessName { get => businessName; set => SetField(ref businessName, value); }
    public string BusinessType { get => businessType; set => SetField(ref businessType, value); }
    public string OwnerUsername { get => ownerUsername; set => SetField(ref ownerUsername, value); }
    public string OwnerName { get => ownerName; set => SetField(ref ownerName, value); }
    public bool ExistingOwner { get => existingOwner; set => SetField(ref existingOwner, value); }
    public ShopProfile? SelectedProfile
    {
        get => selectedProfile;
        set
        {
            if (SetField(ref selectedProfile, value))
                OnPropertyChanged(nameof(ModuleDescription));
        }
    }
    public string ModuleDescription => SelectedProfile is ShopProfile profile
        ? DeveloperSetup.ProfileDescription(profile) : "";

    internal void ResetDraft()
    {
        BusinessName = "";
        BusinessType = "";
        OwnerUsername = "";
        OwnerName = "";
        ExistingOwner = false;
    }

}
