using System.IO;
using System.Windows;
using Microsoft.Win32;
using System.Windows.Controls;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

// Coordinates licence operations using the authenticated developer session.
internal sealed class LicenceFeature
{
    private readonly ISetupPageHost host;
    private readonly DevelopmentWorkspace workspace;
    private readonly OfflineLicense licence;
    private readonly Action returnToLogin;
    private readonly TextBlock status;

    internal LicenceView View { get; } = new();

    internal FrameworkElement[] ControlsToDetach =>
        [View.LicencePage, View.ActivateLicence, View.RefreshLicence];

    internal FrameworkElement[] StyledControls =>
        [.. ControlsToDetach, View.ComputerId, View.LicenceKey, View.LicenceStatus];

    internal void ResetPageState()
    {
        View.ClearCredentials();
        View.ActivateLicence.IsDefault = false;
        View.RefreshLicence.IsDefault = false;
    }

    internal LicenceFeature(ISetupPageHost host, DevelopmentWorkspace workspace,
        OfflineLicense licence, TextBlock status, Action returnToLogin)
    {
        this.host = host;
        this.workspace = workspace;
        this.licence = licence;
        this.returnToLogin = returnToLogin;
        this.status = status;

        View.LicencePage.Click += (_, _) => Open();
        View.ActivateLicence.Click += (_, _) => Execute(activate: true);
        View.RefreshLicence.Click += (_, _) => Execute(activate: false);
        View.ExportActivationRequest.Click += (_, _) => ExportRequest();
    }

    private void Open()
    {
        if (!workspace.DeveloperSignedIn) return;
        if (!ConfirmAccess()) return;

        var panel = host.OpenPage(SetupPage.Licence);
        View.ClearCredentials();
        View.Render(panel);
        host.ShowActions(View.ActivateLicence, View.RefreshLicence, View.ActivateLicence, View.LicenceKey);
        View.Show(licence, licence.Check());
        host.RefreshLayout();
        host.FocusField(View.LicenceKey);
    }

    private bool ConfirmAccess()
    {
        try { workspace.CheckDeveloperSession(); return true; }
        catch (UnauthorizedAccessException exception)
        {
            returnToLogin();
            status.Text = exception.Message;
        }
        catch (Exception exception)
        {
            LocalDiagnostics.Record(DiagnosticOperation.LicenceVerification, exception);
            status.Text = "Developer authorization unavailable.";
        }
        return false;
    }

    private void ExportRequest()
    {
        if (!workspace.DeveloperSignedIn || View.Parent is null || !ConfirmAccess()) return;
        try
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save signed activation request",
                FileName = "activation-request.json",
                Filter = "Activation request (*.json)|*.json",
                DefaultExt = ".json",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(Window.GetWindow(View)) != true) return;
            if (!ConfirmAccess()) return;
            var request = licence.CreateActivationRequest();
            File.WriteAllText(dialog.FileName, request);
            status.Text = "Activation request saved. Send the JSON file to the authorised licence issuer.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            System.Security.Cryptography.CryptographicException or InvalidOperationException or ArgumentException)
        {
            LocalDiagnostics.Record(DiagnosticOperation.LicenceVerification, exception);
            status.Text = "Activation request could not be saved. Check device provisioning and file access.";
        }
    }

    private void Execute(bool activate)
    {
        if (!workspace.DeveloperSignedIn || View.Parent is null)
            return;
        host.ClearValidation();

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
            var installed = activate && !result.IsValid ? licence.Check() : result;
            View.Show(licence, installed);
            string invalidStatus = Program.LicenceRequired
                ? "Licence not valid; billing remains disabled."
                : "Licence is optional in this Debug build.";
            status.Text = activate && !result.IsValid
                ? $"Licence import: {result.Status}. Installed licence: {installed.Status}." +
                    (installed.IsValid ? "" : " " + invalidStatus)
                : installed.IsValid
                    ? "Licence verified. Complete any pending business setup."
                    : invalidStatus;
        }
        finally
        {
            View.LicenceKey.Clear();
        }
    }
}
