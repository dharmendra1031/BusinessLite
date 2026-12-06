using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Owns business creation and the protected module configuration workflow.
internal sealed class BusinessSetupFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly BusinessSetupView businessSetupView;
    private readonly Func<PasswordBox?> activeDeveloperInput;
    private readonly TextBlock status;
    private readonly Action returnToLogin;

    private TextBox business => businessSetupView.BusinessName;
    private TextBox owner => businessSetupView.OwnerUsername;
    private TextBox ownerName => businessSetupView.OwnerName;
    private PasswordBox ownerPassword => businessSetupView.OwnerPassword;
    private Button save => businessSetupView.Save;
    private CheckBox existingOwner => businessSetupView.ExistingOwner;
    private Button listShops => businessSetupView.ListShops;
    private ComboBox shops => businessSetupView.Shops;
    private StackPanel switches => businessSetupView.Switches;
    private Button saveModules => businessSetupView.SaveModules;
    private Button newShop => businessSetupView.NewShop;
    private static Brush Ink => ThemePalette.Get("Ink");

    internal BusinessSetupFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        BusinessSetupView view, Func<PasswordBox?> activeDeveloperInput, TextBlock status,
        Action returnToLogin)
    {
        this.host = host;
        this.workspace = workspace;
        businessSetupView = view;
        this.activeDeveloperInput = activeDeveloperInput;
        this.status = status;
        this.returnToLogin = returnToLogin;

        save.Click += (_, _) => CreateStagedBusiness();
        listShops.Click += (_, _) => ShowBusinessModules();
        newShop.Click += (_, _) => Open();
        saveModules.Click += (_, _) => SaveBusinessModules();
        shops.SelectionChanged += (_, _) => LoadModules();
        existingOwner.Checked += (_, _) => ownerName.IsEnabled = false;
        existingOwner.Unchecked += (_, _) => ownerName.IsEnabled = true;
    }

    private bool ValidateBusiness()
    {
        host.ClearValidation();
        return businessSetupView.Validate(Invalid);
    }

    private bool Invalid(Control field, string message)
    {
        host.ShowValidation(field, message);
        return false;
    }

    internal void Open()
    {
        var body = host.OpenPage(SetupPage.BusinessSetup);
        businessSetupView.ResetDraft();
        businessSetupView.ClearCredentials();
        businessSetupView.Render(body, configureModules: false);
        host.ShowSingleAction(save, business);
    }

    private void CreateStagedBusiness()
    {
        if (!workspace.DeveloperSignedIn || !ValidateBusiness()) return;
        var password = businessSetupView.SetupDeveloperPassword;
        try
        {
            long id = workspace.StageBusiness(password.Password, businessSetupView.BusinessNameValue, businessSetupView.BusinessTypeValue,
                businessSetupView.SelectedProfile, businessSetupView.OwnerUsernameValue, businessSetupView.OwnerNameValue, ownerPassword.Password, businessSetupView.UseExistingOwner);
            status.Text = $"Business {id} saved — setup incomplete; billing disabled.";
        }
        catch (UnauthorizedAccessException ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex);
            returnToLogin();
            status.Text = "Developer authentication failed.";
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex);
            status.Text = "Setup failed. No partial business was saved.";
        }
        finally
        {
            password.Clear();
            ownerPassword.Clear();
        }
    }

    private void ShowBusinessModules()
    {
        if (!workspace.DeveloperSignedIn) return;
        var password = activeDeveloperInput();
        if (password is null)
            return;
        if (password.Password.Length == 0)
        {
            Invalid(password, "Enter the developer password on this page to continue.");
            return;
        }
        try
        {
            var rows = workspace.ListStagedBusinesses(password.Password);
            var body = host.OpenPage(SetupPage.BusinessModules);
            businessSetupView.Render(body, configureModules: true);
            shops.ItemsSource = rows;
            shops.SelectedIndex = rows.Count > 0 ? 0 : -1;
            LoadModules();
            host.ShowSingleAction(saveModules, shops);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessList, ex);
            status.Text = "Business list unavailable. Confirm developer password.";
        }
        finally
        {
            password.Clear();
            ownerPassword.Clear();
        }
    }

    private void LoadModules()
    {
        switches.Children.Clear();
        if (shops.SelectedItem is not StagedShop shop) return;
        foreach (ShopModules flag in Enum.GetValues<ShopModules>())
        {
            if (flag == ShopModules.None)
                continue;

            switches.Children.Add(new CheckBox
            {
                Content = SetupNavigation.ModuleLabel(flag),
                Tag = flag,
                IsChecked = shop.Modules.HasFlag(flag),
                Margin = new Thickness(0, 3, 0, 3),
                Foreground = Ink
            });
        }
        host.RefreshTabOrder();
    }

    private void SaveBusinessModules()
    {
        if (!workspace.DeveloperSignedIn) return;
        var password = businessSetupView.ModuleDeveloperPassword;
        host.ClearValidation();
        if (shops.SelectedItem is not StagedShop shop)
        {
            Invalid(shops, "Select a staged business.");
            return;
        }
        if (string.IsNullOrWhiteSpace(businessSetupView.OwnerUsernameValue))
        {
            Invalid(owner, "Enter the owner username.");
            return;
        }
        if (ownerPassword.Password.Length == 0)
        {
            Invalid(ownerPassword, "Enter the owner password.");
            return;
        }
        if (password.Password.Length == 0)
        {
            Invalid(password, "Enter the developer password.");
            return;
        }
        try
        {
            ShopModules flags = ShopModules.None;
            foreach (CheckBox box in switches.Children)
            {
                if (box.IsChecked == true)
                    flags |= (ShopModules)box.Tag;
            }
            var rows = workspace.SaveModulesAndRefresh(password.Password, shop, flags, businessSetupView.OwnerUsernameValue, ownerPassword.Password);
            shops.ItemsSource = rows;
            shops.SelectedItem = rows.First(x => x.Id == shop.Id);
            LoadModules();
            status.Text = "Modules saved.";
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.ModuleSave, ex);
            status.Text = "Module save denied. Check credentials, dependencies or refresh the business list.";
        }
        finally
        {
            password.Clear();
            ownerPassword.Clear();
        }
    }
}
