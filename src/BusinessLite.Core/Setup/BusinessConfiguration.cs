using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

[Flags]
public enum ShopModules
{
    None=0, Purchase=1, Inventory=2, Supplier=4, SupplierPayables=8,
    Customer=16, CustomerCredit=32, SalesReturn=64, PurchaseReturn=128,
    CashRegister=256, Discount=512, SalesReports=1024
}

public sealed record StagedShop(long Id, string Name, long Revision, ShopModules Modules)
{
    public override string ToString() => $"{Name} (#{Id})";
}

public static partial class DeveloperSetup
{
    private static readonly (ShopModules Flag, string Column)[] ModuleFields =
    [
        (ShopModules.Purchase,"PurchaseEnabled"), (ShopModules.Inventory,"InventoryEnabled"),
        (ShopModules.Supplier,"SupplierEnabled"), (ShopModules.SupplierPayables,"SupplierPayablesEnabled"),
        (ShopModules.Customer,"CustomerEnabled"), (ShopModules.CustomerCredit,"CustomerCreditEnabled"),
        (ShopModules.SalesReturn,"SalesReturnEnabled"), (ShopModules.PurchaseReturn,"PurchaseReturnEnabled"),
        (ShopModules.CashRegister,"CashRegisterEnabled"), (ShopModules.Discount,"DiscountEnabled"),
        (ShopModules.SalesReports,"SalesReportsEnabled")
    ];

    private static bool IsOwner(SqliteConnection db, SqliteTransaction tx, long owner, long? business)
    {
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="""
            SELECT EXISTS(SELECT 1 FROM BusinessUsers m
                JOIN Businesses b ON b.Id=m.BusinessId
                WHERE m.UserId=$owner AND m.Role='Owner' AND m.Active=1 AND b.Active=1
                AND ($business IS NULL OR m.BusinessId=$business));
            """;
        cmd.Parameters.AddWithValue("$owner",owner);
        cmd.Parameters.AddWithValue("$business",(object?)business ?? DBNull.Value);
        return Convert.ToInt64(cmd.ExecuteScalar())==1;
    }

    public static List<StagedShop> ListStagedBusinesses(string path, string developerUsername, string developerPassword)
    {
        using var db=LocalDatabase.Open(path);
        using var tx=db.BeginTransaction(deferred:false);
        long? developer=Authenticate(db,tx,UsernameKey(developerUsername),developerPassword);
        if (!developer.HasValue) { tx.Commit(); throw new UnauthorizedAccessException("Developer authentication failed."); }
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="SELECT Id,Name,SettingsRevision,"+string.Join(",",ModuleFields.Select(x=>x.Column))+
            " FROM Businesses WHERE SetupComplete=0 AND Active=1 ORDER BY Name,Id;";
        var shops=new List<StagedShop>();
        using(var row=cmd.ExecuteReader())
        {
            while(row.Read())
            {
                ShopModules flags=ShopModules.None;
                for(int i=0;i<ModuleFields.Length;i++)
                    if(row.GetInt64(i+3)==1) flags|=ModuleFields[i].Flag;
                shops.Add(new StagedShop(row.GetInt64(0),row.GetString(1),row.GetInt64(2),flags));
            }
        }
        tx.Commit();
        return shops;
    }

    // Only unfinished, unused shops can be edited here. Live transitions need their own financial guards.
    public static void SaveStagedModules(string path,string developerUsername,string developerPassword,
        long businessId,long expectedRevision,ShopModules flags,string ownerUsername,string ownerPassword)
    {
        const ShopModules allowed=(ShopModules)2047;
        if ((flags & ~allowed)!=0 ||
            (flags.HasFlag(ShopModules.CustomerCredit) && !flags.HasFlag(ShopModules.Customer)) ||
            (flags.HasFlag(ShopModules.SupplierPayables) && (!flags.HasFlag(ShopModules.Supplier) || !flags.HasFlag(ShopModules.Purchase))) ||
            (flags.HasFlag(ShopModules.PurchaseReturn) && !flags.HasFlag(ShopModules.Purchase)))
            throw new ArgumentException("Invalid module dependencies.");
        using var db=LocalDatabase.Open(path);
        using var tx=db.BeginTransaction(deferred:false);
        long? developer=Authenticate(db,tx,UsernameKey(developerUsername),developerPassword);
        if (!developer.HasValue) { tx.Commit(); throw new UnauthorizedAccessException("Developer authentication failed."); }
        long? owner=Authenticate(db,tx,UsernameKey(ownerUsername),ownerPassword,"Normal");
        if (!owner.HasValue || !IsOwner(db,tx,owner.Value,businessId))
        { tx.Commit(); throw new UnauthorizedAccessException("Business owner authorization failed."); }
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="UPDATE Businesses SET "+string.Join(",",ModuleFields.Select((x,i)=>x.Column+"=$m"+i))+
            ",SettingsRevision=SettingsRevision+1 WHERE Id=$id AND SettingsRevision=$revision AND SetupComplete=0 AND Active=1"+
            " AND NOT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$id)"+
            " AND NOT EXISTS(SELECT 1 FROM Payments WHERE BusinessId=$id)"+
            " AND NOT EXISTS(SELECT 1 FROM StockBalances WHERE BusinessId=$id)"+
            " AND NOT EXISTS(SELECT 1 FROM CashRegisterSessions WHERE BusinessId=$id);";
        for(int i=0;i<ModuleFields.Length;i++)
            cmd.Parameters.AddWithValue("$m"+i,flags.HasFlag(ModuleFields[i].Flag)?1:0);
        cmd.Parameters.AddWithValue("$id",businessId);
        cmd.Parameters.AddWithValue("$revision",expectedRevision);
        if(cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("Shop changed or is not eligible for staged editing.");
        cmd.Parameters.Clear();
        cmd.CommandText="""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($id,$developer,'StageModules','Business',$now,$summary);
            """;
        cmd.Parameters.AddWithValue("$id",businessId);
        cmd.Parameters.AddWithValue("$developer",developer.Value);
        cmd.Parameters.AddWithValue("$now",DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$summary",$"Revision {expectedRevision} -> {expectedRevision+1}; owner #{owner}; modules {flags}");
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
}
