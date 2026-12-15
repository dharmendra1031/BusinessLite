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
        Loaded += (_, _) => username.Focus();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => ClearSecrets();
    }

    private void RestoreClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (MessageBox.Show(this, ShopUi.Text("Close BusinessLite and open offline restore? You will sign in again. Finish all pending transactions first.", "डेटा वापस लाने के लिए BusinessLite बंद करें? फिर लॉगिन करना होगा। पहले बाकी लेनदेन पूरे कर लें।"),
            ShopUi.Text("Restore database", "डेटा वापस लाएं"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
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
            status.Text = ShopUi.Text("Enter the owner credentials and a recovery passphrase of at least 16 characters.", "मालिक का लॉगिन, पासवर्ड और कम से कम 16 अक्षरों का बैकअप पासवर्ड भरें।");
            if (string.IsNullOrWhiteSpace(username.Text)) username.Focus();
            else if (password.Password.Length == 0) password.Focus();
            else passphrase.Focus();
            return;
        }
        if (operation == Operation.Backup && passphrase.Password != confirmation.Password)
        {
            status.Text = ShopUi.Text("Recovery passphrases do not match.", "दोनों बैकअप पासवर्ड एक जैसे नहीं हैं।");
            confirmation.Focus();
            return;
        }
        string file;
        if (operation == Operation.Backup)
        {
            var dialog = new SaveFileDialog
            {
                Title = ShopUi.Text("Save encrypted backup", "सुरक्षित कॉपी सेव करें"),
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
                Title = ShopUi.Text("Select encrypted backup", "सुरक्षित कॉपी चुनें"),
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
        status.Text = ShopUi.Text("Working. Keep the backup drive connected.", "काम हो रहा है। बैकअप वाली ड्राइव न निकालें।");
        try
        {
            string message = await Task.Run(() =>
            {
                BackupStorageGuard.RequirePrivateStorage(database);
                switch (operation)
                {
                    case Operation.Backup:
                        return ShopUi.Text("Encrypted backup saved and verified.\n", "सुरक्षित कॉपी बन गई और जांच भी हो गई।\n") +
                            Describe(session.CreateInstallationBackup(user, ownerPassword, file, recovery)) + "\n" + file;
                    case Operation.Verify:
                        return ShopUi.Text("Backup verified.\n", "कॉपी की जांच सफल हुई।\n") + Describe(session.InspectInstallationBackup(user, ownerPassword, file, recovery));
                    default:
                        var plan = session.PrepareInstallationRestore(user, ownerPassword, file, recovery);
                        return ShopUi.Text("Restore readiness checks passed. No data replaced.\n", "डेटा वापस लाने की जांच सफल हुई। अभी कोई डेटा बदला नहीं गया है।\n") +
                            Describe(plan.Backup ?? throw new InvalidOperationException("Backup details unavailable.")) +
                            $"\nCurrent posted documents: {plan.CurrentPostedDocuments:N0}; current payments: {plan.CurrentPayments:N0}." +
                            $"\nInvoice series requiring advancement: {plan.SequenceChanges.Count:N0}.";
                }
            });
            result.Text = message;
            status.Text = ShopUi.Text("Completed.", "काम पूरा हो गया।");
        }
        catch (UnauthorizedAccessException)
        {
            status.Text = ShopUi.Text("Backup access denied. Check owner credentials, full installation ownership, licence and private storage permissions.", "बैकअप की अनुमति नहीं मिली। मालिक का लॉगिन, सभी दुकानों की मालिकाना अनुमति, लाइसेंस और सुरक्षित फोल्डर जांचें।");
        }
        catch (CryptographicException)
        {
            status.Text = ShopUi.Text("Incorrect recovery passphrase or damaged encrypted backup.", "बैकअप पासवर्ड गलत है या कॉपी खराब है।");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or SqliteException or ArgumentException or System.Security.SecurityException)
        {
            status.Text = ShopUi.Text("Operation not completed. Check the file, available space, private storage and restore readiness. Existing backup files are not overwritten.", "काम पूरा नहीं हुआ। फाइल, खाली जगह, सुरक्षित फोल्डर और कॉपी की जांच करें। पुरानी कॉपी पर नया डेटा नहीं लिखा गया।");
        }
        catch (Exception)
        {
            status.Text = ShopUi.Text("Operation could not be confirmed. Contact authorized support before retrying.", "काम की पुष्टि नहीं हुई। दोबारा कोशिश से पहले अधिकृत सपोर्ट से संपर्क करें।");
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
