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
    internal BusinessSetupView View { get; } = new();
    private readonly Func<PasswordBox?> activeDeveloperInput;
    private readonly TextBlock status;
    private readonly Action returnToLogin;

    internal FrameworkElement[] ControlsToDetach =>
        [View.Save, View.ListShops, View.SaveModules, View.NewShop];

    internal FrameworkElement[] StyledControls =>
    [
        .. ControlsToDetach, View.BusinessName, View.BusinessType, View.OwnerUsername,
        View.OwnerName, View.OwnerPassword, View.Profile, View.Modules, View.ExistingOwner,
        View.Shops, View.Switches, View.SetupDeveloperPassword, View.ModuleDeveloperPassword
    ];

    internal void ResetPageState()
    {
        View.ClearCredentials();
        View.Save.IsDefault = false;
        View.SaveModules.IsDefault = false;
    }

    private TextBox business => View.BusinessName;
    private TextBox owner => View.OwnerUsername;
    private TextBox ownerName => View.OwnerName;
    private PasswordBox ownerPassword => View.OwnerPassword;
    private Button save => View.Save;
    private CheckBox existingOwner => View.ExistingOwner;
    private Button listShops => View.ListShops;
    private ComboBox shops => View.Shops;
    private StackPanel switches => View.Switches;
    private Button saveModules => View.SaveModules;
    private Button newShop => View.NewShop;
    private static Brush Ink => ThemePalette.Get("Ink");

    internal BusinessSetupFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        Func<PasswordBox?> activeDeveloperInput, TextBlock status,
        Action returnToLogin)
    {
        this.host = host;
        this.workspace = workspace;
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
        return View.Validate(Invalid);
    }

    private bool Invalid(Control field, string message)
    {
        host.ShowValidation(field, message);
        return false;
    }

    internal void Open()
    {
        var body = host.OpenPage(SetupPage.BusinessSetup);
        View.ResetDraft();
        View.ClearCredentials();
        View.Render(body, configureModules: false);
        host.ShowSingleAction(save, business);
    }

    private void CreateStagedBusiness()
    {
        if (!workspace.DeveloperSignedIn || !ValidateBusiness()) return;
        var password = View.SetupDeveloperPassword;
        try
        {
            long id = workspace.StageBusiness(password.Password, View.BusinessNameValue, View.BusinessTypeValue,
                View.SelectedProfile, View.OwnerUsernameValue, View.OwnerNameValue, ownerPassword.Password, View.UseExistingOwner);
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
            View.Render(body, configureModules: true);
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
        var password = View.ModuleDeveloperPassword;
        host.ClearValidation();
        if (shops.SelectedItem is not StagedShop shop)
        {
            Invalid(shops, "Select a staged business.");
            return;
        }
        if (string.IsNullOrWhiteSpace(View.OwnerUsernameValue))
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
            var rows = workspace.SaveModulesAndRefresh(password.Password, shop, flags, View.OwnerUsernameValue, ownerPassword.Password);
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
