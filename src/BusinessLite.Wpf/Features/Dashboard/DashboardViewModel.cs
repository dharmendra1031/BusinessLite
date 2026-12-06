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
        BusinessIdentity = $"Business #{selected.BusinessId}  |  {selected.Currency}";
        EnabledModules = Enum.GetValues<ShopModules>()
            .Where(flag => flag != ShopModules.None && selected.Modules.HasFlag(flag))
            .Select(SetupNavigation.ModuleLabel)
            .ToArray();
    }

    public string BusinessName { get; }
    public string BusinessLocation { get; }
    public string OwnerLabel { get; }
    public string BusinessIdentity { get; }
    public IReadOnlyList<string> EnabledModules { get; }
}
