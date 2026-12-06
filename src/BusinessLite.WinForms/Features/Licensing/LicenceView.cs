using static BusinessLite.WinForms.PageElements;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.WinForms;

// Owns Licensing native controls and their presentation state.
internal sealed class LicenceView
{
    internal Button LicencePage { get; } = new() { Text = "Software licence", AutoSize = true };
    internal TextBox ComputerId { get; } = new() { Width = 550, ReadOnly = true };
    internal TextBox LicenceKey { get; } = new() { Width = 550, Height = 110, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 65536 };
    internal Label LicenceStatus { get; } = new() { AutoSize = true, MaximumSize = new Size(620, 0) };
    internal Button ActivateLicence { get; } = new() { Text = "Activate licence", AutoSize = true };
    internal Button RefreshLicence { get; } = new() { Text = "Refresh status", AutoSize = true };

    internal void Render(FlowLayoutPanel panel, TextBox developerPassword)
    {
        var deviceCard = Card("01   Device & validity",
            "The licence is bound to this Windows device. No online activation.", 640);
        Field(deviceCard, "Computer ID (read only)", ComputerId, 600);
        deviceCard.Controls.Add(LicenceStatus);
        panel.Controls.Add(deviceCard);

        var activationCard = Card("02   Activate or renew",
            "Paste the signed licence from the authorised issuer. Expiry cannot be edited.", 640);
        Field(activationCard, "Signed licence key", LicenceKey, 580);
        LicenceKey.Height = 78;
        Field(activationCard, "Developer password", developerPassword, 294);
        panel.Controls.Add(activationCard);
    }

    internal void Show(OfflineLicense licence, BusinessLite.Licensing.LicenceStatus result)
    {
        try { ComputerId.Text = licence.ComputerId; }
        catch { ComputerId.Text = "Device not provisioned"; }
        LicenceStatus.Text = "Status: " + result.Status + " | Expiry (UTC): " +
            (result.ExpiresUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
    }
}
