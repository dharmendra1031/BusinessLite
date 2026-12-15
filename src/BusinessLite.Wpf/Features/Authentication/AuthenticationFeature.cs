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
    private readonly Action showDeveloperDashboard;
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

    internal AuthenticationFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        TextBlock status, Action showDeveloperDashboard,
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
        OwnerBusinesses.ItemsSource = null;
        View.ClearUsername();
        View.DeveloperName.Clear();
        View.Password.Clear();

        bool fresh = !File.Exists(workspace.DatabasePath);
        var body = host.OpenPage(fresh ? SetupPage.Commission : SetupPage.DeveloperLogin);
        View.Render(body, status, fresh, ownerMode: false);
        host.CompleteInlinePage(fresh ? View.Commission : View.Login, fresh ? View.DeveloperName : View.Username);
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

        OwnerBusinesses.ItemsSource = null;
        View.ClearUsername();
        View.DeveloperName.Clear();
        View.Password.Clear();

        var body = host.OpenPage(SetupPage.OwnerLogin);
        View.Render(body, status, fresh: false, ownerMode: true, setupRequired: setupRequired);
        host.CompleteInlinePage(setupRequired ? null : View.OwnerLogin, View.Username);
    }

    private void OwnerSignIn()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is not null) return;
        host.ClearValidation();
        if (string.IsNullOrWhiteSpace(View.UsernameValue))
        {
            host.ShowValidation(View.Username, ShopUi.Text("Enter the owner username.", "अपना लॉगिन नाम डालें।"));
            return;
        }
        if (View.Password.Password.Length == 0)
        {
            host.ShowValidation(View.Password, ShopUi.Text("Enter the owner password.", "अपना पासवर्ड डालें।"));
            return;
        }
        try
        {
            workspace.SignInOwner(View.UsernameValue, View.Password.Password);
            ShowOwnerSelection();
        }
        catch (Exception ex)
        {
            ReturnAfterOwnerFailure(DiagnosticOperation.OwnerLogin, ex);
        }
        finally
        {
            View.Password.Clear();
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
            OwnerSelect.Content = ShopUi.Text("Open shop", "दुकान खोलें");
            OwnerSelect.MinHeight = 48;
            host.ShowSingleAction(OwnerSelect, OwnerBusinesses);
        }
        catch (Exception ex)
        {
            ReturnAfterOwnerFailure(DiagnosticOperation.OwnerSelection, ex);
        }
        finally
        {
            View.Password.Clear();
        }
    }

    private void OpenOwnerBusiness()
    {
        if (!workspace.OwnerMode || workspace.DeveloperSignedIn || workspace.OwnerSession is null) return;
        host.ClearValidation();
        if (OwnerBusinesses.SelectedItem is not OwnerBusinessPreview shop)
        {
            host.ShowValidation(OwnerBusinesses, ShopUi.Text("Select a business.", "दुकान चुनें।"));
            return;
        }
        try
        {
            var selected = workspace.SelectOwnerBusiness(shop.BusinessId, shop.LocationId);
            OwnerBusinesses.ItemsSource = null;
            showDashboard(selected);
        }
        catch (Exception ex)
        {
            ReturnAfterOwnerFailure(DiagnosticOperation.OwnerSelection, ex);
        }
        finally
        {
            View.Password.Clear();
        }
    }

    private void ReturnAfterOwnerFailure(DiagnosticOperation operation, Exception exception)
    {
        LocalDiagnostics.Record(operation, exception);
        OwnerLoginPage();
        status.Text = ShopUi.Text("Owner access denied or unavailable. Check your login or contact support.", "दुकान नहीं खुली। लॉगिन नाम और पासवर्ड जांचें या सहायता लें।");
    }

    private void CommissionInstallation()
    {
        if (!View.Commission.IsVisible || !Validate(true)) return;
        var previousCursor = System.Windows.Input.Mouse.OverrideCursor;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            workspace.Commission(View.UsernameValue, View.DeveloperNameValue, View.Password.Password);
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
            View.Password.Clear();
            View.ConfirmPassword.Clear();
            System.Windows.Input.Mouse.OverrideCursor = previousCursor;
        }
    }

    private void SignInDeveloper()
    {
        if (!View.Login.IsVisible || !Validate(false)) return;
        var previousCursor = System.Windows.Input.Mouse.OverrideCursor;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            if (!workspace.SignInDeveloper(View.UsernameValue, View.Password.Password))
            {
                host.ShowValidation(View.Password, "Sign in unsuccessful. Check your username and password. If temporarily locked, wait before retrying.");
                return;
            }
            showDeveloperDashboard();
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Record(DiagnosticOperation.DeveloperLogin, ex);
            status.Foreground = ThemePalette.Get("ErrorText");
            status.Text = "Sign in unavailable. Check the local database or contact your administrator.";
        }
        finally
        {
            View.Password.Clear();
            System.Windows.Input.Mouse.OverrideCursor = previousCursor;
        }
    }
}
