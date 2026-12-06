using System.Windows.Controls;
using System.Windows.Media;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Renders an already authorized, read-only business snapshot. No session or SQL access.
internal static class DashboardView
{
    internal static void Render(StackPanel body, OwnerBusinessPreview selected,
        Func<Panel, string, string, double, StackPanel> createCard,
        Func<string, double, Brush?, bool, TextBlock> copy, Func<ShopModules, string> moduleLabel,
        Brush ink, Brush muted)
    {
        var card = createCard(body, selected.BusinessName, selected.BusinessType + " • " + selected.LocationName, 440);
        card.Children.Add(copy("Owner: " + selected.OwnerName, 14, ink, true));
        card.Children.Add(copy("Business #" + selected.BusinessId + "  |  " + selected.Currency, 13, muted, false));
        card.Children.Add(copy("Billing disabled — setup and licence acceptance required.", 14, ink, true));
        var enabled = createCard(body, "Configured modules", "Read-only configuration preview. No transactions available.", 440);
        enabled.Children.Add(copy("Products • Standard units available for staging; POS not yet available", 13, muted, false));
        foreach (ShopModules flag in Enum.GetValues<ShopModules>())
            if (flag != ShopModules.None && selected.Modules.HasFlag(flag)) enabled.Children.Add(copy(moduleLabel(flag), 14, ink, false));
    }
}
