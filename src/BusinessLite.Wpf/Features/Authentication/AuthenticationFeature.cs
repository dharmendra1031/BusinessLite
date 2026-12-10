using System.IO;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Owns installation commissioning, sign-in and authorized business selection.
internal sealed class AuthenticationFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly TextBlock status;
    private readonly Action<string> showDeveloperDashboard;
    private readonly Action<OwnerBusinessPreview> showDashboard;

    internal LoginView View { get; } = new();
    internal Button Logout { get; } = new() { Content = "Sign out" };
    internal Button OwnerSelect { get; } = new() { Content = "Open business preview" };
    internal Button OwnerBack { get; } = new() { Content = "Back to sign in" };
    internal Button OwnerSwitch { get; } = new() { Content = "Switch business" };
    internal OwnerSelectionView SelectionView { get; } = new();
    internal ComboBox OwnerBusinesses => SelectionView.BusinessSelector;

    internal FrameworkElement[] ControlsToDetach => [Logout, OwnerSelect, OwnerBack, OwnerSwitch];

    internal FrameworkElement[] StyledControls =>
    [
        .. ControlsToDetach, View.Username, View.Password, View.ConfirmPassword, View.DeveloperName,
        View.Commission, View.Login, View.OwnerLogin, OwnerBusinesses
    ];

    internal void ResetPageState()
    {
        View.Password.Clear();
        View.ConfirmPassword.Clear();
        View.Commission.IsDefault = false;
        View.Login.IsDefault = false;
        View.OwnerLogin.IsDefault = false;
        OwnerSelect.IsDefault = false;
    }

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

    internal AuthenticationFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        TextBlock status, Action<string> showDeveloperDashboard,
        Action<OwnerBusinessPreview> showDashboard)
    {
        this.host = host;
        this.workspace = workspace;
        this.status = status;
        this.showDeveloperDashboard = showDeveloperDashboard;
        this.showDashboard = showDashboard;

        View.Commission.Click += (_, _) => CommissionInstallation();
        View.Login.Click += (_, _) => SignInDeveloper();
        View.OwnerEntry.Click += (_, _) => LoginPage();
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
        workspace.Reset();
        OwnerLoginPage();
    }

    internal void DeveloperLoginPage()
    {
        if (workspace.DeveloperSignedIn || workspace.OwnerSession is not null)
            return;
        workspace.Reset();
        ownerBusinesses.ItemsSource = null;
        loginView.ClearUsername();
        developerName.Clear();
        password.Clear();

        bool fresh = !File.Exists(workspace.DatabasePath);
        var body = host.OpenPage(fresh ? SetupPage.Commission : SetupPage.DeveloperLogin);
        View.Render(body, status, fresh, ownerMode: false);
        host.CompleteInlinePage(fresh ? commission : login, fresh ? developerName : username);
    }

    internal void OwnerLoginPage()
    {
        if (workspace.DeveloperSignedIn)
            return;
        bool setupRequired = !File.Exists(workspace.DatabasePath);
        if (setupRequired)
            workspace.Reset();
        else if (!workspace.BeginOwnerLogin())
            return;

        ownerBusinesses.ItemsSource = null;
        loginView.ClearUsername();
        developerName.Clear();
        password.Clear();

        var body = host.OpenPage(SetupPage.OwnerLogin);
        View.Render(body, status, fresh: false, ownerMode: true, setupRequired: setupRequired);
        host.CompleteInlinePage(setupRequired ? null : ownerLogin, username);
    }

    private void OwnerSignIn()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is not null) return;
        host.ClearValidation();
        if (string.IsNullOrWhiteSpace(loginView.UsernameValue))
        {
            host.ShowValidation(username, "Enter the owner username.");
            return;
        }
        if (password.Password.Length == 0)
        {
            host.ShowValidation(password, "Enter the owner password.");
            return;
        }
        try
        {
            workspace.SignInOwner(loginView.UsernameValue, password.Password);
            ShowOwnerSelection();
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.OwnerLogin, ex);
            OwnerLoginPage();
            status.Text = "Owner access denied or unavailable.";
        }
        finally
        {
            password.Clear();
        }
    }

    private void ShowOwnerSelection()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is null) return;
        try
        {
            var rows = workspace.ListOwnerBusinesses();
            var body = host.OpenPage(SetupPage.OwnerSelection);
            SelectionView.Render(body, rows);
            host.ShowSingleAction(ownerSelect, ownerBusinesses);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.OwnerSelection, ex);
            OwnerLoginPage();
            status.Text = "Owner access denied or unavailable.";
        }
        finally
        {
            password.Clear();
        }
    }

    private void OpenOwnerBusiness()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is null) return;
        host.ClearValidation();
        if (ownerBusinesses.SelectedItem is not OwnerBusinessPreview shop)
        {
            host.ShowValidation(ownerBusinesses, "Select a business.");
            return;
        }
        try
        {
            var selected = workspace.SelectOwnerBusiness(shop.BusinessId, shop.LocationId);
            ownerBusinesses.ItemsSource = null;
            showDashboard(selected);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.OwnerSelection, ex);
            OwnerLoginPage();
            status.Text = "Owner access denied or unavailable.";
        }
        finally
        {
            password.Clear();
        }
    }

    private void CommissionInstallation()
    {
        if (!commission.IsVisible || !Validate(true)) return;
        var previousCursor = System.Windows.Input.Mouse.OverrideCursor;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            workspace.Commission(loginView.UsernameValue, loginView.DeveloperNameValue, password.Password);
            DeveloperLoginPage();
            status.Foreground = ThemePalette.Get("SuccessText");
            status.Text = "Test installation created successfully. Sign in with your developer account.";
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.InstallationSetup, ex);
            status.Foreground = ThemePalette.Get("ErrorText");
            status.Text = "Installation could not be created. Existing data was not replaced.";
        }
        finally
        {
            password.Clear();
            View.ConfirmPassword.Clear();
            System.Windows.Input.Mouse.OverrideCursor = previousCursor;
        }
    }

    private void SignInDeveloper()
    {
        if (!login.IsVisible || !Validate(false)) return;
        var previousCursor = System.Windows.Input.Mouse.OverrideCursor;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            if (!workspace.SignInDeveloper(loginView.UsernameValue, password.Password))
            {
                host.ShowValidation(password, "Sign in unsuccessful. Check your username and password. If temporarily locked, wait before retrying.");
                return;
            }
            showDeveloperDashboard(password.Password);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.DeveloperLogin, ex);
            status.Foreground = ThemePalette.Get("ErrorText");
            status.Text = "Sign in unavailable. Check the local database or contact your administrator.";
        }
        finally
        {
            password.Clear();
            System.Windows.Input.Mouse.OverrideCursor = previousCursor;
        }
    }
}
