using System.Windows.Controls;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

// The view owns the authored layout, not licence validation or persistence.
internal sealed partial class LicenceView : UserControl
{
    internal Button LicencePage { get; } = new() { Content = "Software licence" };
    internal Button ActivateLicence { get; } = new() { Content = "Activate licence" };
    internal Button RefreshLicence { get; } = new() { Content = "Refresh status" };

    public LicenceView()
    {
        InitializeComponent();
    }

    internal void Render(StackPanel body)
    {
        ResizeFor(body);
        body.Children.Add(this);
    }

    internal void ClearCredentials()
    {
        DeveloperPassword.Clear();
        LicenceKey.Clear();
    }

    internal void ResizeFor(StackPanel body)
    {
        double width = NativeLayout.FitWidth(body, 640);
        deviceCard.Width = width;
        activationCard.Width = width;
    }

    internal void Show(OfflineLicense licence, BusinessLite.Licensing.LicenceStatus result)
    {
        try
        {
            ComputerId.Text = licence.ComputerId;
        }
        catch
        {
            ComputerId.Text = "Device not provisioned";
        }

        LicenceStatus.Text = "Status: " + result.Status + " | Expiry (UTC): " +
            (result.ExpiresUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
    }
}
