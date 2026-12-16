using BusinessLite.Core.Setup;
using BusinessLite.Core.Database;
using BusinessLite.Licensing;
using BusinessLite.Core.Diagnostics;

using System.IO;
using System.Windows;

namespace BusinessLite.Wpf;

internal static class Program
{
#if DEBUG
    internal static bool LicenceRequired => false;
#else
    internal static bool LicenceRequired => true;
#endif

    [STAThread]
    private static int Main(string[] args)
    {
#if BUSINESSLITE_UI_SMOKE
        bool test = args.SequenceEqual(new[] {"--ui-test"});
#else
        const bool test = false;
#endif
        if (args.SequenceEqual(new[] { "--provision-development" }))
        {
            try
            {
                FreshInstallationProvisioner.ProvisionDevelopmentInstallation();
                MessageBox.Show("Fresh development licence state created. Start with --development.",
                    "BusinessLite setup", MessageBoxButton.OK, MessageBoxImage.Information);
                return 0;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                System.Security.Cryptography.CryptographicException or InvalidOperationException or ArgumentException or
                System.Security.SecurityException)
            {
                MessageBox.Show("Provisioning refused. Check installer authorization, existing installation and SDK device keys. Do not delete licence state.",
                    "BusinessLite setup", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
        bool restoreMode = args.SequenceEqual(new[] { "--restore-development" });
        bool retailDemo = false;
#if DEBUG
        retailDemo = args.SequenceEqual(new[] { "--retail-demo" });
#endif
        if (!test && !restoreMode && !retailDemo && !args.SequenceEqual(new[] { "--development" })) return 2;
        string folder = test
            ? Path.Combine(Path.GetTempPath(), "BusinessLite-Wpf-" + Guid.NewGuid())
            : FreshInstallationProvisioner.DevelopmentFolder;
        if (retailDemo) folder = Path.Combine(folder, "RetailDemo");
        if (!TryCreateDataFolder(folder))
        {
            if (!test)
                MessageBox.Show("BusinessLite could not open its local data folder. Check available space and folder access, or contact support. Do not move or delete existing data.",
                    "BusinessLite startup", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        ShopUi.Initialize(folder);
        LocalDiagnostics.Initialize(Path.Combine(folder, "logs"));
        LocalDiagnostics.Record(DiagnosticOperation.ApplicationStart);
        try
        {
            string database = Path.Combine(folder, "BusinessLite.db");
            if (!test && (restoreMode || File.Exists(database + ".restore-review")))
            {
                var maintenanceApp = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var maintenanceLicence = new OfflineLicense(Path.Combine(folder, "licence.state"));
                var maintenanceWindow = new RestoreWindow(database, () => !LicenceRequired || maintenanceLicence.Check().IsValid);
                maintenanceApp.Run(maintenanceWindow);
                return 0;
            }
            InstallationLease lease;
            try { lease = InstallationLease.OpenHost(Path.Combine(folder, "BusinessLite.db")); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                MessageBox.Show("Another BusinessLite session is open, or restore recovery is pending. Close the other session or contact authorized support. Do not delete recovery files.",
                    "BusinessLite maintenance", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
            using var installation = lease;
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var licence = new OfflineLicense(Path.Combine(folder, "licence.state"));
            using var workspace = new DevelopmentWorkspace(Path.Combine(folder, "BusinessLite.db"),
                () => !LicenceRequired || licence.Check().IsValid);
            var window = new SetupWindow(workspace, licence, test);
            app.Run(window);
            if (!test && window.RestoreRequested)
            {
                workspace.Dispose();
                installation.Dispose();
                try
                {
                    string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Application path unavailable.");
                    var start = new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = false };
                    // Development builds may run through the dotnet host.
                    if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
                        start.ArgumentList.Add(typeof(Program).Assembly.Location);
                    start.ArgumentList.Add("--restore-development");
                    using var launched = System.Diagnostics.Process.Start(start);
                    if (launched is null) throw new InvalidOperationException("Maintenance window unavailable.");
                }
                catch (Exception)
                {
                    MessageBox.Show("Could not start maintenance. Reopen BusinessLite; no restore was performed.",
                        "BusinessLite maintenance", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return 1;
                }
            }
            return window.ExitCode;
        }
        finally
        {
            LocalDiagnostics.Record(DiagnosticOperation.ApplicationStop);
            LocalDiagnostics.Stop();
#if BUSINESSLITE_UI_SMOKE
            if (test) Directory.Delete(folder, true);
#endif
        }
    }
    // Startup must stop before touching the workspace when its storage is unavailable.
    internal static bool TryCreateDataFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
