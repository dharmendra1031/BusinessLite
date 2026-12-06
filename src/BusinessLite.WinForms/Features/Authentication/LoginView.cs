using BusinessLite.Core.Setup;

namespace BusinessLite.WinForms;

// Owns Authentication native controls and their presentation state.
internal sealed class LoginView
{
    internal TextBox Username { get; } = new() { Width = 420, MaxLength = 128 };
    internal TextBox Password { get; } = new() { Width = 420, UseSystemPasswordChar = true, MaxLength = 256 };
    internal TextBox DeveloperName { get; } = new() { Width = 420, MaxLength = 200 };
    internal Button Commission { get; } = new() { Text = "Initialize NEW test database", AutoSize = true };
    internal Button Login { get; } = new() { Text = "Developer login", AutoSize = true };
    internal Button OwnerEntry { get; } = new() { Text = "Owner sign in" };
    internal Button OwnerLogin { get; } = new() { Text = "Sign in as owner" };

    internal bool Validate(bool fresh, Func<Control, string, bool> invalid)
    {
        var result = SetupValidation.ValidateDeveloper(
            fresh, Username.Text, Password.Text.Length, DeveloperName.Text);

        if (result.IsValid)
            return true;

        Control field = result.Field switch
        {
            SetupField.DeveloperUsername => Username,
            SetupField.DeveloperPassword => Password,
            SetupField.DeveloperName => DeveloperName,
            _ => throw new InvalidOperationException("Unexpected developer validation field.")
        };

        return invalid(field, result.Message);
    }
}
