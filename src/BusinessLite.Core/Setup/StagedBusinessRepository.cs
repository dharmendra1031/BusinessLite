using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

// SQL only. The application service supplies an authenticated actor and owns the transaction.
internal static class StagedBusinessRepository
{
    internal static long CreateOwner(SqliteConnection db, SqliteTransaction tx,
        string ownerKey, string ownerDisplayName, string passwordHash)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO Users(UsernameKey,DisplayName,PasswordHash,AccountType)
            VALUES($owner,$display,$hash,'Normal') RETURNING Id;
            """;
        command.Parameters.AddWithValue("$owner", ownerKey);
        command.Parameters.AddWithValue("$display", ownerDisplayName);
        command.Parameters.AddWithValue("$hash", passwordHash);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    internal static long CreateBusiness(SqliteConnection db, SqliteTransaction tx,
        long developer, long owner, string name, string type, ShopProfile profile)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO Businesses(Name,BusinessType,Currency,TimeZoneId,
                PurchaseEnabled,InventoryEnabled,SupplierEnabled,SupplierPayablesEnabled,
                CustomerEnabled,CustomerCreditEnabled,SalesReturnEnabled,PurchaseReturnEnabled,
                CashRegisterEnabled,DiscountEnabled,SalesReportsEnabled)
            VALUES($name,$type,'INR','India Standard Time',
                $purchase,$inventory,$purchase,$full,$customer,$customer,$full,$full,$full,$full,1)
            RETURNING Id;
            """;
        bool full = profile == ShopProfile.FullRetail;
        bool purchase = full || profile == ShopProfile.BillingPurchase;
        bool inventory = full || profile == ShopProfile.BillingInventory;
        bool customer = full || profile == ShopProfile.BillingCredit;
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$type", type);
        command.Parameters.AddWithValue("$purchase", purchase ? 1 : 0);
        command.Parameters.AddWithValue("$inventory", inventory ? 1 : 0);
        command.Parameters.AddWithValue("$customer", customer ? 1 : 0);
        command.Parameters.AddWithValue("$full", full ? 1 : 0);
        long business = Convert.ToInt64(command.ExecuteScalar());
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO Locations(BusinessId,Code,Name,IsDefault) VALUES($business,'MAIN','Main',1);
            INSERT INTO BusinessUsers(BusinessId,UserId,Role,AllLocations) VALUES($business,$owner,'Owner',1);
            INSERT INTO NumberSequences(BusinessId,Type,Series,NextNumber) VALUES($business,'Sale','S',1);
            INSERT INTO ReceiptProfiles(BusinessId,Version,MerchantName,Layout)
            VALUES($business,1,$name,'Thermal80');
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($business,$developer,'StageBusiness','Business',$now,$profile);
            """;
        command.Parameters.AddWithValue("$business", business);
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$developer", developer);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$profile", profile.ToString());
        command.ExecuteNonQuery();
        return business;
    }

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
        (ShopModules.SalesReports, "SalesReportsEnabled")
    ];

    internal static bool IsOwner(SqliteConnection db, SqliteTransaction tx, long owner, long? business)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM BusinessUsers m
                JOIN Businesses b ON b.Id=m.BusinessId
                WHERE m.UserId=$owner AND m.Role='Owner' AND m.Active=1 AND b.Active=1
                AND ($business IS NULL OR m.BusinessId=$business));
            """;
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$business", (object?)business ?? DBNull.Value);
        return Convert.ToInt64(command.ExecuteScalar()) == 1;
    }

    internal static List<StagedShop> List(SqliteConnection db, SqliteTransaction tx)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT Id,Name,SettingsRevision," +
            string.Join(",", ModuleFields.Select(field => field.Column)) +
            " FROM Businesses WHERE SetupComplete=0 AND Active=1 ORDER BY Name,Id;";

        var shops = new List<StagedShop>();
        using var row = command.ExecuteReader();
        while (row.Read())
        {
            ShopModules modules = ShopModules.None;
            for (int index = 0; index < ModuleFields.Length; index++)
            {
                if (row.GetInt64(index + 3) == 1)
                    modules |= ModuleFields[index].Flag;
            }

            shops.Add(new StagedShop(row.GetInt64(0), row.GetString(1), row.GetInt64(2), modules));
        }

        return shops;
    }

    internal static void UpdateModules(SqliteConnection db, SqliteTransaction tx,
        long developer, long owner, long businessId, long expectedRevision, ShopModules flags)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "UPDATE Businesses SET " +
            string.Join(",", ModuleFields.Select((field, index) => field.Column + "=$m" + index)) +
            ",SettingsRevision=SettingsRevision+1 WHERE Id=$id AND SettingsRevision=$revision AND SetupComplete=0 AND Active=1" +
            " AND NOT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$id)" +
            " AND NOT EXISTS(SELECT 1 FROM Payments WHERE BusinessId=$id)" +
            " AND NOT EXISTS(SELECT 1 FROM StockBalances WHERE BusinessId=$id)" +
            " AND NOT EXISTS(SELECT 1 FROM CashRegisterSessions WHERE BusinessId=$id);";

        for (int index = 0; index < ModuleFields.Length; index++)
            command.Parameters.AddWithValue("$m" + index, flags.HasFlag(ModuleFields[index].Flag) ? 1 : 0);

        command.Parameters.AddWithValue("$id", businessId);
        command.Parameters.AddWithValue("$revision", expectedRevision);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Shop changed or is not eligible for staged editing.");

        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($id,$developer,'StageModules','Business',$now,$summary);
            """;
        command.Parameters.AddWithValue("$id", businessId);
        command.Parameters.AddWithValue("$developer", developer);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$summary", $"Revision {expectedRevision} -> {expectedRevision + 1}; owner #{owner}; modules {flags}");
        command.ExecuteNonQuery();
    }
}
