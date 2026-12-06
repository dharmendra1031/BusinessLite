using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Owns BusinessSetup native controls and their presentation state.
internal sealed class BusinessSetupView
{
    private readonly BusinessSetupViewModel viewModel = new();

    internal TextBox BusinessName { get; }
    internal TextBox BusinessType { get; }
    internal TextBox OwnerUsername { get; }
    internal TextBox OwnerName { get; }
    internal PasswordBox OwnerPassword { get; }
    internal ComboBox Profile { get; }
    internal TextBlock Modules { get; }
    internal Button Save { get; }
    internal CheckBox ExistingOwner { get; }
    internal Button ListShops { get; }
    internal ComboBox Shops { get; }
    internal StackPanel Switches { get; }
    internal Button SaveModules { get; }
    internal Button NewShop { get; }

    internal BusinessSetupView()
    {
        var resources = new ResourceDictionary
        {
            Source = new Uri("/BusinessLite.Wpf;component/Features/BusinessSetup/BusinessSetupResources.xaml", UriKind.Relative)
        };
        BusinessName = (TextBox)resources["BusinessName"];
        BusinessType = (TextBox)resources["BusinessType"];
        OwnerUsername = (TextBox)resources["OwnerUsername"];
        OwnerName = (TextBox)resources["OwnerName"];
        OwnerPassword = (PasswordBox)resources["OwnerPassword"];
        Profile = (ComboBox)resources["Profile"];
        Modules = (TextBlock)resources["Modules"];
        Save = (Button)resources["Save"];
        ExistingOwner = (CheckBox)resources["ExistingOwner"];
        ListShops = (Button)resources["ListShops"];
        Shops = (ComboBox)resources["Shops"];
        Switches = (StackPanel)resources["Switches"];
        SaveModules = (Button)resources["SaveModules"];
        NewShop = (Button)resources["NewShop"];
        BusinessName.DataContext = viewModel;
        BusinessType.DataContext = viewModel;
        OwnerUsername.DataContext = viewModel;
        OwnerName.DataContext = viewModel;
        Profile.DataContext = viewModel;
        Modules.DataContext = viewModel;
        ExistingOwner.DataContext = viewModel;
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
        if(string.IsNullOrWhiteSpace(viewModel.BusinessName)) return invalid(BusinessName,"Enter the business name.");
        if(string.IsNullOrWhiteSpace(viewModel.BusinessType)) return invalid(BusinessType,"Enter the business type.");
        if(viewModel.SelectedProfile is not ShopProfile) return invalid(Profile,"Select a business profile.");
        if(string.IsNullOrWhiteSpace(viewModel.OwnerUsername)) return invalid(OwnerUsername,"Enter the owner username.");
        if(!viewModel.ExistingOwner && string.IsNullOrWhiteSpace(viewModel.OwnerName))
            return invalid(OwnerName,"Enter the owner display name.");
        if(OwnerPassword.Password.Length==0) return invalid(OwnerPassword,"Enter the owner password.");
        if(!viewModel.ExistingOwner && OwnerPassword.Password.Length<12)
            return invalid(OwnerPassword,"Choose an owner password with at least 12 characters.");
        if(developerPassword.Password.Length==0) return invalid(developerPassword,"Enter the developer password.");
        return true;
    }
}
