using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Owns Authentication native controls and their presentation state.
internal sealed class LoginView
{
    private readonly LoginViewModel viewModel = new();

    internal TextBox Username { get; }
    internal PasswordBox Password { get; }
    internal TextBox DeveloperName { get; }
    internal Button Commission { get; }
    internal Button Login { get; }
    internal Button OwnerEntry { get; }
    internal Button OwnerLogin { get; }

    internal LoginView()
    {
        var resources = new ResourceDictionary
        {
            Source = new Uri("/BusinessLite.Wpf;component/Features/Authentication/LoginResources.xaml", UriKind.Relative)
        };
        Username = (TextBox)resources["Username"];
        Password = (PasswordBox)resources["Password"];
        DeveloperName = (TextBox)resources["DeveloperName"];
        Commission = (Button)resources["Commission"];
        Login = (Button)resources["Login"];
        OwnerEntry = (Button)resources["OwnerEntry"];
        OwnerLogin = (Button)resources["OwnerLogin"];
        Username.DataContext = viewModel;
        DeveloperName.DataContext = viewModel;
    }

    internal string UsernameValue => viewModel.Username;
    internal string DeveloperNameValue => viewModel.DeveloperName;
    internal void ClearUsername() => viewModel.Username = "";

    internal bool Validate(bool fresh, Func<Control, string, bool> invalid)
    {
        if(string.IsNullOrWhiteSpace(viewModel.Username)) return invalid(Username,"Enter the developer username.");
        if(Password.Password.Length==0) return invalid(Password,"Enter the developer password.");
        if(fresh && Password.Password.Length<12) return invalid(Password,"Choose a developer password with at least 12 characters.");
        if(fresh && string.IsNullOrWhiteSpace(viewModel.DeveloperName)) return invalid(DeveloperName,"Enter the developer display name.");
        return true;
    }
}
