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
    private readonly TextBlock status;
    private readonly Action returnToLogin;

    internal FrameworkElement[] ControlsToDetach =>
        [View.Save, View.ListShops, View.SaveModules, View.CompleteSetup, View.NewShop];

    internal FrameworkElement[] StyledControls =>
    [
        .. ControlsToDetach, View.BusinessName, View.BusinessType, View.OwnerUsername,
        View.OwnerName, View.OwnerPassword, View.ConfirmOwnerPassword, View.Profile, View.Modules, View.ExistingOwner,
        View.Shops, View.Switches
    ];

    internal void ResetPageState()
    {
        View.ClearCredentials();
        View.Save.IsDefault = false;
        View.SaveModules.IsDefault = false;
        View.CompleteSetup.IsDefault = false;
    }

    private static Brush Ink => ThemePalette.Get("Ink");

    internal BusinessSetupFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        TextBlock status,
        Action returnToLogin)
    {
        this.host = host;
        this.workspace = workspace;
        this.status = status;
        this.returnToLogin = returnToLogin;

        View.Save.Click += (_, _) => CreateStagedBusiness();
        View.ListShops.Click += (_, _) => ShowBusinessModules();
        View.NewShop.Click += (_, _) => Open();
        View.SaveModules.Click += (_, _) => SaveBusinessModules();
        View.CompleteSetup.Click += (_, _) => SaveBusinessModules(complete: true);
        View.Shops.SelectionChanged += (_, _) => LoadModules();
        View.ExistingOwner.Checked += (_, _) => { View.UpdateOwnerFields(); host.RefreshTabOrder(); };
        View.ExistingOwner.Unchecked += (_, _) => { View.UpdateOwnerFields(); host.RefreshTabOrder(); };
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
        if (!workspace.DeveloperSignedIn) return;
        try { workspace.CheckDeveloperSession(); }
        catch (UnauthorizedAccessException ex) { returnToLogin(); status.Text = ex.Message; return; }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.BusinessSetup, ex); status.Text = "Business setup unavailable."; return; }
        var body = host.OpenPage(SetupPage.BusinessSetup);
        View.ResetDraft();
        View.ClearCredentials();
        View.Render(body, configureModules: false);
        host.ShowSingleAction(View.Save, View.BusinessName);
    }

    private void CreateStagedBusiness()
    {
        if (!workspace.DeveloperSignedIn || !ValidateBusiness()) return;
        long id;
        try
        {
            id = workspace.StageBusiness(View.BusinessNameValue, View.BusinessTypeValue,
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
            status.Text = ex.Message;
            return;
        }
        catch (ArgumentException ex) when (ex.ParamName == "ownerUsername")
        {
            Invalid(View.OwnerUsername, "Username already exists. Choose another username or use the existing owner.");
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
            View.ClearCredentials();
        }

        View.ResetDraft();
        host.FocusField(View.BusinessName);
        status.Text = $"Business {id} saved — setup incomplete; billing disabled.";
    }

    private void ShowBusinessModules()
    {
        if (!workspace.DeveloperSignedIn) return;
        try
        {
            var rows = workspace.ListStagedBusinesses();
            var body = host.OpenPage(SetupPage.BusinessModules);
            View.Render(body, configureModules: true);
            View.Shops.ItemsSource = rows;
            View.Shops.SelectedIndex = rows.Count > 0 ? 0 : -1;
            LoadModules();
            host.ShowActions(View.SaveModules, View.CompleteSetup, View.SaveModules, View.Shops);
        }
        catch (UnauthorizedAccessException ex)
        {
            returnToLogin();
            status.Text = ex.Message;
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.BusinessList, ex);
            status.Text = "Business list unavailable.";
        }
        finally
        {
            View.ClearCredentials();
        }
    }

    private void LoadModules()
    {
        View.Switches.Children.Clear();
        var shop = View.Shops.SelectedItem as StagedShop;
        View.SaveModules.IsEnabled = shop is { SetupComplete: false };
        View.CompleteSetup.IsEnabled = View.SaveModules.IsEnabled;
        View.Switches.IsEnabled = View.SaveModules.IsEnabled;
        if (shop is null) return;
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

    private void SaveBusinessModules(bool complete = false)
    {
        if (!workspace.DeveloperSignedIn) return;
        host.ClearValidation();
        if (View.Shops.SelectedItem is not StagedShop shop)
        {
            Invalid(View.Shops, "Select a staged business.");
            return;
        }
        if (shop.SetupComplete) return;
        ShopModules flags = SelectedModules();
        if (complete && flags != shop.Modules)
        {
            status.Text = "Save module changes before completing setup.";
            return;
        }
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
        try
        {
            var rows = complete
                ? workspace.CompleteBusiness(shop, View.OwnerUsernameValue, View.OwnerPassword.Password)
                : workspace.SaveModulesAndRefresh(shop, flags, View.OwnerUsernameValue, View.OwnerPassword.Password);
            View.Shops.ItemsSource = rows;
            View.Shops.SelectedItem = rows.First(x => x.Id == shop.Id);
            LoadModules();
            status.Text = complete ? "Business setup completed." : "Modules saved.";
        }
        catch (DeveloperSessionExpiredException ex)
        {
            returnToLogin();
            status.Text = ex.Message;
        }
        catch (ExistingOwnerAuthorizationException)
        {
            Invalid(View.OwnerPassword, "Business owner authorization failed.");
        }
        catch (InvalidOperationException ex) when (complete)
        {
            status.Text = ex.Message;
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.ModuleSave, ex);
            status.Text = "Module save denied. Check credentials, dependencies or refresh the business list.";
        }
        finally
        {
            View.ClearCredentials();
        }
    }
}
