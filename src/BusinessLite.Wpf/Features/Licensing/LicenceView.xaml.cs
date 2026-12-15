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
        ActivateLicence.Content = ShopUi.Text("Activate licence", "लाइसेंस चालू करें");
        RefreshLicence.Content = ShopUi.Text("Refresh status", "स्थिति जांचें");
        ResizeFor(body);
        body.Children.Add(this);
    }

    internal void ClearCredentials()
    {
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
            ComputerId.Text = ShopUi.Text("Device not provisioned", "कंप्यूटर का सेटअप बाकी है");
        }

        LicenceStatus.Text = ShopUi.Text("Status: ", "स्थिति: ") + result.Status + ShopUi.Text(" | Expiry (UTC): ", " | समाप्ति (UTC): ") +
            (result.ExpiresUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
    }
}
