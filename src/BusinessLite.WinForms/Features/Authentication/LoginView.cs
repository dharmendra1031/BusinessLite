using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.WinForms;

// Owns Authentication native controls and their presentation state.
internal sealed class LoginView
{
    internal TextBox Username { get; } = new() { Width = 420, MaxLength = 128 };
    internal TextBox Password { get; } = new() { Width = 420, UseSystemPasswordChar = true, MaxLength = 256 };
    internal TextBox DeveloperName { get; } = new() { Width = 420, MaxLength = 200 };
    internal Button Commission { get; } = new() { Text = "Initialize NEW test database", AutoSize = true };
    internal Button Login { get; } = new() { Text = "Developer login", AutoSize = true };
    internal Button OwnerEntry { get; } = new() { Text="Owner sign in" };
    internal Button OwnerLogin { get; } = new() { Text="Sign in as owner" };

    internal bool Validate(bool fresh, Func<Control, string, bool> invalid)
    {
        if(string.IsNullOrWhiteSpace(Username.Text)) return invalid(Username,"Enter the developer Username.");
        if(Password.Text.Length==0) return invalid(Password,"Enter the developer Password.");
        if(fresh && Password.Text.Length<12) return invalid(Password,"Choose a developer password with at least 12 characters.");
        if(fresh && string.IsNullOrWhiteSpace(DeveloperName.Text)) return invalid(DeveloperName,"Enter the developer display name.");
        return true;
    }
}
