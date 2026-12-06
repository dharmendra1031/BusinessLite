using BusinessLite.Core.Setup;

namespace BusinessLite.WinForms;

// Renders an already authorized, read-only business snapshot. No session or SQL access.
internal static class DashboardView
{
    internal static void Render(FlowLayoutPanel panel, OwnerBusinessPreview selected,
        Func<string, string, int, FlowLayoutPanel> createCard, Func<ShopModules, string> moduleLabel,
        Color ink, Color muted)
    {
        var card = createCard(selected.BusinessName, selected.BusinessType + " • " + selected.LocationName, 440);
        card.Controls.Add(new Label { Text = "Owner: " + selected.OwnerName, AutoSize = true, ForeColor = ink, MaximumSize = new Size(400, 0) });
        card.Controls.Add(new Label { Text = "Business #" + selected.BusinessId + "  |  " + selected.Currency, AutoSize = true, ForeColor = muted });
        card.Controls.Add(new Label { Text = "Billing disabled — setup and licence acceptance required.", AutoSize = true, ForeColor = ink, MaximumSize = new Size(400, 0) });
        panel.Controls.Add(card);
        var enabled = createCard("Configured modules", "Read-only configuration preview. No transactions available.", 440);
        enabled.Controls.Add(new Label { Text = "Products • Standard units available for staging; POS not yet available", AutoSize = true, ForeColor = muted, MaximumSize = new Size(400, 0) });
        foreach (ShopModules flag in Enum.GetValues<ShopModules>())
            if (flag != ShopModules.None && selected.Modules.HasFlag(flag))
                enabled.Controls.Add(new Label { Text = moduleLabel(flag), AutoSize = true, ForeColor = ink });
        panel.Controls.Add(enabled);
    }
}
