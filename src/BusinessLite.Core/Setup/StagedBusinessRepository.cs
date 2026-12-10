using BusinessLite.Core.Database;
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
            VALUES($owner,$display,$hash,'Normal')
            ON CONFLICT(UsernameKey) DO NOTHING RETURNING Id;
            """;
        command.Parameters.AddWithValue("$owner", ownerKey);
        command.Parameters.AddWithValue("$display", ownerDisplayName);
        command.Parameters.AddWithValue("$hash", passwordHash);
        object? id = command.ExecuteScalar();
        if (id is null)
            throw new ArgumentException("Username already exists. Choose another username or use the existing owner.", "ownerUsername");
        return Convert.ToInt64(id);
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
                CashRegisterEnabled,DiscountEnabled,SalesReportsEnabled,BillingEnabled)
            VALUES($name,$type,'INR','India Standard Time',
                $purchase,$inventory,$supplier,$payables,$customer,$credit,$salesReturn,$purchaseReturn,
                $cash,$discount,$reports,$billing)
            RETURNING Id;
            """;
        ShopModules modules = DeveloperSetup.ProfileModules(profile);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$type", type);
        command.Parameters.AddWithValue("$purchase", modules.HasFlag(ShopModules.Purchase) ? 1 : 0);
        command.Parameters.AddWithValue("$inventory", modules.HasFlag(ShopModules.Inventory) ? 1 : 0);
        command.Parameters.AddWithValue("$supplier", modules.HasFlag(ShopModules.Supplier) ? 1 : 0);
        command.Parameters.AddWithValue("$payables", modules.HasFlag(ShopModules.SupplierPayables) ? 1 : 0);
        command.Parameters.AddWithValue("$customer", modules.HasFlag(ShopModules.Customer) ? 1 : 0);
        command.Parameters.AddWithValue("$credit", modules.HasFlag(ShopModules.CustomerCredit) ? 1 : 0);
        command.Parameters.AddWithValue("$salesReturn", modules.HasFlag(ShopModules.SalesReturn) ? 1 : 0);
        command.Parameters.AddWithValue("$purchaseReturn", modules.HasFlag(ShopModules.PurchaseReturn) ? 1 : 0);
        command.Parameters.AddWithValue("$cash", modules.HasFlag(ShopModules.CashRegister) ? 1 : 0);
        command.Parameters.AddWithValue("$discount", modules.HasFlag(ShopModules.Discount) ? 1 : 0);
        command.Parameters.AddWithValue("$reports", modules.HasFlag(ShopModules.SalesReports) ? 1 : 0);
        command.Parameters.AddWithValue("$billing", modules.HasFlag(ShopModules.Billing) ? 1 : 0);
        long business = Convert.ToInt64(command.ExecuteScalar());
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO Locations(BusinessId,Code,Name,IsDefault) VALUES($business,'MAIN','Main',1);
            INSERT INTO BusinessUsers(BusinessId,UserId,Role,AllLocations) VALUES($business,$owner,'Owner',1);
            INSERT INTO Parties(BusinessId,Name,Role,OwnerUserId)
                SELECT $business,DisplayName,'Owner',Id FROM Users WHERE Id=$owner;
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
        command.CommandText = "SELECT Id,Name,SettingsRevision,SetupComplete," +
            ShopModuleColumns.SelectColumns() +
            " FROM Businesses WHERE Active=1 ORDER BY Name,Id;";

        var shops = new List<StagedShop>();
        using var row = command.ExecuteReader();
        while (row.Read())
        {
            ShopModules modules = ShopModuleColumns.Read(row, 4);

            shops.Add(new StagedShop(row.GetInt64(0), row.GetString(1), row.GetInt64(2), modules)
            { SetupComplete = row.GetInt64(3) == 1 });
        }

        return shops;
    }

    internal static void Complete(SqliteConnection db, SqliteTransaction tx, long developer, long owner,
        long businessId, long expectedRevision)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            UPDATE Businesses SET SetupComplete=1,SettingsRevision=SettingsRevision+1
            WHERE Id=$id AND Active=1 AND SetupComplete=0 AND SettingsRevision=$revision
                AND EXISTS(SELECT 1 FROM Locations WHERE BusinessId=$id AND IsDefault=1 AND Active=1)
                AND EXISTS(SELECT 1 FROM ReceiptProfiles WHERE BusinessId=$id)
                AND EXISTS(SELECT 1 FROM NumberSequences WHERE BusinessId=$id AND Type='Sale')
                AND EXISTS(SELECT 1 FROM BusinessUsers WHERE BusinessId=$id AND UserId=$owner AND Role='Owner' AND Active=1 AND AllLocations=1);
            """;
        command.Parameters.AddWithValue("$id", businessId);
        command.Parameters.AddWithValue("$revision", expectedRevision);
        command.Parameters.AddWithValue("$owner", owner);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Business setup is incomplete, already completed or changed. Refresh and review.");
        command.Parameters.Clear();
        command.CommandText = "UPDATE InstallationSettings SET SetupComplete=1 WHERE Id=1;";
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Installation settings missing.");
        command.CommandText = """
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($id,$developer,'CompleteBusiness','Business',$now,$summary);
            """;
        command.Parameters.AddWithValue("$id", businessId);
        command.Parameters.AddWithValue("$developer", developer);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$summary", $"Setup completed; owner #{owner}");
        command.ExecuteNonQuery();
    }

    internal static void UpdateModules(SqliteConnection db, SqliteTransaction tx,
        long developer, long owner, long businessId, long expectedRevision, ShopModules flags)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "UPDATE Businesses SET " +
            ShopModuleColumns.UpdateAssignments +
            ",SettingsRevision=SettingsRevision+1 WHERE Id=$id AND SettingsRevision=$revision AND SetupComplete=0 AND Active=1" +
            " AND NOT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$id)" +
            " AND NOT EXISTS(SELECT 1 FROM Payments WHERE BusinessId=$id)" +
            " AND NOT EXISTS(SELECT 1 FROM StockBalances WHERE BusinessId=$id)" +
            " AND NOT EXISTS(SELECT 1 FROM CashRegisterSessions WHERE BusinessId=$id);";

        ShopModuleColumns.BindUpdate(command, flags);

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
