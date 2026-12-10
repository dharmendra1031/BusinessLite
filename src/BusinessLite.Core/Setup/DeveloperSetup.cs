using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

public enum ShopProfile { BillingOnly, BillingCredit, BillingPurchase, BillingInventory, FullRetail, PurchaseOnly, InventoryOnly, ProductOnly, CustomerOnly, SupplierOnly, CashOnly }

internal sealed class ExistingOwnerAuthorizationException : UnauthorizedAccessException
{
    internal ExistingOwnerAuthorizationException() : base("Existing owner authorization failed.") { }
}

public static partial class DeveloperSetup
{
    public static string ProfileDescription(ShopProfile profile) => profile switch
    {
        ShopProfile.BillingOnly => "Products, Units, POS Billing, Sales Reports",
        ShopProfile.BillingCredit => "Products, Units, POS Billing, Customer, Customer Credit, Sales Reports",
        ShopProfile.BillingPurchase => "Products, Units, POS Billing, Purchase, Supplier, Sales Reports",
        ShopProfile.BillingInventory => "Products, Units, POS Billing, Inventory, Sales Reports",
        ShopProfile.FullRetail => "Products, Units, POS Billing, Purchase, Inventory, Supplier, Supplier Payables, Customer, Customer Credit, Sales Return, Purchase Return, Cash Register, Discount, Sales Reports",
        ShopProfile.PurchaseOnly => "Products, Units, Purchase, Supplier; billing off",
        ShopProfile.InventoryOnly => "Products, Units, Inventory; billing off",
        ShopProfile.ProductOnly => "Products and Units only; billing off",
        ShopProfile.CustomerOnly => "Customer master; billing off",
        ShopProfile.SupplierOnly => "Supplier master; billing off",
        ShopProfile.CashOnly => "Cash register configuration; billing off",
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
        long owner;
        if (useExistingOwner)
        {
            long? existing = Authenticate(db, tx, ownerKey, ownerPassword, "Normal");
            if (!existing.HasValue || !StagedBusinessRepository.IsOwner(db, tx, existing.Value, null))
            {
                tx.Commit();
                throw new ExistingOwnerAuthorizationException();
            }
            owner = existing.Value;
        }
        else
        {
            owner = StagedBusinessRepository.CreateOwner(db, tx, ownerKey, ownerDisplayName,
                Passwords.Hash(ownerPassword));
        }

        long business = StagedBusinessRepository.CreateBusiness(db, tx, developer.Value, owner, name, type, profile);
        tx.Commit();
        return business;
    }

    internal static long? Authenticate(SqliteConnection db, SqliteTransaction tx, string key, string password, string accountType = "Developer")
        => CredentialAuthenticator.Authenticate(db, tx, key, password, accountType);

    internal static string UsernameKey(string username)
        => CredentialAuthenticator.UsernameKey(username);

    private static string Required(string value, int max)
    {
        string result = value.Trim();
        if (result.Length == 0 || result.Length > max)
            throw new ArgumentException("Invalid required value.");
        return result;
    }
}
