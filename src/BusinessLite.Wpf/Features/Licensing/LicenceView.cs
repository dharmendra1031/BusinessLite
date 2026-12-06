using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

// Owns Licensing native controls and their presentation state.
internal sealed class LicenceView
{
    internal Button LicencePage { get; } = new() { Content="Software licence" };
    internal TextBox ComputerId { get; } = new() { IsReadOnly=true };
    internal TextBox LicenceKey { get; } = new() { AcceptsReturn=true, TextWrapping=TextWrapping.Wrap, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, MaxLength=65536 };
    internal TextBlock LicenceStatus { get; } = new() { TextWrapping=TextWrapping.Wrap };
    internal Button ActivateLicence { get; } = new() { Content="Activate licence" };
    internal Button RefreshLicence { get; } = new() { Content="Refresh status" };

    internal void Show(OfflineLicense licence, BusinessLite.Licensing.LicenceStatus result)
    {
        try { ComputerId.Text=licence.ComputerId; }
        catch { ComputerId.Text="Device not provisioned"; }
        LicenceStatus.Text="Status: "+result.Status+" | Expiry (UTC): "+
            (result.ExpiresUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
    }
}
