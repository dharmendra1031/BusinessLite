using System.Security.Principal;
using Microsoft.Win32;

namespace BusinessLite.Licensing;

// Explicit development installation step, never called by ordinary startup or activation.
// The SDK's device tool provisions the Windows machine keys first.
public static class FreshInstallationProvisioner
{
    public static string DevelopmentFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BusinessLite-Development", "Wpf");

    public static void ProvisionDevelopmentInstallation()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException("Elevated installer authorization required.");
        ProvisionFresh(DevelopmentFolder, @"SOFTWARE\BusinessLite\Development\WpfLicenceProvisioning");
    }

    internal static void ProvisionFresh(string folder, string registryPath)
    {
        folder = Path.GetFullPath(folder);
        using var gate = new Mutex(false, @"Global\BusinessLiteFreshLicenceProvisioning");
        bool acquired;
        try { acquired = gate.WaitOne(TimeSpan.FromSeconds(15)); }
        catch (AbandonedMutexException) { gate.ReleaseMutex(); throw new InvalidOperationException("Interrupted provisioning requires inspection."); }
        if (!acquired) throw new InvalidOperationException("Another installation is being provisioned.");
        try
        {
            using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using (var existing = registry.OpenSubKey(registryPath))
                if (existing is not null)
                    throw new InvalidOperationException("Installation has already been reserved. Recovery is separate.");
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new InvalidOperationException("Existing installation data must not be initialized again.");

            // Check the existing SDK device signing and secret protection keys before reserving state.
            // Do not create or replace missing SDK keys from here.
            var licence = new OfflineLicense(Path.Combine(folder, "licence.state"));
            _ = licence.CreateActivationRequest();
            var protector = new Dharmu.Security.Windows.Secrets.DpapiSecretProtector();
            const string probe = "BusinessLite provisioning check";
            if (protector.Unprotect(protector.Protect(probe)) != probe)
                throw new InvalidOperationException("Device protection unavailable.");

            // Reserve a machine-wide marker before writing any licence state.
            // Even if the data folder is deleted, ordinary provisioning must refuse to reset it.
            using (var marker = registry.CreateSubKey(registryPath, writable: true)
                ?? throw new UnauthorizedAccessException("Unable to reserve installation."))
            {
                marker.SetValue("ReservedUtc", DateTime.UtcNow.ToString("O"), RegistryValueKind.String);
                marker.Flush();
            }
            Directory.CreateDirectory(folder);
            licence.InitializeNewState(DateTime.UtcNow);
            if (licence.Check().Status != "NotActivated")
                throw new InvalidOperationException("Fresh licence state could not be verified.");
        }
        finally { gate.ReleaseMutex(); }
    }
}
