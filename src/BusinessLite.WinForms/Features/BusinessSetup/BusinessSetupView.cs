using BusinessLite.Core.Setup;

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
    internal Label Modules { get; } = new() { AutoSize = true, MaximumSize = new Size(620, 0) };
    internal Button Save { get; } = new() { Text = "Save staged business", AutoSize = true };
    internal CheckBox ExistingOwner { get; } = new() { Text = "Use existing owner", AutoSize = true };
    internal Button ListShops { get; } = new() { Text = "Existing businesses / modules", AutoSize = true };
    internal ComboBox Shops { get; } = new() { Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
    internal CheckedListBox Switches { get; } = new() { Width = 420, Height = 220, CheckOnClick = true };
    internal Button SaveModules { get; } = new() { Text = "Save modules", AutoSize = true };
    internal Button NewShop { get; } = new() { Text = "New business", AutoSize = true };

    internal bool Validate(TextBox developerPassword, Func<Control, string, bool> invalid)
    {
        var result = SetupValidation.ValidateBusiness(
            BusinessName.Text, BusinessType.Text, Profile.SelectedItem as ShopProfile?,
            OwnerUsername.Text, OwnerName.Text, ExistingOwner.Checked,
            OwnerPassword.Text.Length, developerPassword.Text.Length);

        if (result.IsValid)
            return true;

        Control field = result.Field switch
        {
            SetupField.BusinessName => BusinessName,
            SetupField.BusinessType => BusinessType,
            SetupField.BusinessProfile => Profile,
            SetupField.OwnerUsername => OwnerUsername,
            SetupField.OwnerName => OwnerName,
            SetupField.OwnerPassword => OwnerPassword,
            SetupField.DeveloperPassword => developerPassword,
            _ => throw new InvalidOperationException("Unexpected business validation field.")
        };

        return invalid(field, result.Message);
    }
}
