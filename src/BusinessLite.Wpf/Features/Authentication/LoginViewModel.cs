using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BusinessLite.Wpf;

// Non-secret form state. Passwords remain in PasswordBox.
internal sealed class LoginViewModel : INotifyPropertyChanged
{
    private string username = "";
    private string developerName = "";
    public string Username { get => username; set => SetField(ref username, value); }
    public string DeveloperName { get => developerName; set => SetField(ref developerName, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}
