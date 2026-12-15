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
        OwnerLabel = ShopUi.Text("Owner: ", "मालिक: ") + selected.OwnerName;
        BusinessIdentity = ShopUi.Text("Currency: ", "मुद्रा: ") + selected.Currency;
        SetupStatus = selected.InstallationSetupComplete && selected.BusinessSetupComplete
            ? ShopUi.Text("Setup complete. A valid licence is required for live transactions.", "दुकान तैयार है। असली बिल के लिए वैध लाइसेंस जरूरी है।")
            : ShopUi.Text("Setup incomplete. Complete setup and activation before live transactions.", "दुकान का सेटअप और लाइसेंस पूरा करें।");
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
