using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

// Column names are fixed schema identifiers, never user input.
// All read and update mappings use the same ordered definition.
internal static class ShopModuleColumns
{
    private static readonly (ShopModules Flag, string Column)[] ModuleFields =
    [
        (ShopModules.Purchase, "PurchaseEnabled"),
        (ShopModules.Inventory, "InventoryEnabled"),
        (ShopModules.Supplier, "SupplierEnabled"),
        (ShopModules.SupplierPayables, "SupplierPayablesEnabled"),
        (ShopModules.Customer, "CustomerEnabled"),
        (ShopModules.CustomerCredit, "CustomerCreditEnabled"),
        (ShopModules.SalesReturn, "SalesReturnEnabled"),
        (ShopModules.PurchaseReturn, "PurchaseReturnEnabled"),
        (ShopModules.CashRegister, "CashRegisterEnabled"),
        (ShopModules.Discount, "DiscountEnabled"),
        (ShopModules.SalesReports, "SalesReportsEnabled"),
        (ShopModules.Billing, "BillingEnabled")
    ];

    internal static string SelectColumns(string prefix = "") =>
        string.Join(",", ModuleFields.Select(module => prefix + module.Column));

    internal static string UpdateAssignments =>
        string.Join(",", ModuleFields.Select((module, index) => module.Column + "=$m" + index));

    internal static ShopModules Read(SqliteDataReader row, int firstColumn)
    {
        ShopModules modules = ShopModules.None;
        for (int index = 0; index < ModuleFields.Length; index++)
        {
            if (row.GetInt64(firstColumn + index) == 1)
                modules |= ModuleFields[index].Flag;
        }

        return modules;
    }

    internal static void BindUpdate(SqliteCommand command, ShopModules modules)
    {
        for (int index = 0; index < ModuleFields.Length; index++)
            command.Parameters.AddWithValue("$m" + index, modules.HasFlag(ModuleFields[index].Flag) ? 1 : 0);
    }
}
