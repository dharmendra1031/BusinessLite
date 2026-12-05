using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

public enum ShopProfile { BillingOnly, BillingCredit, BillingPurchase, BillingInventory, FullRetail }

public static partial class DeveloperSetup
{
    public static string ProfileDescription(ShopProfile profile) => profile switch
    {
        ShopProfile.BillingOnly => "Products, Units, POS Billing, Sales Reports",
        ShopProfile.BillingCredit => "Products, Units, POS Billing, Customer, Customer Credit, Sales Reports",
        ShopProfile.BillingPurchase => "Products, Units, POS Billing, Purchase, Supplier, Sales Reports",
        ShopProfile.BillingInventory => "Products, Units, POS Billing, Inventory, Sales Reports",
        ShopProfile.FullRetail => "Products, Units, POS Billing, Purchase, Inventory, Supplier, Supplier Payables, Customer, Customer Credit, Sales Return, Purchase Return, Cash Register, Discount, Sales Reports",
        _ => throw new ArgumentException("Unknown shop profile.")
    };

    // Only for authorized local commissioning on a NEW file.
    // Installer/OS authorization integration is still required before production use.
    public static void Commission(string path, string username, string displayName, string password)
    {
        string key = UsernameKey(username);
        string name = Required(displayName, 200);
        LocalDatabase.CreateCommissioned(path, key, name, Passwords.Hash(password));
    }

    public static bool VerifyDeveloper(string path, string username, string password)
    {
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? user = Authenticate(db, tx, UsernameKey(username), password);
        tx.Commit();
        return user.HasValue;
    }

    // Pre-licence staging only. Neither the installation nor the business is marked ready.
    // Each sensitive operation requires the developer's password again.
    public static long StageBusiness(string path, string developerUsername, string developerPassword,
        string businessName, string businessType, ShopProfile profile,
        string ownerUsername, string ownerName, string ownerPassword, bool useExistingOwner = false)
    {
        string name = Required(businessName, 200);
        string type = Required(businessType, 100);
        string ownerKey = UsernameKey(ownerUsername);
        string ownerDisplayName = useExistingOwner ? "" : Required(ownerName, 200);
        if (!Enum.IsDefined(profile)) throw new ArgumentException("Unknown shop profile.");
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? developer = Authenticate(db, tx, UsernameKey(developerUsername), developerPassword);
        if (!developer.HasValue)
        {
            tx.Commit(); // Persist failed-attempt throttling even when denied.
            throw new UnauthorizedAccessException("Developer authentication failed.");
        }
        using var command = db.CreateCommand();
        command.Transaction = tx;
        long owner;
        if (useExistingOwner)
        {
            long? existing = Authenticate(db, tx, ownerKey, ownerPassword, "Normal");
            if (!existing.HasValue || !IsOwner(db, tx, existing.Value, null))
            {
                tx.Commit();
                throw new UnauthorizedAccessException("Existing owner authorization failed.");
            }
            owner = existing.Value;
        }
        else
        {
            command.CommandText = """
                INSERT INTO Users(UsernameKey,DisplayName,PasswordHash,AccountType)
                VALUES($owner,$display,$hash,'Normal') RETURNING Id;
                """;
            command.Parameters.AddWithValue("$owner", ownerKey);
            command.Parameters.AddWithValue("$display", ownerDisplayName);
            command.Parameters.AddWithValue("$hash", Passwords.Hash(ownerPassword));
            owner = Convert.ToInt64(command.ExecuteScalar());
        }
        command.Parameters.Clear();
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
        command.Parameters.AddWithValue("$developer", developer.Value);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$profile", profile.ToString());
        command.ExecuteNonQuery();
        tx.Commit();
        return business;
    }

    internal static long? Authenticate(SqliteConnection db, SqliteTransaction tx, string key, string password, string accountType = "Developer")
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT Id,PasswordHash,FailedAttempts,LockedUntilUtc FROM Users
            WHERE UsernameKey=$key AND AccountType=$accountType AND Active=1;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$accountType", accountType);
        long id;
        string hash;
        int attempts;
        string? lockedUntil;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) return null;
            id = row.GetInt64(0);
            hash = row.GetString(1);
            attempts = row.GetInt32(2);
            lockedUntil = row.IsDBNull(3) ? null : row.GetString(3);
        }
        var now = DateTimeOffset.UtcNow;
        if (lockedUntil is not null)
        {
            if (!DateTimeOffset.TryParse(lockedUntil, out var until) || until > now) return null;
            attempts = 0;
        }
        bool valid = Passwords.Verify(password, hash);
        attempts = valid ? 0 : Math.Min(5, attempts + 1);
        command.Parameters.Clear();
        command.CommandText = """
            UPDATE Users SET FailedAttempts=$attempts,LockedUntilUtc=$until WHERE Id=$id;
            """;
        command.Parameters.AddWithValue("$attempts", attempts);
        command.Parameters.AddWithValue("$until", attempts == 5 ? (object)now.AddSeconds(60).ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
        return valid ? id : null;
    }

    internal static string UsernameKey(string username)
        => Required(username, 128).ToUpperInvariant();

    private static string Required(string value, int max)
    {
        string result = value.Trim();
        if (result.Length == 0 || result.Length > max)
            throw new ArgumentException("Invalid required value.");
        return result;
    }
}
