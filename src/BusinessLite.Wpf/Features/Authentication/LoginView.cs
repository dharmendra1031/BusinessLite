using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

// Owns Authentication native controls and their presentation state.
internal sealed class LoginView
{
    internal TextBox Username { get; } = new() { MaxLength=128 };
    internal PasswordBox Password { get; } = new() { MaxLength=256 };
    internal TextBox DeveloperName { get; } = new() { MaxLength=200 };
    internal Button Commission { get; } = new() { Content="Initialize NEW test database" };
    internal Button Login { get; } = new() { Content="Developer login" };
    internal Button OwnerEntry { get; } = new() { Content="Owner sign in" };
    internal Button OwnerLogin { get; } = new() { Content="Sign in as owner" };

    internal bool Validate(bool fresh, Func<Control, string, bool> invalid)
    {
        if(string.IsNullOrWhiteSpace(Username.Text)) return invalid(Username,"Enter the developer Username.");
        if(Password.Password.Length==0) return invalid(Password,"Enter the developer Password.");
        if(fresh && Password.Password.Length<12) return invalid(Password,"Choose a developer password with at least 12 characters.");
        if(fresh && string.IsNullOrWhiteSpace(DeveloperName.Text)) return invalid(DeveloperName,"Enter the developer display name.");
        return true;
    }
}
