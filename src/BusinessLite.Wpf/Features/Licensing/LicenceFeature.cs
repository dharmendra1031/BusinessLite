using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

// Coordinates licence operations and reauthentication without accessing the shell.
internal sealed class LicenceFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly OfflineLicense licence;
    private readonly Func<PasswordBox?> activeDeveloperInput;
    private readonly TextBlock status;

    internal LicenceView View { get; } = new();

    internal FrameworkElement[] ControlsToDetach =>
        [View.LicencePage, View.ActivateLicence, View.RefreshLicence];

    internal FrameworkElement[] StyledControls =>
        [.. ControlsToDetach, View.ComputerId, View.LicenceKey, View.LicenceStatus, View.DeveloperPassword];

    internal void ResetPageState()
    {
        View.ClearCredentials();
        View.ActivateLicence.IsDefault = false;
        View.RefreshLicence.IsDefault = false;
    }

    internal LicenceFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        OfflineLicense licence, Func<PasswordBox?> activeDeveloperInput, TextBlock status)
    {
        this.host = host;
        this.workspace = workspace;
        this.licence = licence;
        this.activeDeveloperInput = activeDeveloperInput;
        this.status = status;

        View.LicencePage.Click += (_, _) => Open();
        View.ActivateLicence.Click += (_, _) => Execute(activate: true);
        View.RefreshLicence.Click += (_, _) => Execute(activate: false);
    }

    private void Open()
    {
        if (!workspace.DeveloperSignedIn) return;
        var developerPassword = activeDeveloperInput();
        if (developerPassword is null)
            return;
        if (developerPassword.Password.Length == 0)
        {
            host.ShowValidation(developerPassword, "Enter the developer password on this page to continue.");
            return;
        }

        if (!ConfirmAccess(developerPassword)) return;

        var panel = host.OpenPage(SetupPage.Licence);
        View.ClearCredentials();
        View.Render(panel);
        host.ShowActions(View.ActivateLicence, View.RefreshLicence, View.ActivateLicence, View.LicenceKey);
        View.Show(licence, licence.Check());
        host.RefreshLayout();
        host.FocusField(View.LicenceKey);
    }

    private bool ConfirmAccess(PasswordBox developerPassword)
    {
        try
        {
            if (workspace.ConfirmDeveloper(developerPassword.Password)) return true;
            status.Text = "Developer authentication failed.";
        }
        catch (Exception exception)
        {
            LocalDiagnostics.Record(DiagnosticOperation.LicenceVerification, exception);
            status.Text = "Developer authentication unavailable.";
        }
        finally
        {
            developerPassword.Clear();
        }

        return false;
    }

    private void Execute(bool activate)
    {
        if (!workspace.DeveloperSignedIn || View.Parent is null)
            return;
        var developerPassword = View.DeveloperPassword;
        host.ClearValidation();
        if (developerPassword.Password.Length == 0)
        {
            host.ShowValidation(developerPassword, "Enter the developer password.");
            return;
        }

        if (activate && string.IsNullOrWhiteSpace(View.LicenceKey.Text))
        {
            host.ShowValidation(View.LicenceKey, "Paste the signed licence key.");
            return;
        }

        if (!ConfirmAccess(developerPassword))
        {
            View.LicenceKey.Clear();
            return;
        }

        try
        {
            var result = activate ? licence.Activate(View.LicenceKey.Text.Trim()) : licence.Check();
            View.Show(licence, result);
            status.Text = result.IsValid
                ? "Licence verified. Business setup is still required."
                : "Licence not valid; billing remains disabled.";
        }
        finally
        {
            View.LicenceKey.Clear();
        }
    }
}
