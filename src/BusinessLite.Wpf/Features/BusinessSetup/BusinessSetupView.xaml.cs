using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// The XAML view retains its fields while switching between setup and modules.
internal sealed partial class BusinessSetupView : UserControl
{
    private readonly BusinessSetupViewModel viewModel = new();

    internal Button Save { get; } = new() { Content = "Create business" };
    internal Button ListShops { get; } = new() { Content = "Businesses & modules" };
    internal Button SaveModules { get; } = new() { Content = "Save modules" };
    internal Button CompleteSetup { get; } = new() { Content = "Complete setup" };
    internal Button NewShop { get; } = new() { Content = "New business" };

    public BusinessSetupView()
    {
        InitializeComponent();
        DataContext = viewModel;
        Modules.Foreground = ThemePalette.Get("Muted");
        Modules.MaxWidth = 294;

        var template = new DataTemplate(typeof(ShopProfile));
        var itemLabel = new FrameworkElementFactory(typeof(TextBlock));
        itemLabel.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding
        {
            Converter = new ProfileTextConverter()
        });
        template.VisualTree = itemLabel;
        Profile.ItemTemplate = template;
    }

    private sealed class ProfileTextConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => value is ShopProfile selected ? SetupNavigation.ProfileLabel(selected) : "";

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    internal void Render(StackPanel body, bool configureModules)
    {
        businessCard.Visibility = configureModules ? Visibility.Collapsed : Visibility.Visible;
        moduleCard.Visibility = configureModules ? Visibility.Visible : Visibility.Collapsed;
        ExistingOwner.Visibility = businessCard.Visibility;
        ownerNameFields.Visibility = businessCard.Visibility;
        ownerTitle.Text = configureModules ? ShopUi.Text("02   Confirm changes", "2. बदलाव की पुष्टि") : ShopUi.Text("02   Owner account", "2. मालिक का खाता");
        ownerDescription.Text = configureModules
            ? ShopUi.Text("Confirm the business owner before changing modules.", "कामों की सूची बदलने से पहले मालिक की पुष्टि करें।")
            : ShopUi.Text("Create an account or authorize an existing owner.", "नया मालिक जोड़ें या पुराना मालिक चुनें।");
        UpdateOwnerFields();

        ResizeFor(body);
        body.Children.Add(this);
    }

    internal void UpdateOwnerFields()
    {
        bool newOwner = businessCard.Visibility == Visibility.Visible && !UseExistingOwner;
        OwnerName.IsEnabled = newOwner;
        ownerConfirmationFields.Visibility = newOwner ? Visibility.Visible : Visibility.Collapsed;
        ownerPasswordLabel.Text = newOwner ? ShopUi.Text("Owner password (8+ characters)", "मालिक का पासवर्ड (कम से कम 8 अक्षर)") : ShopUi.Text("Owner password", "मालिक का पासवर्ड");
        System.Windows.Automation.AutomationProperties.SetName(OwnerPassword, ownerPasswordLabel.Text);
        ConfirmOwnerPassword.Clear();
    }

    internal void ClearCredentials()
    {
        OwnerPassword.Clear();
        ConfirmOwnerPassword.Clear();
    }

    internal void ResizeFor(StackPanel body)
    {
        double width = NativeLayout.FitWidth(body, 330);
        businessCard.Width = width;
        moduleCard.Width = width;
        ownerCard.Width = width;
    }

    internal string BusinessNameValue => viewModel.BusinessName;
    internal string BusinessTypeValue => viewModel.BusinessType;
    internal string OwnerUsernameValue => viewModel.OwnerUsername;
    internal string OwnerNameValue => viewModel.OwnerName;
    internal ShopProfile SelectedProfile => viewModel.SelectedProfile ?? throw new InvalidOperationException("Select a business profile.");
    internal bool UseExistingOwner => viewModel.ExistingOwner;
    internal void ResetDraft() => viewModel.ResetDraft();

    internal bool Validate(Func<Control, string, bool> invalid)
    {
        var result = SetupValidation.ValidateBusiness(
            viewModel.BusinessName, viewModel.BusinessType, viewModel.SelectedProfile,
            viewModel.OwnerUsername, viewModel.OwnerName, viewModel.ExistingOwner,
            OwnerPassword.Password.Length);

        if (result.IsValid)
        {
            if (!UseExistingOwner && OwnerPassword.Password != ConfirmOwnerPassword.Password)
                return invalid(ConfirmOwnerPassword, ShopUi.Text("Owner passwords do not match.", "दोनों पासवर्ड एक जैसे नहीं हैं।"));
            return true;
        }

        Control field = result.Field switch
        {
            SetupField.BusinessName => BusinessName,
            SetupField.BusinessType => BusinessType,
            SetupField.BusinessProfile => Profile,
            SetupField.OwnerUsername => OwnerUsername,
            SetupField.OwnerName => OwnerName,
            SetupField.OwnerPassword => OwnerPassword,
            _ => throw new InvalidOperationException("Unexpected business validation field.")
        };

        return invalid(field, result.Message);
    }
}
