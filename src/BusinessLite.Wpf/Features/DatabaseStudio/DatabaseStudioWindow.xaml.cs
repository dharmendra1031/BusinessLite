using System.Diagnostics;
using System.IO;
using System.Windows;
using BusinessLite.Core.Setup;
using Microsoft.Win32;

namespace BusinessLite.Wpf;

internal sealed partial class DatabaseStudioWindow : Window
{
    private readonly DevelopmentWorkspace workspace;

    internal DatabaseStudioWindow(DevelopmentWorkspace workspace)
    {
        this.workspace = workspace;
        InitializeComponent();
    }

    private void ChooseBrowser(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog
        {
            Title = "Select the installed DB Browser for SQLite executable",
            Filter = "Executable (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) == true)
            browserPath.Text = picker.FileName;
    }

    private void OpenStudio(object sender, RoutedEventArgs args)
    {
        string executable = browserPath.Text;
        string filename = Path.GetFileName(executable);
        if (!File.Exists(executable) ||
            !(filename.Equals("DB Browser for SQLite.exe", StringComparison.OrdinalIgnoreCase) ||
              filename.Equals("sqlitebrowser.exe", StringComparison.OrdinalIgnoreCase)))
        {
            message.Text = "Select the installed DB Browser for SQLite executable from a trusted location.";
            return;
        }
        if (!File.Exists(workspace.DatabasePath))
        {
            message.Text = "The current BusinessLite database was not found.";
            return;
        }

        try
        {
            workspace.CheckDeveloperSession();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            start.ArgumentList.Add("--read-only");
            start.ArgumentList.Add(workspace.DatabasePath);
            using var process = Process.Start(start);
            if (process is null) throw new InvalidOperationException("DB Browser did not start.");
            message.Text = "DB Browser started in read-only mode.";
        }
        catch (UnauthorizedAccessException)
        {
            message.Text = "Developer authorization or database access denied.";
        }
        catch (Exception)
        {
            message.Text = "Could not open the live database in DB Browser for SQLite.";
        }
    }

    private void CloseStudio(object sender, RoutedEventArgs args) => Close();
}
