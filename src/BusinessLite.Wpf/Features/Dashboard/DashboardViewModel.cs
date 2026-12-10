using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Immutable, read-only presentation of the selected business.
internal sealed class DashboardViewModel
{
    internal DashboardViewModel(OwnerBusinessPreview selected)
    {
        BusinessName = selected.BusinessName;
        BusinessLocation = selected.BusinessType + " • " + selected.LocationName;
        OwnerLabel = "Owner: " + selected.OwnerName;
        BusinessIdentity = "Currency: " + selected.Currency;
        SetupStatus = selected.InstallationSetupComplete && selected.BusinessSetupComplete
            ? "Setup complete. A valid licence is required for live transactions."
            : "Setup incomplete. Complete setup and activation before live transactions.";
        EnabledModules = Enum.GetValues<ShopModules>()
            .Where(flag => flag != ShopModules.None && selected.Modules.HasFlag(flag))
            .Select(SetupNavigation.ModuleLabel)
            .ToArray();
        ModuleSummary = EnabledModules.Count == 0 ? "Product catalogue only" : EnabledModules.Count + " configured modules";
    }

    public string BusinessName { get; }
    public string BusinessLocation { get; }
    public string OwnerLabel { get; }
    public string BusinessIdentity { get; }
    public string SetupStatus { get; }
    public string ModuleSummary { get; }
    public IReadOnlyList<string> EnabledModules { get; }
}
