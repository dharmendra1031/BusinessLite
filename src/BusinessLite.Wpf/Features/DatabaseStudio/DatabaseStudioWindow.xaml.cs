using System.Diagnostics;
using System.IO;
using System.Windows;
using BusinessLite.Core.Setup;
using Microsoft.Win32;

namespace BusinessLite.Wpf;

internal sealed partial class DatabaseStudioWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private bool busy;

    internal DatabaseStudioWindow(DevelopmentWorkspace workspace)
    {
        this.workspace = workspace;
        InitializeComponent();
        Closing += (_, args) => { if (busy) args.Cancel = true; };
        Closed += (_, _) => password.Clear();
    }

    private void ChooseBrowser(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        var picker = new OpenFileDialog
        {
            Title = "Select the installed DB Browser for SQLite executable",
            Filter = "Executable (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) == true)
            browserPath.Text = picker.FileName;
    }

    private void ChooseFolder(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        var picker = new OpenFolderDialog { Title = "Choose a restricted local snapshot folder" };
        if (picker.ShowDialog(this) == true)
            folderPath.Text = picker.FolderName;
    }

    private async void OpenStudio(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        string executable = browserPath.Text;
        string folder = folderPath.Text;
        string filename = Path.GetFileName(executable);
        if (!File.Exists(executable) ||
            !(filename.Equals("DB Browser for SQLite.exe", StringComparison.OrdinalIgnoreCase) ||
              filename.Equals("sqlitebrowser.exe", StringComparison.OrdinalIgnoreCase)))
        {
            message.Text = "Select the installed DB Browser for SQLite executable from a trusted location.";
            return;
        }
        if (!Directory.Exists(folder) || password.Password.Length == 0)
        {
            message.Text = "Select a snapshot folder and enter your developer password.";
            return;
        }

        string secret = password.Password;
        password.Clear();
        busy = true;
        openButton.IsEnabled = false;
        closeButton.IsEnabled = false;
        message.Text = "Creating a separate database snapshot...";
        string? copy = null;
        try
        {
            copy = await Task.Run(() => workspace.CreateDatabaseStudioCopy(secret, folder));
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            start.ArgumentList.Add(copy);
            using var process = Process.Start(start);
            if (process is null) throw new InvalidOperationException("DB Browser did not start.");
            message.Text = "Snapshot opened: " + copy;
        }
        catch (UnauthorizedAccessException)
        {
            message.Text = "Developer authorization or folder access denied.";
        }
        catch (Exception)
        {
            message.Text = copy is null
                ? "Snapshot could not be confirmed. Check folder access; an incomplete copy may remain."
                : "Snapshot created, but DB Browser could not start. Open manually: " + copy;
        }
        finally
        {
            busy = false;
            openButton.IsEnabled = true;
            closeButton.IsEnabled = true;
        }
    }

    private void CloseStudio(object sender, RoutedEventArgs args) => Close();
}
