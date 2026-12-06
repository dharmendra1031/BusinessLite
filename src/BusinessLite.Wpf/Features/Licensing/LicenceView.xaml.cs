using System.Windows;
using System.Windows.Automation;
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

    internal void Render(StackPanel body, PasswordBox developerPassword)
    {
        // The native password input is still shared with the protected setup pages.
        if (developerPassword.Parent is Panel previous)
            previous.Children.Remove(developerPassword);

        developerPassword.DataContext = null;
        developerPassword.Width = double.NaN;
        developerPassword.MaxWidth = 292;
        developerPassword.Height = 36;
        developerPassword.HorizontalAlignment = HorizontalAlignment.Stretch;
        developerPassword.Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetName(developerPassword, "Developer password");
        passwordHost.Children.Add(developerPassword);

        ResizeFor(body);
        body.Children.Add(this);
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
