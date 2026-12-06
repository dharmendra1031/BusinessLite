using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

// Owns Licensing native controls and their presentation state.
internal sealed class LicenceView
{
    internal Button LicencePage { get; }
    internal TextBox ComputerId { get; }
    internal TextBox LicenceKey { get; }
    internal TextBlock LicenceStatus { get; }
    internal Button ActivateLicence { get; }
    internal Button RefreshLicence { get; }

    internal LicenceView()
    {
        var resources = new ResourceDictionary
        {
            Source = new Uri("/BusinessLite.Wpf;component/Features/Licensing/LicenceResources.xaml", UriKind.Relative)
        };
        LicencePage = (Button)resources["LicencePage"];
        ComputerId = (TextBox)resources["ComputerId"];
        LicenceKey = (TextBox)resources["LicenceKey"];
        LicenceStatus = (TextBlock)resources["LicenceStatus"];
        ActivateLicence = (Button)resources["ActivateLicence"];
        RefreshLicence = (Button)resources["RefreshLicence"];

    }

    internal void Show(OfflineLicense licence, BusinessLite.Licensing.LicenceStatus result)
    {
        try { ComputerId.Text = licence.ComputerId; }
        catch { ComputerId.Text = "Device not provisioned"; }
        LicenceStatus.Text = "Status: " + result.Status + " | Expiry (UTC): " +
            (result.ExpiresUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
    }
}
