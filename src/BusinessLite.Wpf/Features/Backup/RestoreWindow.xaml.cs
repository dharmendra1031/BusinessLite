using System.IO;
using System.Security.Cryptography;
using System.Windows;
using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.Win32;

namespace BusinessLite.Wpf;

internal sealed partial class RestoreWindow : Window
{
    private readonly string database;
    private readonly Func<bool> licenceValid;
    private bool busy;

    internal RestoreWindow(string database, Func<bool> licenceValid)
    {
        this.database = database;
        this.licenceValid = licenceValid;
        InitializeComponent();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => ClearSecrets();
        ShowRecoveryState();
    }

    private void ShowRecoveryState()
    {
        if (!File.Exists(database + ".restore-review")) return;
        heading.Text = "Restore recovery required";
        description.Text = "Billing is blocked because a previous restore needs recovery. Do not delete or rename the database, review marker, original or safety backup. Contact authorized support for verified rollback. This screen does not modify recovery files.";
        fields.Visibility = Visibility.Collapsed;
        ClearSecrets();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private async void RestoreClick(object sender, RoutedEventArgs e)
    {
        if (busy || File.Exists(database + ".restore-review")) { ShowRecoveryState(); return; }
        if (string.IsNullOrWhiteSpace(username.Text) || password.Password.Length == 0 || passphrase.Password.Length < 16)
        {
            status.Text = "Enter owner credentials and the recovery passphrase.";
            return;
        }
        var input = new OpenFileDialog
        {
            Filter = "BusinessLite backup (*.blbackup)|*.blbackup",
            CheckFileExists = true,
            Multiselect = false
        };
        if (input.ShowDialog(this) != true) { ClearSecrets(); return; }
        var output = new SaveFileDialog
        {
            Title = "Save pre-restore encrypted safety backup",
            Filter = "BusinessLite backup (*.blbackup)|*.blbackup",
            DefaultExt = ".blbackup",
            AddExtension = true,
            FileName = "BusinessLite_Safety_" + Guid.NewGuid().ToString("N") + ".blbackup"
        };
        if (output.ShowDialog(this) != true) { ClearSecrets(); return; }
        string user = username.Text, secret = password.Password, recovery = passphrase.Password;
        string package = input.FileName, safety = output.FileName;
        ClearSecrets();
        busy = true;
        fields.IsEnabled = close.IsEnabled = false;
        progress.Visibility = Visibility.Visible;
        progress.IsIndeterminate = true;
        status.Text = "Verifying backup. Keep the storage drive connected.";
        try
        {
            var result = await Task.Run(() =>
            {
                BackupStorageGuard.RequirePrivateStorage(database);
                return OwnerPreviewSession.ExecuteOfflineRestore(database, user, secret, package, recovery, safety,
                    licenceValid,
                    plan => Dispatcher.Invoke(() => Confirm(plan)),
                    review => Dispatcher.Invoke(() => ConfirmResume(review)), noLossOnly: true);
            });
            status.Text = result is null ? "Cancelled. Existing business data unchanged." :
                result.AcceptedReviewArchive is not null ? "Restore accepted. Close this window and start BusinessLite again." :
                result.RolledBackReviewArchive is not null ? "Restore not accepted. Original database recovered. Close and reopen BusinessLite." :
                "Restore review pending. Billing remains blocked.";
        }
        catch (UnauthorizedAccessException)
        {
            status.Text = "Access denied. Check owner credentials, licence and private storage permissions.";
        }
        catch (CryptographicException)
        {
            status.Text = "Incorrect recovery passphrase or damaged backup.";
        }
        catch (Exception)
        {
            status.Text = "Restore not confirmed. Close other sessions, check backup readiness, close cash registers and contact support if required. Older backups with changed protected records cannot be restored in this version.";
        }
        finally
        {
            busy = false;
            fields.IsEnabled = close.IsEnabled = true;
            progress.IsIndeterminate = false;
            progress.Visibility = Visibility.Collapsed;
            ShowRecoveryState();
        }
    }

    private bool Confirm(RestorePreparationInfo plan)
    {
        var backup = plan.Backup ?? throw new InvalidOperationException("Verified backup required.");
        string message = $"Backup: {backup.CreatedUtc.ToLocalTime():dd-MM-yyyy HH:mm:ss}\n" +
            $"Current posted documents: {plan.CurrentPostedDocuments:N0}; backup: {backup.PostedDocuments:N0}\n" +
            $"Current payments: {plan.CurrentPayments:N0}; backup: {backup.Payments:N0}\n" +
            $"Invoice series to advance: {plan.SequenceChanges.Count:N0}\n\n" +
            "Selling prices may return to earlier values. Protected history must match. The original and encrypted safety backup will be retained. Continue?";
        return MessageBox.Show(this, message, "Confirm exact verified backup", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private bool ConfirmResume(RestoreFinancialReview review) =>
        review.CanResume && MessageBox.Show(this,
            "Internal reconciliation passed with unchanged protected history and no open cash register. Confirm physical cash, stock and external receipts before accepting. No will roll back to the original.",
            "Accept restored database", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ClearSecrets()
    {
        password.Clear();
        passphrase.Clear();
    }
}
