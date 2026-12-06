using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;
using static BusinessLite.Wpf.PageElements;

namespace BusinessLite.Wpf;

// Owns installation commissioning, sign-in and authorized business selection.
internal sealed class AuthenticationFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly TextBlock status;
    private readonly Action clearOtherSecrets;
    private readonly Action showBusinessPage;
    private readonly Action<OwnerBusinessPreview> showDashboard;

    internal LoginView View { get; } = new();
    internal Button Logout { get; } = new() { Content = "Logout" };
    internal Button OwnerSelect { get; } = new() { Content = "Open business preview" };
    internal Button OwnerBack { get; } = new() { Content = "Back to sign in" };
    internal Button OwnerSwitch { get; } = new() { Content = "Switch business" };
    internal ComboBox OwnerBusinesses { get; } = new();

    private LoginView loginView => View;
    private TextBox username => View.Username;
    private PasswordBox password => View.Password;
    private TextBox developerName => View.DeveloperName;
    private Button commission => View.Commission;
    private Button login => View.Login;
    private Button ownerEntry => View.OwnerEntry;
    private Button ownerLogin => View.OwnerLogin;
    private Button ownerSelect => OwnerSelect;
    private ComboBox ownerBusinesses => OwnerBusinesses;
    private static Brush Muted => ThemePalette.Get("Muted");

    internal AuthenticationFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        TextBlock status, Action clearOtherSecrets, Action showBusinessPage,
        Action<OwnerBusinessPreview> showDashboard)
    {
        this.host = host;
        this.workspace = workspace;
        this.status = status;
        this.clearOtherSecrets = clearOtherSecrets;
        this.showBusinessPage = showBusinessPage;
        this.showDashboard = showDashboard;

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
        workspace.Reset(); ownerBusinesses.ItemsSource = null; password.Clear(); clearOtherSecrets();
        bool fresh = !File.Exists(workspace.DatabasePath);
        var body = host.OpenPage(fresh ? SetupPage.Commission : SetupPage.DeveloperLogin);
        var card = Card(body, body, fresh ? "First-time setup" : "Developer sign in",
            fresh ? "Create a new local test database. Existing databases are never replaced." : "Enter your developer credentials to manage this installation.", 440);
        Field(card, "Username", username, 400); Field(card, "Password", password, 400);
        if (fresh) { Field(card, "Developer display name", developerName, 400); Primary(card, commission); }
        else { Primary(card, login); Primary(card, ownerEntry); }
        commission.IsDefault = fresh; login.IsDefault = !fresh;
        card.Children.Add(status); body.Children.Add(Copy("Development environment  •  No live billing", 13, Muted));
        host.CompleteInlinePage(fresh ? commission : login, username);
    }

    internal void OwnerLoginPage()
    {
        if (!workspace.BeginOwnerLogin()) return;
        ownerBusinesses.ItemsSource = null;
        loginView.ClearUsername(); password.Clear(); clearOtherSecrets();
        var body = host.OpenPage(SetupPage.OwnerLogin);
        commission.IsDefault = false; login.IsDefault = false;
        var card = Card(body, body, "Welcome to your shop", "Sign in with your business owner account.", 440);
        Field(card, "Owner username", username, 400); Field(card, "Password", password, 400);
        Primary(card, ownerLogin); card.Children.Add(status);
        host.CompleteInlinePage(ownerLogin, username);
    }

    private void OwnerSignIn()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is not null) return;
        host.ClearValidation();
        if (string.IsNullOrWhiteSpace(loginView.UsernameValue)) { host.ShowValidation(username, "Enter the owner username."); return; }
        if (password.Password.Length == 0) { host.ShowValidation(password, "Enter the owner password."); return; }
        try
        {
            workspace.SignInOwner(loginView.UsernameValue, password.Password);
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
            var body = host.OpenPage(SetupPage.OwnerSelection);
            var card = Card(body, body, "Your businesses", "Select an authorized shop and location. No password re-entry required.", 440);
            ownerBusinesses.ItemsSource = rows; ownerBusinesses.SelectedIndex = 0;
            Field(card, "Business and location", ownerBusinesses, 400);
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
            ownerBusinesses.ItemsSource = null;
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
            workspace.Commission(loginView.UsernameValue, loginView.DeveloperNameValue, password.Password);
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
            if (!workspace.SignInDeveloper(loginView.UsernameValue, password.Password))
            { status.Text = "Login denied. Check credentials or temporary lockout."; return; }
            showBusinessPage();
        }
        catch (Exception ex) { LocalDiagnostics.Record(DiagnosticOperation.DeveloperLogin, ex); status.Text = "Login unavailable. Check database and input."; }
        finally { password.Clear(); }
    }
}
