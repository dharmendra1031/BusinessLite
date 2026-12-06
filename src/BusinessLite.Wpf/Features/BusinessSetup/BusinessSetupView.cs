using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

// Owns BusinessSetup native controls and their presentation state.
internal sealed class BusinessSetupView
{
    internal TextBox BusinessName { get; } = new() { MaxLength=200 };
    internal TextBox BusinessType { get; } = new() { MaxLength=100 };
    internal TextBox OwnerUsername { get; } = new() { MaxLength=128 };
    internal TextBox OwnerName { get; } = new() { MaxLength=200 };
    internal PasswordBox OwnerPassword { get; } = new() { MaxLength=256 };
    internal ComboBox Profile { get; } = new();
    internal TextBlock Modules { get; } = new() { TextWrapping=TextWrapping.Wrap };
    internal Button Save { get; } = new() { Content="Save staged business" };
    internal CheckBox ExistingOwner { get; } = new() { Content="Use existing owner" };
    internal Button ListShops { get; } = new() { Content="Existing businesses / modules" };
    internal ComboBox Shops { get; } = new();
    internal StackPanel Switches { get; } = new();
    internal Button SaveModules { get; } = new() { Content="Save modules" };
    internal Button NewShop { get; } = new() { Content="New business" };

    internal bool Validate(PasswordBox developerPassword, Func<Control, string, bool> invalid)
    {
        if(string.IsNullOrWhiteSpace(BusinessName.Text)) return invalid(BusinessName,"Enter the business name.");
        if(string.IsNullOrWhiteSpace(BusinessType.Text)) return invalid(BusinessType,"Enter the business BusinessType.");
        if(Profile.SelectedItem is not ShopProfile) return invalid(Profile,"Select a business Profile.");
        if(string.IsNullOrWhiteSpace(OwnerUsername.Text)) return invalid(OwnerUsername,"Enter the owner username.");
        if(ExistingOwner.IsChecked!=true && string.IsNullOrWhiteSpace(OwnerName.Text))
            return invalid(OwnerName,"Enter the owner display name.");
        if(OwnerPassword.Password.Length==0) return invalid(OwnerPassword,"Enter the owner developerPassword.");
        if(ExistingOwner.IsChecked!=true && OwnerPassword.Password.Length<12)
            return invalid(OwnerPassword,"Choose an owner password with at least 12 characters.");
        if(developerPassword.Password.Length==0) return invalid(developerPassword,"Enter the developer developerPassword.");
        return true;
    }
}
