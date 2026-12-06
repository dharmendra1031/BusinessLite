using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;
using static BusinessLite.Wpf.PageElements;

namespace BusinessLite.Wpf;

// Owns business creation and the protected module configuration workflow.
internal sealed class BusinessSetupFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly BusinessSetupView businessSetupView;
    private readonly PasswordBox password;
    private readonly TextBlock status;
    private readonly Action clearLicenceKey;
    private readonly Action returnToLogin;

    private TextBox business => businessSetupView.BusinessName;
    private TextBox type => businessSetupView.BusinessType;
    private TextBox owner => businessSetupView.OwnerUsername;
    private TextBox ownerName => businessSetupView.OwnerName;
    private PasswordBox ownerPassword => businessSetupView.OwnerPassword;
    private ComboBox profile => businessSetupView.Profile;
    private TextBlock modules => businessSetupView.Modules;
    private Button save => businessSetupView.Save;
    private CheckBox existingOwner => businessSetupView.ExistingOwner;
    private Button listShops => businessSetupView.ListShops;
    private ComboBox shops => businessSetupView.Shops;
    private StackPanel switches => businessSetupView.Switches;
    private Button saveModules => businessSetupView.SaveModules;
    private Button newShop => businessSetupView.NewShop;
    private static Brush Ink => ThemePalette.Get("Ink");
    private static Brush Muted => ThemePalette.Get("Muted");

    internal BusinessSetupFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        BusinessSetupView view, PasswordBox password, TextBlock status,
        Action clearLicenceKey, Action returnToLogin)
    {
        this.host = host;
        this.workspace = workspace;
        businessSetupView = view;
        this.password = password;
        this.status = status;
        this.clearLicenceKey = clearLicenceKey;
        this.returnToLogin = returnToLogin;

        save.Click += (_, _) => CreateStagedBusiness();
        listShops.Click += (_, _) => ShowBusinessModules(); newShop.Click += (_, _) => Open();
        saveModules.Click += (_, _) => SaveBusinessModules(); shops.SelectionChanged += (_, _) => LoadModules();
        existingOwner.Checked += (_, _) => ownerName.IsEnabled = false;
        existingOwner.Unchecked += (_, _) => ownerName.IsEnabled = true;
    }

    private bool ValidateBusiness()
    {
        host.ClearValidation();
        return businessSetupView.Validate(password, Invalid);
    }

    private bool Invalid(Control field, string message)
    {
        host.ShowValidation(field, message);
        return false;
    }

    internal void Open()
    {
        var body = host.OpenPage(SetupPage.BusinessSetup);
        businessSetupView.ResetDraft(); ownerPassword.Clear(); password.Clear(); clearLicenceKey();
        var row = new WrapPanel { Orientation = Orientation.Horizontal }; body.Children.Add(row);
        var details = Card(row, body, "01   Business details", "Choose a profile for the shop.");
        Field(details, "Business name", business); Field(details, "Business type", type); Field(details, "Business profile", profile);
        details.Children.Add(Copy("Enabled by this profile", 13, Ink, true)); details.Children.Add(modules);
        var account = Card(row, body, "02   Owner account", "Create an account or authorize an existing owner.");
        account.Children.Add(existingOwner);
        Field(account, "Owner username", owner); Field(account, "Owner display name", ownerName);
        Field(account, "Owner password (12+ characters)", ownerPassword);
        var confirmation = Card(body, body, "03   Confirm and save", "Enter the developer password to save or open another protected page.", 672);
        Field(confirmation, "Developer password", password);
        host.ShowSingleAction(save, business);
    }

    private void CreateStagedBusiness()
    {
        if (!workspace.DeveloperSignedIn || !ValidateBusiness()) return;
        try
        {
            long id = workspace.StageBusiness(password.Password, businessSetupView.BusinessNameValue, businessSetupView.BusinessTypeValue,
                businessSetupView.SelectedProfile, businessSetupView.OwnerUsernameValue, businessSetupView.OwnerNameValue, ownerPassword.Password, businessSetupView.UseExistingOwner);
            status.Text = $"Business {id} saved — setup incomplete; billing disabled.";
        }
        catch (UnauthorizedAccessException ex) { LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex); returnToLogin(); status.Text = "Developer authentication failed."; }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex); status.Text = "Setup failed. No partial business was saved."; }
        finally { password.Clear(); ownerPassword.Clear(); }
    }

    private void ShowBusinessModules()
    {
        if (!workspace.DeveloperSignedIn) return;
        if (!RequirePasswordInput()) return;
        try
        {
            var rows = workspace.ListStagedBusinesses(password.Password);
            var body = host.OpenPage(SetupPage.BusinessModules);
            var row = new WrapPanel { Orientation = Orientation.Horizontal }; body.Children.Add(row);
            var left = Card(row, body, "01   Select business", "Only unused staged businesses are editable.");
            Field(left, "Business", shops); shops.ItemsSource = rows; shops.SelectedIndex = rows.Count > 0 ? 0 : -1;
            left.Children.Add(Copy("Products, Units and POS are always enabled.", 13, Muted));
            left.Children.Add(switches); LoadModules();
            var right = Card(row, body, "02   Confirm changes", "Both developer and business owner approval are required.");
            Field(right, "Owner username", owner); Field(right, "Owner password", ownerPassword);
            Field(right, "Developer password", password);
            host.ShowSingleAction(saveModules, shops);
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.BusinessList, ex); status.Text = "Business list unavailable. Confirm developer password."; }
        finally { password.Clear(); ownerPassword.Clear(); }
    }

    private void LoadModules()
    {
        switches.Children.Clear();
        if (shops.SelectedItem is not StagedShop shop) return;
        foreach (ShopModules flag in Enum.GetValues<ShopModules>())
            if (flag != ShopModules.None) switches.Children.Add(new CheckBox { Content = SetupNavigation.ModuleLabel(flag), Tag = flag, IsChecked = shop.Modules.HasFlag(flag), Margin = new Thickness(0, 3, 0, 3), Foreground = Ink });
        host.RefreshTabOrder();
    }

    private void SaveBusinessModules()
    {
        if (!workspace.DeveloperSignedIn) return;
        host.ClearValidation();
        if (shops.SelectedItem is not StagedShop shop) { Invalid(shops, "Select a staged business."); return; }
        if (string.IsNullOrWhiteSpace(businessSetupView.OwnerUsernameValue)) { Invalid(owner, "Enter the owner username."); return; }
        if (ownerPassword.Password.Length == 0) { Invalid(ownerPassword, "Enter the owner password."); return; }
        if (password.Password.Length == 0) { Invalid(password, "Enter the developer password."); return; }
        try
        {
            ShopModules flags = ShopModules.None;
            foreach (CheckBox box in switches.Children) if (box.IsChecked == true) flags |= (ShopModules)box.Tag;
            var rows = workspace.SaveModulesAndRefresh(password.Password, shop, flags, businessSetupView.OwnerUsernameValue, ownerPassword.Password);
            shops.ItemsSource = rows; shops.SelectedItem = rows.First(x => x.Id == shop.Id);
            LoadModules(); status.Text = "Modules saved.";
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.ModuleSave, ex); status.Text = "Module save denied. Check credentials, dependencies or refresh the business list."; }
        finally { password.Clear(); ownerPassword.Clear(); }
    }

    private bool RequirePasswordInput()
    {
        if (password.Password.Length > 0) return true;
        return Invalid(password, "Enter the developer password on this page to continue.");
    }
}
