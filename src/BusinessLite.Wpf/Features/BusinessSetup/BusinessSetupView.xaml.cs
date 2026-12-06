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
    internal Button NewShop { get; } = new() { Content = "New business" };

    public BusinessSetupView()
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    internal void Render(StackPanel body, PasswordBox developerPassword, bool configureModules)
    {
        businessCard.Visibility = configureModules ? Visibility.Collapsed : Visibility.Visible;
        moduleCard.Visibility = configureModules ? Visibility.Visible : Visibility.Collapsed;
        confirmationCard.Visibility = businessCard.Visibility;
        ExistingOwner.Visibility = businessCard.Visibility;
        ownerNameFields.Visibility = businessCard.Visibility;
        modulePasswordHost.Visibility = moduleCard.Visibility;
        ownerTitle.Text = configureModules ? "02   Confirm changes" : "02   Owner account";
        ownerDescription.Text = configureModules
            ? "Both developer and business owner approval are required."
            : "Create an account or authorize an existing owner.";
        ownerPasswordLabel.Text = configureModules ? "Owner password" : "Owner password (12+ characters)";
        System.Windows.Automation.AutomationProperties.SetName(OwnerPassword, ownerPasswordLabel.Text);

        // The protected developer input is still shared with login and licensing.
        var passwordHost = configureModules ? modulePasswordHost : setupPasswordHost;
        if (developerPassword.Parent is Panel previous)
            previous.Children.Remove(developerPassword);
        developerPassword.DataContext = null;
        developerPassword.Width = double.NaN;
        developerPassword.MaxWidth = 292;
        developerPassword.Height = 36;
        developerPassword.HorizontalAlignment = HorizontalAlignment.Stretch;
        developerPassword.Margin = new Thickness(0, 0, 0, 4);
        System.Windows.Automation.AutomationProperties.SetName(developerPassword, "Developer password");
        passwordHost.Children.Add(developerPassword);

        ResizeFor(body);
        body.Children.Add(this);
    }

    internal void ResizeFor(StackPanel body)
    {
        double width = NativeLayout.FitWidth(body, 330);
        businessCard.Width = width;
        moduleCard.Width = width;
        ownerCard.Width = width;
        confirmationCard.Width = NativeLayout.FitWidth(body, 672);
    }

    internal string BusinessNameValue => viewModel.BusinessName;
    internal string BusinessTypeValue => viewModel.BusinessType;
    internal string OwnerUsernameValue => viewModel.OwnerUsername;
    internal string OwnerNameValue => viewModel.OwnerName;
    internal ShopProfile SelectedProfile => viewModel.SelectedProfile ?? throw new InvalidOperationException("Select a business profile.");
    internal bool UseExistingOwner => viewModel.ExistingOwner;
    internal void ResetDraft() => viewModel.ResetDraft();

    internal bool Validate(PasswordBox developerPassword, Func<Control, string, bool> invalid)
    {
        var result = SetupValidation.ValidateBusiness(
            viewModel.BusinessName, viewModel.BusinessType, viewModel.SelectedProfile,
            viewModel.OwnerUsername, viewModel.OwnerName, viewModel.ExistingOwner,
            OwnerPassword.Password.Length, developerPassword.Password.Length);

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
