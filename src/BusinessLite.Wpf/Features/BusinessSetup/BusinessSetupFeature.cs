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

        View.Save.Click += (_, _) => CreateStagedBusiness();
        View.ListShops.Click += (_, _) => ShowBusinessModules();
        View.NewShop.Click += (_, _) => Open();
        View.SaveModules.Click += (_, _) => SaveBusinessModules();
        View.Shops.SelectionChanged += (_, _) => LoadModules();
        View.ExistingOwner.Checked += (_, _) => View.OwnerName.IsEnabled = false;
        View.ExistingOwner.Unchecked += (_, _) => View.OwnerName.IsEnabled = true;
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
        host.ShowSingleAction(View.Save, View.BusinessName);
    }

    private void CreateStagedBusiness()
    {
        if (!workspace.DeveloperSignedIn || !ValidateBusiness()) return;
        var password = View.SetupDeveloperPassword;
        long id;
        try
        {
            id = workspace.StageBusiness(password.Password, View.BusinessNameValue, View.BusinessTypeValue,
                View.SelectedProfile, View.OwnerUsernameValue, View.OwnerNameValue, View.OwnerPassword.Password, View.UseExistingOwner);
        }
        catch (ExistingOwnerAuthorizationException ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex);
            Invalid(View.OwnerPassword, "Existing owner authorization failed. Check the owner username and password.");
            return;
        }
        catch (UnauthorizedAccessException ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex);
            returnToLogin();
            status.Text = "Developer authentication failed.";
            return;
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex);
            status.Text = "Setup failed. No partial business was saved.";
            return;
        }
        finally
        {
            password.Clear();
            View.OwnerPassword.Clear();
        }

        View.ResetDraft();
        host.FocusField(View.BusinessName);
        status.Text = $"Business {id} saved — setup incomplete; billing disabled.";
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
            View.Shops.ItemsSource = rows;
            View.Shops.SelectedIndex = rows.Count > 0 ? 0 : -1;
            LoadModules();
            host.ShowSingleAction(View.SaveModules, View.Shops);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessList, ex);
            status.Text = "Business list unavailable. Confirm developer password.";
        }
        finally
        {
            password.Clear();
            View.OwnerPassword.Clear();
        }
    }

    private void LoadModules()
    {
        View.Switches.Children.Clear();
        if (View.Shops.SelectedItem is not StagedShop shop) return;
        foreach (ShopModules flag in Enum.GetValues<ShopModules>())
        {
            if (flag == ShopModules.None)
                continue;

            var box = new CheckBox
            {
                Content = SetupNavigation.ModuleLabel(flag),
                Tag = flag,
                IsChecked = shop.Modules.HasFlag(flag),
                Margin = new Thickness(0, 3, 0, 3),
                Foreground = Ink
            };
            box.Checked += (_, _) => ShowModuleDependency();
            box.Unchecked += (_, _) => ShowModuleDependency();
            View.Switches.Children.Add(box);
        }
        host.RefreshTabOrder();
    }

    private ShopModules SelectedModules()
    {
        ShopModules flags = ShopModules.None;
        foreach (CheckBox box in View.Switches.Children)
        {
            if (box.IsChecked == true)
                flags |= (ShopModules)box.Tag;
        }
        return flags;
    }

    private void ShowModuleDependency()
    {
        status.Text = DeveloperSetup.ModuleDependencyError(SelectedModules()) ?? "";
    }

    private void SaveBusinessModules()
    {
        if (!workspace.DeveloperSignedIn) return;
        var password = View.ModuleDeveloperPassword;
        host.ClearValidation();
        if (View.Shops.SelectedItem is not StagedShop shop)
        {
            Invalid(View.Shops, "Select a staged business.");
            return;
        }
        ShopModules flags = SelectedModules();
        if (DeveloperSetup.ModuleDependencyError(flags) is string error)
        {
            status.Text = error;
            return;
        }
        if (string.IsNullOrWhiteSpace(View.OwnerUsernameValue))
        {
            Invalid(View.OwnerUsername, "Enter the owner username.");
            return;
        }
        if (View.OwnerPassword.Password.Length == 0)
        {
            Invalid(View.OwnerPassword, "Enter the owner password.");
            return;
        }
        if (password.Password.Length == 0)
        {
            Invalid(password, "Enter the developer password.");
            return;
        }
        try
        {
            var rows = workspace.SaveModulesAndRefresh(password.Password, shop, flags, View.OwnerUsernameValue, View.OwnerPassword.Password);
            View.Shops.ItemsSource = rows;
            View.Shops.SelectedItem = rows.First(x => x.Id == shop.Id);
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
            View.OwnerPassword.Clear();
        }
    }
}
