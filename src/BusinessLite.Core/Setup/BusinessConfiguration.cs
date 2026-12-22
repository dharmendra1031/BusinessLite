using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

[Flags]
public enum ShopModules
{
    None = 0,
    Purchase = 1,
    Inventory = 2,
    Supplier = 4,
    SupplierPayables = 8,
    Customer = 16,
    CustomerCredit = 32,
    SalesReturn = 64,
    PurchaseReturn = 128,
    CashRegister = 256,
    Discount = 512,
    SalesReports = 1024,
    Billing = 2048
}

public sealed record StagedShop(long Id, string Name, long Revision, ShopModules Modules)
{
    public bool SetupComplete { get; init; }
    public override string ToString() => $"{Name} (#{Id}) — {(SetupComplete ? "Complete" : "Pending setup")}";
}

internal sealed record DeveloperOverview(bool InstallationComplete, long ActiveBusinesses, long IncompleteBusinesses);

public static partial class DeveloperSetup
{
    internal static DeveloperOverview ReadOverview(string path, string developerUsername, string developerPassword)
        => ReadOverview(path, (db, tx) => Authenticate(db, tx, UsernameKey(developerUsername), developerPassword));

    internal static DeveloperOverview ReadOverview(string path, Func<SqliteConnection, SqliteTransaction, long?> authorize)
    {
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? developer = authorize(db, tx);
        if (!developer.HasValue)
        {
            tx.Commit();
            throw new UnauthorizedAccessException("Developer authentication failed.");
        }
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT SetupComplete,
                (SELECT COUNT(*) FROM Businesses WHERE Active=1),
                (SELECT COUNT(*) FROM Businesses WHERE Active=1 AND SetupComplete=0)
            FROM InstallationSettings WHERE Id=1;
            """;
        DeveloperOverview result;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidOperationException("Installation settings missing.");
            result = new DeveloperOverview(row.GetInt64(0) == 1, row.GetInt64(1), row.GetInt64(2));
        }
        tx.Commit();
        return result;
    }

    public static List<StagedShop> ListStagedBusinesses(string path, string developerUsername, string developerPassword)
        => ListStagedBusinesses(path, (db, tx) => Authenticate(db, tx, UsernameKey(developerUsername), developerPassword));

    internal static List<StagedShop> ListStagedBusinesses(string path, Func<SqliteConnection, SqliteTransaction, long?> authorize)
    {
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? developer = authorize(db, tx);
        if (!developer.HasValue)
        {
            tx.Commit();
            throw new UnauthorizedAccessException("Developer authentication failed.");
        }
        var shops = StagedBusinessRepository.List(db, tx);
        tx.Commit();
        return shops;
    }

    // Only unfinished, unused shops can be edited here. Live transitions need their own financial guards.
    public static void SaveStagedModules(string path, string developerUsername, string developerPassword,
        long businessId, long expectedRevision, ShopModules flags, string ownerUsername, string ownerPassword)
    {
        SaveStagedModulesCore(path, (db, tx) => Authenticate(db, tx, UsernameKey(developerUsername), developerPassword), businessId, expectedRevision,
            flags, ownerUsername, ownerPassword, refresh: false);
    }

    internal static List<StagedShop> SaveStagedModulesAndRead(string path, string developerUsername,
        string developerPassword, long businessId, long expectedRevision, ShopModules flags,
        string ownerUsername, string ownerPassword)
        => SaveStagedModulesCore(path, (db, tx) => Authenticate(db, tx, UsernameKey(developerUsername), developerPassword), businessId, expectedRevision,
            flags, ownerUsername, ownerPassword, refresh: true);

    internal static List<StagedShop> SaveStagedModulesAndRead(string path,
        Func<SqliteConnection, SqliteTransaction, long?> authorize, long businessId, long expectedRevision,
        ShopModules flags, string ownerUsername, string ownerPassword)
        => SaveStagedModulesCore(path, authorize, businessId, expectedRevision, flags, ownerUsername, ownerPassword, refresh: true);

    internal static List<StagedShop> CompleteBusiness(string path, Session session, StagedShop shop,
        string ownerUsername, string ownerPassword, Func<bool> licenceValid)
    {
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long developer = session.Authorize(db, tx) ?? throw new UnauthorizedAccessException("Developer access denied.");
        if (!licenceValid())
            throw new InvalidOperationException("Activate a valid software licence before completing setup.");
        long? owner = Authenticate(db, tx, UsernameKey(ownerUsername), ownerPassword, "Normal");
        if (!owner.HasValue || !StagedBusinessRepository.IsOwner(db, tx, owner.Value, shop.Id))
        {
            tx.Commit();
            throw new ExistingOwnerAuthorizationException();
        }
        StagedBusinessRepository.Complete(db, tx, developer, owner.Value, shop.Id, shop.Revision);
        var shops = StagedBusinessRepository.List(db, tx);
        tx.Commit();
        return shops;
    }

    // Explicit module selection; only dependencies of a requested feature are selected.
    public static ShopModules ChangeModuleSelection(ShopModules selected, ShopModules module, bool enabled)
    {
        if (module == ShopModules.None || !Enum.IsDefined(module))
            throw new ArgumentException("Unknown module selection.", nameof(module));
        if (enabled)
        {
            selected |= module;
            if ((selected & (ShopModules.SalesReturn | ShopModules.Discount | ShopModules.SalesReports)) != 0)
                selected |= ShopModules.Billing;
            if (selected.HasFlag(ShopModules.CustomerCredit))
                selected |= ShopModules.Customer;
            if (selected.HasFlag(ShopModules.SupplierPayables))
                selected |= ShopModules.Supplier | ShopModules.Purchase;
            if (selected.HasFlag(ShopModules.PurchaseReturn))
                selected |= ShopModules.Purchase;
        }
        else
        {
            selected &= ~module;
            if (!selected.HasFlag(ShopModules.Billing))
                selected &= ~(ShopModules.SalesReturn | ShopModules.Discount | ShopModules.SalesReports);
            if (!selected.HasFlag(ShopModules.Customer))
                selected &= ~ShopModules.CustomerCredit;
            if (!selected.HasFlag(ShopModules.Supplier) || !selected.HasFlag(ShopModules.Purchase))
                selected &= ~ShopModules.SupplierPayables;
            if (!selected.HasFlag(ShopModules.Purchase))
                selected &= ~ShopModules.PurchaseReturn;
        }
        return selected;
    }

    internal static string? ModuleDependencyError(ShopModules flags)
    {
        const ShopModules allowed = ShopModules.Purchase | ShopModules.Inventory | ShopModules.Supplier |
            ShopModules.SupplierPayables | ShopModules.Customer | ShopModules.CustomerCredit |
            ShopModules.SalesReturn | ShopModules.PurchaseReturn | ShopModules.CashRegister |
            ShopModules.Discount | ShopModules.SalesReports | ShopModules.Billing;
        if ((flags & ~allowed) != 0)
            return "Unknown module selection.";
        if (!flags.HasFlag(ShopModules.Billing) &&
            (flags & (ShopModules.SalesReturn | ShopModules.Discount | ShopModules.SalesReports)) != 0)
            return "Sales return, discount or sales reports requires Billing.";
        if (flags.HasFlag(ShopModules.CustomerCredit) && !flags.HasFlag(ShopModules.Customer))
            return "Customer credit requires Customer master.";
        if (flags.HasFlag(ShopModules.SupplierPayables) &&
            (!flags.HasFlag(ShopModules.Supplier) || !flags.HasFlag(ShopModules.Purchase)))
            return "Supplier payables requires Supplier master and Purchase.";
        if (flags.HasFlag(ShopModules.PurchaseReturn) && !flags.HasFlag(ShopModules.Purchase))
            return "Purchase return requires Purchase.";
        return null;
    }

    private static List<StagedShop> SaveStagedModulesCore(string path,
        Func<SqliteConnection, SqliteTransaction, long?> authorize, long businessId, long expectedRevision, ShopModules flags,
        string ownerUsername, string ownerPassword, bool refresh)
    {
        if (ModuleDependencyError(flags) is string error)
            throw new ArgumentException(error);
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? developer = authorize(db, tx);
        if (!developer.HasValue)
        {
            tx.Commit();
            throw new UnauthorizedAccessException("Developer authentication failed.");
        }
        long? owner = Authenticate(db, tx, UsernameKey(ownerUsername), ownerPassword, "Normal");
        if (!owner.HasValue || !StagedBusinessRepository.IsOwner(db, tx, owner.Value, businessId))
        {
            tx.Commit();
            throw new UnauthorizedAccessException("Business owner authorization failed.");
        }
        StagedBusinessRepository.UpdateModules(db, tx, developer.Value, owner.Value, businessId, expectedRevision, flags);
        // Build the refreshed snapshot before commit: a read failure rolls back the write.
        List<StagedShop> shops = refresh ? StagedBusinessRepository.List(db, tx) : [];
        tx.Commit();
        return shops;
    }
}
