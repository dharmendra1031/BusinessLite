using System.IO;
using System.Security.Cryptography;
using System.Windows;
using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace BusinessLite.Wpf;

internal sealed partial class BackupWindow : Window
{
    private readonly OwnerPreviewSession session;
    private readonly string database;
    private bool busy;
    internal bool RestoreRequested { get; private set; }

    internal BackupWindow(OwnerPreviewSession session, string database)
    {
        this.session = session;
        this.database = database;
        InitializeComponent();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => ClearSecrets();
    }

    private void RestoreClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (MessageBox.Show(this, "Close BusinessLite and open offline restore? You will sign in again. Finish all pending transactions first.",
            "Restore database", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        RestoreRequested = true;
        Close();
    }

    private enum Operation { Backup, Verify, Prepare }

    private async void BackupClick(object sender, RoutedEventArgs e) => await RunAsync(Operation.Backup);
    private async void VerifyClick(object sender, RoutedEventArgs e) => await RunAsync(Operation.Verify);
    private async void PrepareClick(object sender, RoutedEventArgs e) => await RunAsync(Operation.Prepare);

    private async Task RunAsync(Operation operation)
    {
        if (busy) return;
        result.Text = status.Text = "";
        if (string.IsNullOrWhiteSpace(username.Text) || password.Password.Length == 0 ||
            passphrase.Password.Length < 16)
        {
            status.Text = "Enter the owner credentials and a recovery passphrase of at least 16 characters.";
            return;
        }
        if (operation == Operation.Backup && passphrase.Password != confirmation.Password)
        {
            status.Text = "Recovery passphrases do not match.";
            return;
        }
        string file;
        if (operation == Operation.Backup)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save encrypted backup",
                Filter = "BusinessLite backup (*.blbackup)|*.blbackup",
                DefaultExt = ".blbackup",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = "BusinessLite_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..8] + ".blbackup"
            };
            if (dialog.ShowDialog(this) != true) { ClearSecrets(); return; }
            file = dialog.FileName;
        }
        else
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select encrypted backup",
                Filter = "BusinessLite backup (*.blbackup)|*.blbackup",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) != true) { ClearSecrets(); return; }
            file = dialog.FileName;
        }

        string user = username.Text, ownerPassword = password.Password, recovery = passphrase.Password;
        ClearSecrets();
        busy = true;
        fields.IsEnabled = close.IsEnabled = false;
        progress.Visibility = Visibility.Visible;
        progress.IsIndeterminate = true;
        status.Text = "Working. Keep the backup drive connected.";
        try
        {
            string message = await Task.Run(() =>
            {
                BackupStorageGuard.RequirePrivateStorage(database);
                switch (operation)
                {
                    case Operation.Backup:
                        return "Encrypted backup saved and verified.\n" +
                            Describe(session.CreateInstallationBackup(user, ownerPassword, file, recovery)) + "\n" + file;
                    case Operation.Verify:
                        return "Backup verified.\n" + Describe(session.InspectInstallationBackup(user, ownerPassword, file, recovery));
                    default:
                        var plan = session.PrepareInstallationRestore(user, ownerPassword, file, recovery);
                        return "Restore readiness checks passed. No data replaced.\n" +
                            Describe(plan.Backup ?? throw new InvalidOperationException("Backup details unavailable.")) +
                            $"\nCurrent posted documents: {plan.CurrentPostedDocuments:N0}; current payments: {plan.CurrentPayments:N0}." +
                            $"\nInvoice series requiring advancement: {plan.SequenceChanges.Count:N0}.";
                }
            });
            result.Text = message;
            status.Text = "Completed.";
        }
        catch (UnauthorizedAccessException)
        {
            status.Text = "Backup access denied. Check owner credentials, full installation ownership, licence and private storage permissions.";
        }
        catch (CryptographicException)
        {
            status.Text = "Incorrect recovery passphrase or damaged encrypted backup.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or SqliteException or ArgumentException or System.Security.SecurityException)
        {
            status.Text = "Operation not completed. Check the file, available space, private storage and restore readiness. Existing backup files are not overwritten.";
        }
        catch (Exception)
        {
            status.Text = "Operation could not be confirmed. Contact authorized support before retrying.";
        }
        finally
        {
            busy = false;
            fields.IsEnabled = close.IsEnabled = true;
            progress.IsIndeterminate = false;
            progress.Visibility = Visibility.Collapsed;
        }
    }

    private static string Describe(BackupInfo info) =>
        $"Snapshot: {info.CreatedUtc.ToLocalTime():dd-MM-yyyy HH:mm:ss}\n" +
        $"Businesses: {info.Businesses:N0} | Products: {info.Products:N0}\n" +
        $"Posted documents: {info.PostedDocuments:N0} | Payments: {info.Payments:N0}\n" +
        $"Database size: {info.SnapshotBytes / 1048576d:N1} MiB";

    private void ClearSecrets()
    {
        password.Clear();
        passphrase.Clear();
        confirmation.Clear();
    }
}
