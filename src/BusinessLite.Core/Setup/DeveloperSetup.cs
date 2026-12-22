using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

public enum ShopProfile { BillingOnly, BillingCredit, BillingPurchase, BillingInventory, FullRetail, PurchaseOnly, InventoryOnly, ProductOnly, CustomerOnly, SupplierOnly, CashOnly }

internal sealed class ExistingOwnerAuthorizationException : UnauthorizedAccessException
{
    internal ExistingOwnerAuthorizationException() : base("Existing owner authorization failed.") { }
}

internal sealed class DeveloperSessionExpiredException : UnauthorizedAccessException
{
    internal DeveloperSessionExpiredException() : base("Developer session expired or access revoked. Sign in again.") { }
}

public static partial class DeveloperSetup
{
    internal static ShopModules ProfileModules(ShopProfile profile)
    {
        const ShopModules billing = ShopModules.Billing | ShopModules.SalesReports;
        const ShopModules purchase = ShopModules.Purchase | ShopModules.Supplier;
        const ShopModules credit = ShopModules.Customer | ShopModules.CustomerCredit;
        return profile switch
        {
            ShopProfile.BillingOnly => billing,
            ShopProfile.BillingCredit => billing | credit,
            ShopProfile.BillingPurchase => billing | purchase,
            ShopProfile.BillingInventory => billing | ShopModules.Inventory,
            ShopProfile.FullRetail => billing | purchase | credit | ShopModules.Inventory |
                ShopModules.SupplierPayables | ShopModules.SalesReturn | ShopModules.PurchaseReturn |
                ShopModules.CashRegister | ShopModules.Discount,
            ShopProfile.PurchaseOnly => purchase,
            ShopProfile.InventoryOnly => ShopModules.Inventory,
            ShopProfile.ProductOnly => ShopModules.None,
            ShopProfile.CustomerOnly => ShopModules.Customer,
            ShopProfile.SupplierOnly => ShopModules.Supplier,
            ShopProfile.CashOnly => ShopModules.CashRegister,
            _ => throw new ArgumentException("Unknown shop profile.")
        };
    }

    public static string ProfileDescription(ShopProfile profile)
    {
        ShopModules modules = ProfileModules(profile);
        string description = "Products, Units";
        foreach (ShopModules module in Enum.GetValues<ShopModules>())
        {
            if (module != ShopModules.None && modules.HasFlag(module))
                description += ", " + BusinessLite.Core.Presentation.SetupNavigation.ModuleLabel(module);
        }
        return modules.HasFlag(ShopModules.Billing) ? description : description + "; billing off";
    }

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

    // In-process identity, never a retained password. Validate in the operation transaction.
    internal sealed class Session : IDisposable
    {
        private static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(10);
        private readonly long userId, revision;
        private readonly string installation;
        private readonly object gate = new();
        private readonly TimeProvider clock;
        private long lastAccess;
        private bool closed;

        private Session(long userId, long revision, string installation, TimeProvider clock)
        {
            this.userId = userId;
            this.revision = revision;
            this.installation = installation;
            this.clock = clock;
            lastAccess = clock.GetTimestamp();
        }

        internal bool IsExpired
        {
            get { lock (gate) return closed || clock.GetElapsedTime(lastAccess) >= IdleLimit; }
        }

        internal static Session? SignIn(string path, string username, string password, TimeProvider? clock = null)
        {
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: false);
            long? id = Authenticate(db, tx, UsernameKey(username), password);
            if (!id.HasValue) { tx.Commit(); return null; }
            using var command = db.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                SELECT u.SecurityRevision,i.InstallationId FROM Users u
                CROSS JOIN InstallationSettings i WHERE u.Id=$id AND i.Id=1;
                """;
            command.Parameters.AddWithValue("$id", id.Value);
            Session session;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read()) throw new UnauthorizedAccessException("Developer identity unavailable.");
                session = new Session(id.Value, row.GetInt64(0), row.GetString(1), clock ?? TimeProvider.System);
            }
            tx.Commit();
            return session;
        }

        internal long? Authorize(SqliteConnection db, SqliteTransaction tx)
        {
            lock (gate)
            {
                if (IsExpired) { closed = true; throw new DeveloperSessionExpiredException(); }
                using var command = db.CreateCommand();
                command.Transaction = tx;
                command.CommandText = """
                    SELECT u.Id FROM Users u CROSS JOIN InstallationSettings i
                    WHERE u.Id=$id AND u.AccountType='Developer' AND u.Active=1
                        AND u.SecurityRevision=$revision AND i.Id=1 AND i.InstallationId=$installation
                        AND u.LockedUntilUtc IS NULL;
                    """;
                command.Parameters.AddWithValue("$id", userId);
                command.Parameters.AddWithValue("$revision", revision);
                command.Parameters.AddWithValue("$installation", installation);
                if (command.ExecuteScalar() is null) { closed = true; throw new DeveloperSessionExpiredException(); }
                lastAccess = clock.GetTimestamp();
                return userId;
            }
        }

        public void Dispose() { lock (gate) closed = true; }
    }

    // Pre-licence staging only. Neither the installation nor the business is marked ready.
    public static long StageBusiness(string path, string developerUsername, string developerPassword,
        string businessName, string businessType, ShopProfile profile,
        string ownerUsername, string ownerName, string ownerPassword, bool useExistingOwner = false)
        => StageBusiness(path, (db, tx) => Authenticate(db, tx, UsernameKey(developerUsername), developerPassword),
            businessName, businessType, profile, ownerUsername, ownerName, ownerPassword, useExistingOwner);

    internal static long StageBusiness(string path, Func<SqliteConnection, SqliteTransaction, long?> authorize,
        string businessName, string businessType, ShopProfile profile,
        string ownerUsername, string ownerName, string ownerPassword, bool useExistingOwner = false)
        => StageBusiness(path, authorize, businessName, businessType, ProfileModules(profile),
            ownerUsername, ownerName, ownerPassword, useExistingOwner);

    public static long StageBusiness(string path, string developerUsername, string developerPassword,
        string businessName, string businessType, ShopModules modules,
        string ownerUsername, string ownerName, string ownerPassword, bool useExistingOwner = false)
        => StageBusiness(path, (db, tx) => Authenticate(db, tx, UsernameKey(developerUsername), developerPassword),
            businessName, businessType, modules, ownerUsername, ownerName, ownerPassword, useExistingOwner);

    internal static long StageBusiness(string path, Func<SqliteConnection, SqliteTransaction, long?> authorize,
        string businessName, string businessType, ShopModules modules,
        string ownerUsername, string ownerName, string ownerPassword, bool useExistingOwner = false)
    {
        string name = Required(businessName, 200);
        string type = Required(businessType, 100);
        string ownerKey = UsernameKey(ownerUsername);
        string ownerDisplayName = useExistingOwner ? "" : Required(ownerName, 200);
        if (ModuleDependencyError(modules) is string error) throw new ArgumentException(error, nameof(modules));
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? developer = authorize(db, tx);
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

        long business = StagedBusinessRepository.CreateBusiness(db, tx, developer.Value, owner, name, type, modules);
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
