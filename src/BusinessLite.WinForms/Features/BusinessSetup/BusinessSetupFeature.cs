using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;
using static BusinessLite.WinForms.PageElements;

namespace BusinessLite.WinForms;

// Owns business creation and the protected module configuration workflow.
internal sealed class BusinessSetupFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly BusinessSetupView businessSetupView;
    private readonly TextBox password;
    private readonly Label status;
    private readonly Action clearLicenceKey;
    private readonly Action returnToLogin;
    private readonly Action<Exception> reportTestError;

    private TextBox business => businessSetupView.BusinessName;
    private TextBox type => businessSetupView.BusinessType;
    private TextBox owner => businessSetupView.OwnerUsername;
    private TextBox ownerName => businessSetupView.OwnerName;
    private TextBox ownerPassword => businessSetupView.OwnerPassword;
    private ComboBox profile => businessSetupView.Profile;
    private Label modules => businessSetupView.Modules;
    private Button save => businessSetupView.Save;
    private CheckBox existingOwner => businessSetupView.ExistingOwner;
    private Button listShops => businessSetupView.ListShops;
    private ComboBox shops => businessSetupView.Shops;
    private CheckedListBox switches => businessSetupView.Switches;
    private Button saveModules => businessSetupView.SaveModules;
    private Button newShop => businessSetupView.NewShop;
    private static Color Ink => ThemePalette.Ink;
    private static Color Muted => ThemePalette.Muted;

    internal BusinessSetupFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        BusinessSetupView view, TextBox password, Label status,
        Action clearLicenceKey, Action returnToLogin, Action<Exception> reportTestError)
    {
        this.host = host;
        this.workspace = workspace;
        businessSetupView = view;
        this.password = password;
        this.status = status;
        this.clearLicenceKey = clearLicenceKey;
        this.returnToLogin = returnToLogin;
        this.reportTestError = reportTestError;

        profile.FormattingEnabled = true;
        profile.Format += (_, e) => { if (e.ListItem is ShopProfile selected) e.Value = SetupNavigation.ProfileLabel(selected); };
        profile.Items.AddRange(Enum.GetValues<ShopProfile>().Cast<object>().ToArray());
        profile.SelectedIndex = 0;
        profile.SelectedIndexChanged += (_, _) => { if (profile.SelectedItem is ShopProfile selected) modules.Text = DeveloperSetup.ProfileDescription(selected); };
        save.Click += (_, _) => CreateStagedBusiness();
        listShops.Click += (_, _) => ShowBusinessModules();
        newShop.Click += (_, _) => Open();
        saveModules.Click += (_, _) => SaveBusinessModules();
        shops.SelectedIndexChanged += (_, _) => LoadModules();
        existingOwner.CheckedChanged += (_, _) => ownerName.Enabled = !existingOwner.Checked;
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
        var panel = host.OpenPage(SetupPage.BusinessSetup);
        business.Clear(); type.Clear(); owner.Clear(); ownerName.Clear(); ownerPassword.Clear();
        password.Clear(); clearLicenceKey();
        var row = Row(host.ContentWidth); var details = Card("01   Business details", "Choose a profile for the shop.");
        Field(details, "Business name", business); Field(details, "Business type", type); Field(details, "Business profile", profile);
        if (profile.SelectedItem is not ShopProfile) profile.SelectedIndex = 0;
        modules.Text = DeveloperSetup.ProfileDescription((ShopProfile)profile.SelectedItem!);
        details.Controls.Add(new Label { Text = "Enabled by this profile", AutoSize = true, Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Ink });
        details.Controls.Add(modules); row.Controls.Add(details);
        var account = Card("02   Owner account", "Create an account or authorize an existing owner.");
        existingOwner.Checked = false; account.Controls.Add(existingOwner);
        Field(account, "Owner username", owner); Field(account, "Owner display name", ownerName);
        Field(account, "Owner password (12+ characters)", ownerPassword);
        row.Controls.Add(account); panel.Controls.Add(row);
        var confirmation = Card("03   Confirm and save", "Enter the developer password to save or open another protected page.", 672);
        Field(confirmation, "Developer password", password, 294);
        panel.Controls.Add(confirmation);
        host.ShowSingleAction(save, business);
    }

    private void CreateStagedBusiness()
    {
        if (!workspace.DeveloperSignedIn || !ValidateBusiness()) return;
        try
        {
            long id = workspace.StageBusiness(password.Text, business.Text, type.Text,
                (ShopProfile)profile.SelectedItem!, owner.Text, ownerName.Text, ownerPassword.Text, existingOwner.Checked);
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
            var rows = workspace.ListStagedBusinesses(password.Text);
            var panel = host.OpenPage(SetupPage.BusinessModules);
            var row = Row(host.ContentWidth); var left = Card("01   Select business", "Only unused staged businesses are editable.");
            Field(left, "Business", shops); SetShops(rows);
            left.Controls.Add(new Label { Text = "Products, Units and POS are always enabled.", AutoSize = true, MaximumSize = new Size(294, 0), ForeColor = Muted });
            Field(left, "Optional modules", switches); LoadModules(); row.Controls.Add(left);
            var right = Card("02   Confirm changes", "Both developer and business owner approval are required.");
            Field(right, "Owner username", owner); Field(right, "Owner password", ownerPassword);
            Field(right, "Developer password", password);
            row.Controls.Add(right); panel.Controls.Add(row);
            host.ShowSingleAction(saveModules, shops);
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.BusinessList, ex); reportTestError(ex); status.Text = "Business list unavailable. Confirm developer password."; }
        finally { password.Clear(); ownerPassword.Clear(); }
    }

    private void SetShops(List<StagedShop> rows, long? selectedId = null)
    {
        shops.Items.Clear(); shops.Items.AddRange(rows.Cast<object>().ToArray());
        if (rows.Count > 0) shops.SelectedIndex = selectedId.HasValue ? rows.FindIndex(x => x.Id == selectedId.Value) : 0;
    }

    private void LoadModules()
    {
        switches.Items.Clear();
        if (shops.SelectedItem is not StagedShop shop) return;
        foreach (ShopModules flag in Enum.GetValues<ShopModules>())
            if (flag != ShopModules.None) switches.Items.Add(flag, shop.Modules.HasFlag(flag));
    }

    private void SaveBusinessModules()
    {
        if (!workspace.DeveloperSignedIn) return;
        host.ClearValidation();
        if (shops.SelectedItem is not StagedShop shop) { Invalid(shops, "Select a staged business."); return; }
        if (string.IsNullOrWhiteSpace(owner.Text)) { Invalid(owner, "Enter the owner username."); return; }
        if (ownerPassword.Text.Length == 0) { Invalid(ownerPassword, "Enter the owner password."); return; }
        if (password.Text.Length == 0) { Invalid(password, "Enter the developer password."); return; }
        try
        {
            ShopModules flags = ShopModules.None;
            foreach (ShopModules flag in switches.CheckedItems) flags |= flag;
            SetShops(workspace.SaveModulesAndRefresh(password.Text, shop, flags, owner.Text, ownerPassword.Text), shop.Id);
            LoadModules(); status.Text = "Modules saved.";
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.ModuleSave, ex); status.Text = "Module save denied. Check credentials, dependencies or refresh the business list."; }
        finally { password.Clear(); ownerPassword.Clear(); }
    }

    private bool RequirePasswordInput()
    {
        if (password.Text.Length > 0) return true;
        return Invalid(password, "Enter the developer password on this page to continue.");
    }
}
