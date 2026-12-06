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
        var result = SetupValidation.ValidateDeveloper(
            fresh, viewModel.Username, Password.Password.Length, viewModel.DeveloperName);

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
