
namespace BusinessLite.Wpf;

// Non-secret form state. Passwords remain in PasswordBox.
internal sealed class LoginViewModel : ObservableViewModel
{
    private string username = "";
    private string developerName = "";
    public string Username { get => username; set => SetField(ref username, value); }
    public string DeveloperName { get => developerName; set => SetField(ref developerName, value); }

}
