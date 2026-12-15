using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// The login UserControl owns non-secret fields and the native password input.
internal sealed partial class LoginView : UserControl
{
    private readonly LoginViewModel viewModel = new();

    public LoginView()
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private bool needsSetup;

    private void HindiClick(object sender, RoutedEventArgs e) => SelectLanguage(true);
    private void EnglishClick(object sender, RoutedEventArgs e) => SelectLanguage(false);

    internal void SelectLanguage(bool hindi)
    {
        bool saved = ShopUi.SelectLanguage(hindi);
        ApplyOwnerLanguage();
        if (!saved)
            description.Text += "\n" + ShopUi.Text("Language applies for this session only.", "भाषा केवल इस बार के लिए बदली है।");
    }

    private void ApplyOwnerLanguage()
    {
        heading.Text = ShopUi.Text("Welcome back", "अपनी दुकान खोलें");
        description.Text = needsSetup
            ? ShopUi.Text("Installation setup required. Contact your software provider.", "पहले दुकान की सेटिंग करवाएं। सॉफ्टवेयर देने वाले से संपर्क करें।")
            : ShopUi.Text("Enter your login name and password.", "अपना लॉगिन नाम और पासवर्ड डालें।");
        usernameLabel.Text = ShopUi.Text("Username", "लॉगिन नाम");
        passwordLabel.Text = ShopUi.Text("Password", "पासवर्ड");
        OwnerLogin.Content = ShopUi.Text("Sign in", "दुकान खोलें");
        System.Windows.Automation.AutomationProperties.SetName(Username, usernameLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(Password, passwordLabel.Text);
        HindiButton.IsEnabled = !ShopUi.Hindi;
        EnglishButton.IsEnabled = ShopUi.Hindi;
    }

    internal void Render(StackPanel body, TextBlock status, bool fresh, bool ownerMode, bool setupRequired = false)
    {
        needsSetup = setupRequired;
        languagePanel.Visibility = ownerMode ? Visibility.Visible : Visibility.Collapsed;
        heading.Text = ownerMode ? "Welcome back" : fresh ? "Create developer account" : "Developer sign in";
        description.Text = ownerMode
            ? setupRequired ? "Installation setup required. Contact your software provider." : "Sign in to your business."
            : fresh
                ? "Create a new local test database. Existing databases are never replaced."
                : "Enter your developer credentials to manage this installation.";

        usernameLabel.Text = ownerMode ? "Username" : fresh ? "Username *" : "Developer username";
        passwordLabel.Text = fresh && !ownerMode ? "Password *" : "Password";
        System.Windows.Automation.AutomationProperties.SetName(Username, usernameLabel.Text);
        commissionFields.Visibility = confirmationFields.Visibility = fresh && !ownerMode ? Visibility.Visible : Visibility.Collapsed;
        ConfirmPassword.Clear();
        Commission.Visibility = fresh && !ownerMode ? Visibility.Visible : Visibility.Collapsed;
        Login.Visibility = !fresh && !ownerMode ? Visibility.Visible : Visibility.Collapsed;
        OwnerEntry.Visibility = ownerEntryPanel.Visibility = ownerMode ? Visibility.Collapsed : Visibility.Visible;
        OwnerEntry.IsDefault = false;
        OwnerLogin.Visibility = ownerMode ? Visibility.Visible : Visibility.Collapsed;
        Username.IsEnabled = Password.IsEnabled = OwnerLogin.IsEnabled = !setupRequired;
        environmentNote.Visibility = ownerMode ? Visibility.Collapsed : Visibility.Visible;
        if (ownerMode) ApplyOwnerLanguage();
        else System.Windows.Automation.AutomationProperties.SetName(Password, passwordLabel.Text);

        Commission.IsDefault = fresh && !ownerMode;
        Login.IsDefault = !fresh && !ownerMode;
        OwnerLogin.IsDefault = ownerMode && !setupRequired;

        // The status label is still supplied by the common page host.
        statusHost.Children.Add(status);

        Width = NativeLayout.FitWidth(body, 440);
        body.Children.Add(this);
    }

    internal string UsernameValue => viewModel.Username;
    internal string DeveloperNameValue => viewModel.DeveloperName;
    internal void ClearUsername() => viewModel.Username = "";

    internal bool Validate(bool fresh, Func<Control, string, bool> invalid)
    {
        if (fresh && string.IsNullOrWhiteSpace(viewModel.DeveloperName))
            return invalid(DeveloperName, "Enter the developer name.");

        var result = SetupValidation.ValidateDeveloper(
            fresh, viewModel.Username, Password.Password.Length, viewModel.DeveloperName);

        if (result.IsValid)
        {
            if (fresh && ConfirmPassword.Password.Length == 0)
                return invalid(ConfirmPassword, "Re-enter the developer password.");
            if (fresh && !string.Equals(Password.Password, ConfirmPassword.Password, StringComparison.Ordinal))
                return invalid(ConfirmPassword, "Passwords do not match.");
            return true;
        }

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
