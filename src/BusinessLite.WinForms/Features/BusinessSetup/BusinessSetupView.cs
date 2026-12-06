using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.WinForms;

// Owns BusinessSetup native controls and their presentation state.
internal sealed class BusinessSetupView
{
    internal TextBox BusinessName { get; } = new() { Width = 420, MaxLength = 200 };
    internal TextBox BusinessType { get; } = new() { Width = 420, MaxLength = 100 };
    internal TextBox OwnerUsername { get; } = new() { Width = 420, MaxLength = 128 };
    internal TextBox OwnerName { get; } = new() { Width = 420, MaxLength = 200 };
    internal TextBox OwnerPassword { get; } = new() { Width = 420, UseSystemPasswordChar = true, MaxLength = 256 };
    internal ComboBox Profile { get; } = new() { Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
    internal Label Modules { get; } = new() { AutoSize = true, MaximumSize = new Size(620,0) };
    internal Button Save { get; } = new() { Text = "Save staged business", AutoSize = true };
    internal CheckBox ExistingOwner { get; } = new() { Text="Use existing owner", AutoSize=true };
    internal Button ListShops { get; } = new() { Text="Existing businesses / modules", AutoSize=true };
    internal ComboBox Shops { get; } = new() { Width=420, DropDownStyle=ComboBoxStyle.DropDownList };
    internal CheckedListBox Switches { get; } = new() { Width=420, Height=220, CheckOnClick=true };
    internal Button SaveModules { get; } = new() { Text="Save modules", AutoSize=true };
    internal Button NewShop { get; } = new() { Text="New business", AutoSize=true };

    internal bool Validate(TextBox developerPassword, Func<Control, string, bool> invalid)
    {
        if(string.IsNullOrWhiteSpace(BusinessName.Text)) return invalid(BusinessName,"Enter the business name.");
        if(string.IsNullOrWhiteSpace(BusinessType.Text)) return invalid(BusinessType,"Enter the business BusinessType.");
        if(Profile.SelectedItem is not ShopProfile) return invalid(Profile,"Select a business Profile.");
        if(string.IsNullOrWhiteSpace(OwnerUsername.Text)) return invalid(OwnerUsername,"Enter the owner username.");
        if(!ExistingOwner.Checked && string.IsNullOrWhiteSpace(OwnerName.Text))
            return invalid(OwnerName,"Enter the owner display name.");
        if(OwnerPassword.Text.Length==0) return invalid(OwnerPassword,"Enter the owner developerPassword.");
        if(!ExistingOwner.Checked && OwnerPassword.Text.Length<12)
            return invalid(OwnerPassword,"Choose an owner password with at least 12 characters.");
        if(developerPassword.Text.Length==0) return invalid(developerPassword,"Enter the developer developerPassword.");
        return true;
    }
}
