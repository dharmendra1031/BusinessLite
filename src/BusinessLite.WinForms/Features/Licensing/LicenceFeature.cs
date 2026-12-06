using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.WinForms;

// Coordinates licence operations and reauthentication without accessing the shell.
internal sealed class LicenceFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly OfflineLicense licence;
    private readonly TextBox developerPassword;
    private readonly TextBox ownerPassword;
    private readonly Label status;

    internal LicenceView View { get; } = new();

    internal LicenceFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        OfflineLicense licence, TextBox developerPassword, TextBox ownerPassword, Label status)
    {
        this.host = host;
        this.workspace = workspace;
        this.licence = licence;
        this.developerPassword = developerPassword;
        this.ownerPassword = ownerPassword;
        this.status = status;

        View.LicencePage.Click += (_, _) => Open();
        View.ActivateLicence.Click += (_, _) => Execute(activate: true);
        View.RefreshLicence.Click += (_, _) => Execute(activate: false);
    }

    private void Open()
    {
        if (!workspace.DeveloperSignedIn) return;
        if (developerPassword.Text.Length == 0)
        {
            host.ShowValidation(developerPassword, "Enter the developer password on this page to continue.");
            return;
        }

        if (!ConfirmAccess()) return;

        var panel = host.OpenPage(SetupPage.Licence);
        ownerPassword.Clear();
        View.LicenceKey.Clear();
        View.Render(panel, developerPassword);
        host.ShowActions(View.ActivateLicence, View.RefreshLicence, View.ActivateLicence, View.LicenceKey);
        View.Show(licence, licence.Check());
        host.RefreshLayout();
        host.FocusField(View.LicenceKey);
    }

    private bool ConfirmAccess()
    {
        try
        {
            if (workspace.ConfirmDeveloper(developerPassword.Text)) return true;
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
        host.ClearValidation();
        if (developerPassword.Text.Length == 0)
        {
            host.ShowValidation(developerPassword, "Enter the developer password.");
            return;
        }

        if (activate && string.IsNullOrWhiteSpace(View.LicenceKey.Text))
        {
            host.ShowValidation(View.LicenceKey, "Paste the signed licence key.");
            return;
        }

        if (!ConfirmAccess())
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
