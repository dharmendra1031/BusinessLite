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
        Loaded += (_, _) => { if (fields.IsVisible) username.Focus(); };
    }

    private void ShowRecoveryState()
    {
        if (!File.Exists(database + ".restore-review")) return;
        heading.Text = ShopUi.Text("Restore recovery required", "डेटा वापस लाने की जांच जरूरी है");
        description.Text = ShopUi.Text("Billing is blocked because a previous restore needs recovery. Do not delete or rename the database, review marker, original or safety backup. Contact authorized support for verified rollback. This screen does not modify recovery files.", "पिछली डेटा वापसी अधूरी है, इसलिए बिलिंग बंद है। डेटाबेस, जांच फाइल, मूल डेटा या सुरक्षित कॉपी न हटाएं और न नाम बदलें। अधिकृत सपोर्ट से संपर्क करें। यह स्क्रीन उन फाइलों को नहीं बदलती।");
        fields.Visibility = Visibility.Collapsed;
        ClearSecrets();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private async void RestoreClick(object sender, RoutedEventArgs e)
    {
        if (busy || File.Exists(database + ".restore-review")) { ShowRecoveryState(); return; }
        if (string.IsNullOrWhiteSpace(username.Text) || password.Password.Length == 0 || passphrase.Password.Length < 16)
        {
            status.Text = ShopUi.Text("Enter owner credentials and the recovery passphrase.", "मालिक का लॉगिन, पासवर्ड और बैकअप पासवर्ड भरें।");
            if (string.IsNullOrWhiteSpace(username.Text)) username.Focus();
            else if (password.Password.Length == 0) password.Focus();
            else passphrase.Focus();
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
            Title = ShopUi.Text("Save pre-restore encrypted safety backup", "मौजूदा डेटा की सुरक्षित कॉपी सेव करें"),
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
        status.Text = ShopUi.Text("Verifying backup. Keep the storage drive connected.", "कॉपी की जांच हो रही है। ड्राइव न निकालें।");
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
            status.Text = result is null ? ShopUi.Text("Cancelled. Existing business data unchanged.", "रद्द किया गया। मौजूदा डेटा नहीं बदला।") :
                result.AcceptedReviewArchive is not null ? ShopUi.Text("Restore accepted. Close this window and start BusinessLite again.", "डेटा वापस आ गया। यह विंडो बंद करके BusinessLite फिर खोलें।") :
                result.RolledBackReviewArchive is not null ? ShopUi.Text("Restore not accepted. Original database recovered. Close and reopen BusinessLite.", "डेटा वापसी स्वीकार नहीं हुई। मूल डेटा वापस आ गया। BusinessLite फिर खोलें।") :
                ShopUi.Text("Restore review pending. Billing remains blocked.", "डेटा की जांच बाकी है। बिलिंग अभी बंद रहेगी।");
        }
        catch (UnauthorizedAccessException)
        {
            status.Text = ShopUi.Text("Access denied. Check owner credentials, licence and private storage permissions.", "अनुमति नहीं मिली। मालिक का लॉगिन, लाइसेंस और सुरक्षित फोल्डर जांचें।");
        }
        catch (CryptographicException)
        {
            status.Text = ShopUi.Text("Incorrect recovery passphrase or damaged backup.", "बैकअप पासवर्ड गलत है या कॉपी खराब है।");
        }
        catch (Exception)
        {
            status.Text = ShopUi.Text("Restore not confirmed. Close other sessions, check backup readiness, close cash registers and contact support if required. Older backups with changed protected records cannot be restored in this version.", "डेटा वापसी की पुष्टि नहीं हुई। अन्य विंडो और गल्ले बंद करें, कॉपी जांचें और जरूरत पर सपोर्ट लें। पुराने सुरक्षित लेनदेन बदलने वाली कॉपी स्वीकार नहीं होगी।");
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
            ShopUi.Text("Selling prices may return to earlier values. Protected history must match. The original and encrypted safety backup will be retained. Continue?", "बिक्री भाव पुराने हो सकते हैं। सुरक्षित लेनदेन समान होने चाहिए। मूल डेटा और सुरक्षित कॉपी बचाकर रखी जाएगी। आगे बढ़ें?");
        return MessageBox.Show(this, message, ShopUi.Text("Confirm exact verified backup", "जांची हुई कॉपी की पुष्टि"), MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private bool ConfirmResume(RestoreFinancialReview review) =>
        review.CanResume && MessageBox.Show(this,
            ShopUi.Text("Internal reconciliation passed with unchanged protected history and no open cash register. Confirm physical cash, stock and external receipts before accepting. No will roll back to the original.", "सुरक्षित लेनदेन समान हैं और गल्ला बंद है। स्वीकार करने से पहले असली नकद, माल और बाहरी भुगतान जांचें। नहीं चुनने पर मूल डेटा वापस आएगा।"),
            ShopUi.Text("Accept restored database", "वापस आए डेटा को स्वीकार करें"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ClearSecrets()
    {
        password.Clear();
        passphrase.Clear();
    }
}
