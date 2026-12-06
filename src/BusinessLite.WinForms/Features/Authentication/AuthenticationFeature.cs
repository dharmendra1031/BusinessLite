using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;
using static BusinessLite.WinForms.PageElements;

namespace BusinessLite.WinForms;

// Owns installation commissioning, sign-in and authorized business selection.
internal sealed class AuthenticationFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly Label status;
    private readonly Action clearOtherSecrets;
    private readonly Action showBusinessPage;
    private readonly Action<OwnerBusinessPreview> showDashboard;
    private readonly Action<Exception> reportTestError;

    internal LoginView View { get; } = new();
    internal Button Logout { get; } = new() { Text = "Logout", AutoSize = true };
    internal Button OwnerSelect { get; } = new() { Text = "Open business preview" };
    internal Button OwnerBack { get; } = new() { Text = "Back to sign in" };
    internal Button OwnerSwitch { get; } = new() { Text = "Switch business" };
    internal ComboBox OwnerBusinesses { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList };

    private LoginView loginView => View;
    private TextBox username => View.Username;
    private TextBox password => View.Password;
    private TextBox developerName => View.DeveloperName;
    private Button commission => View.Commission;
    private Button login => View.Login;
    private Button ownerEntry => View.OwnerEntry;
    private Button ownerLogin => View.OwnerLogin;
    private Button ownerSelect => OwnerSelect;
    private ComboBox ownerBusinesses => OwnerBusinesses;
    private static Color Muted => ThemePalette.Muted;

    internal AuthenticationFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        Label status, Action clearOtherSecrets, Action showBusinessPage,
        Action<OwnerBusinessPreview> showDashboard, Action<Exception> reportTestError)
    {
        this.host = host;
        this.workspace = workspace;
        this.status = status;
        this.clearOtherSecrets = clearOtherSecrets;
        this.showBusinessPage = showBusinessPage;
        this.showDashboard = showDashboard;
        this.reportTestError = reportTestError;

        View.Commission.Click += (_, _) => CommissionInstallation();
        View.Login.Click += (_, _) => SignInDeveloper();
        View.OwnerEntry.Click += (_, _) => OwnerLoginPage();
        View.OwnerLogin.Click += (_, _) => OwnerSignIn();
        Logout.Click += (_, _) => LoginPage();
        OwnerBack.Click += (_, _) => LoginPage();
        OwnerSelect.Click += (_, _) => OpenOwnerBusiness();
        OwnerSwitch.Click += (_, _) => ShowOwnerSelection();
    }

    private bool Validate(bool fresh)
    {
        host.ClearValidation();
        return View.Validate(fresh, (field, message) =>
        {
            host.ShowValidation(field, message);
            return false;
        });
    }

    internal void LoginPage()
    {
        workspace.Reset(); ownerBusinesses.Items.Clear(); password.Clear(); clearOtherSecrets();
        bool fresh = !File.Exists(workspace.DatabasePath);
        var panel = host.OpenPage(fresh ? SetupPage.Commission : SetupPage.DeveloperLogin);
        var card = Card(fresh ? "First-time setup" : "Developer sign in",
            fresh ? "Create a new local test database. Existing databases are never replaced." : "Enter your developer credentials to manage this installation.", 440);
        Field(card, "Username", username, 400); Field(card, "Password", password, 400);
        if (fresh)
        {
            Field(card, "Developer display name", developerName, 400);
            Primary(card, commission);
        }
        else { Primary(card, login); Primary(card, ownerEntry); }
        card.Controls.Add(status); panel.Controls.Add(card);
        panel.Controls.Add(new Label { Text = "Development environment  •  No live billing", AutoSize = true, ForeColor = Muted });
        host.CompleteInlinePage(fresh ? commission : login, username);
    }

    internal void OwnerLoginPage()
    {
        if (!workspace.BeginOwnerLogin()) return;
        ownerBusinesses.Items.Clear();
        username.Clear(); password.Clear(); clearOtherSecrets();
        var panel = host.OpenPage(SetupPage.OwnerLogin);
        var card = Card("Welcome to your shop", "Sign in with your business owner account.", 440);
        Field(card, "Owner username", username, 400); Field(card, "Password", password, 400);
        Primary(card, ownerLogin); card.Controls.Add(status); panel.Controls.Add(card);
        host.CompleteInlinePage(ownerLogin, username);
    }

    private void OwnerSignIn()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is not null) return;
        host.ClearValidation();
        if (string.IsNullOrWhiteSpace(username.Text)) { host.ShowValidation(username, "Enter the owner username."); return; }
        if (password.Text.Length == 0) { host.ShowValidation(password, "Enter the owner password."); return; }
        try
        {
            workspace.SignInOwner(username.Text, password.Text);
            ShowOwnerSelection();
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.OwnerLogin, ex); OwnerLoginPage(); status.Text = "Owner access denied or unavailable."; }
        finally { password.Clear(); }
    }

    private void ShowOwnerSelection()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is null) return;
        try
        {
            var rows = workspace.ListOwnerBusinesses();
            var panel = host.OpenPage(SetupPage.OwnerSelection);
            var card = Card("Your businesses", "Select an authorized shop and location. No password re-entry required.", 440);
            ownerBusinesses.Items.Clear(); ownerBusinesses.Items.AddRange(rows.Cast<object>().ToArray());
            ownerBusinesses.SelectedIndex = 0;
            Field(card, "Business and location", ownerBusinesses, 400);
            panel.Controls.Add(card);
            host.ShowSingleAction(ownerSelect, ownerBusinesses);
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.OwnerSelection, ex); OwnerLoginPage(); status.Text = "Owner access denied or unavailable."; }
        finally { password.Clear(); }
    }

    private void OpenOwnerBusiness()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is null) return;
        host.ClearValidation();
        if (ownerBusinesses.SelectedItem is not OwnerBusinessPreview shop) { host.ShowValidation(ownerBusinesses, "Select a business."); return; }
        try
        {
            var selected = workspace.SelectOwnerBusiness(shop.BusinessId, shop.LocationId);
            ownerBusinesses.Items.Clear();
            showDashboard(selected);
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.OwnerSelection, ex); OwnerLoginPage(); status.Text = "Owner access denied or unavailable."; }
        finally { password.Clear(); }
    }

    private void CommissionInstallation()
    {
        if (!Validate(true)) return;
        try
        {
            workspace.Commission(username.Text, developerName.Text, password.Text);
            LoginPage(); status.Text = "New test database initialized. Sign in.";
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.InstallationSetup, ex); status.Text = "Initialization failed. Existing data was not replaced."; }
        finally { password.Clear(); }
    }

    private void SignInDeveloper()
    {
        if (!Validate(false)) return;
        try
        {
            if (!workspace.SignInDeveloper(username.Text, password.Text))
            { status.Text = "Login denied. Check credentials or temporary lockout."; return; }
            showBusinessPage();
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.DeveloperLogin, ex); reportTestError(ex); LoginPage(); status.Text = "Login unavailable. Check database and input."; }
        finally { password.Clear(); }
    }
}
