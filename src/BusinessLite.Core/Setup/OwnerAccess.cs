using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

// Display snapshot only: it is not a session, permission token or posting authority.
public sealed record OwnerBusinessPreview(
    string InstallationId, long OwnerId, long SecurityRevision, string OwnerName,
    long BusinessId, string BusinessName, string BusinessType, string Currency,
    long LocationId, string LocationName, long SettingsRevision, ShopModules Modules,
    bool InstallationSetupComplete, bool BusinessSetupComplete)
{
    public override string ToString() => $"{BusinessName} (#{BusinessId}) — {LocationName}";
}

public static class OwnerAccess
{
    // Development-only setup preview. A real operational session must separately
    // enforce licence, completed setup and current permission on every operation.
    public static IReadOnlyList<OwnerBusinessPreview> ListBusinesses(
        string path,string username,string password)
        => Read(path,username,password,null,null);

    // Reauthenticate and re-read the exact selected scope rather than trusting UI values.
    public static OwnerBusinessPreview SelectBusiness(
        string path,string username,string password,long businessId,long locationId)
    {
        if(businessId<=0 || locationId<=0) throw new ArgumentOutOfRangeException(nameof(businessId));
        return Read(path,username,password,businessId,locationId).Single();
    }

    private static IReadOnlyList<OwnerBusinessPreview> Read(
        string path,string username,string password,long? businessId,long? locationId)
    {
        using var db=LocalDatabase.Open(path);
        using var tx=db.BeginTransaction(deferred:false);
        long? owner=DeveloperSetup.Authenticate(db,tx,DeveloperSetup.UsernameKey(username),password,"Normal");
        if(!owner.HasValue)
        {
            tx.Commit(); // Persist existing failed-attempt throttling.
            throw new UnauthorizedAccessException("Owner access denied.");
        }

        var result=ReadScopes(db,tx,owner.Value,businessId,locationId,null,null);
        tx.Commit();
        if(result.Count==0) throw new UnauthorizedAccessException("Owner access denied.");
        return result;
    }

    public static OwnerPreviewSession SignIn(string path,string username,string password)
    {
        path=Path.GetFullPath(path);
        var rows=Read(path,username,password,null,null);
        return new OwnerPreviewSession(path,rows[0]);
    }

    internal static IReadOnlyList<OwnerBusinessPreview> ReadScopes(
        SqliteConnection db,SqliteTransaction tx,long owner,long? businessId,long? locationId,
        string? installationId,long? securityRevision)
    {
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="""
            SELECT i.InstallationId,u.Id,u.SecurityRevision,u.DisplayName,
                b.Id,b.Name,b.BusinessType,b.Currency,l.Id,l.Name,b.SettingsRevision,
                i.SetupComplete,b.SetupComplete,
                b.PurchaseEnabled,b.InventoryEnabled,b.SupplierEnabled,b.SupplierPayablesEnabled,
                b.CustomerEnabled,b.CustomerCreditEnabled,b.SalesReturnEnabled,b.PurchaseReturnEnabled,
                b.CashRegisterEnabled,b.DiscountEnabled,b.SalesReportsEnabled
            FROM BusinessUsers m
            JOIN Users u ON u.Id=m.UserId
            JOIN Businesses b ON b.Id=m.BusinessId
            JOIN Locations l ON l.BusinessId=b.Id
            JOIN InstallationSettings i ON i.Id=1
            WHERE m.UserId=$owner AND u.AccountType='Normal' AND u.Active=1
              AND m.Role='Owner' AND m.Active=1 AND b.Active=1 AND l.Active=1
              AND (l.IsDefault=1 OR b.MultiBranchEnabled=1)
              AND (m.AllLocations=1 OR EXISTS (
                    SELECT 1 FROM UserLocations ul
                    WHERE ul.UserId=m.UserId AND ul.BusinessId=m.BusinessId AND ul.LocationId=l.Id))
              AND ($installation IS NULL OR i.InstallationId=$installation)
              AND ($revision IS NULL OR u.SecurityRevision=$revision)
              AND ($business IS NULL OR b.Id=$business)
              AND ($location IS NULL OR l.Id=$location)
            ORDER BY b.Name,b.Id,l.IsDefault DESC,l.Name,l.Id;
            """;
        cmd.Parameters.AddWithValue("$owner",owner);
        cmd.Parameters.AddWithValue("$installation",(object?)installationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$revision",(object?)securityRevision ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$business",(object?)businessId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$location",(object?)locationId ?? DBNull.Value);
        ShopModules[] flags=[ShopModules.Purchase,ShopModules.Inventory,ShopModules.Supplier,
            ShopModules.SupplierPayables,ShopModules.Customer,ShopModules.CustomerCredit,
            ShopModules.SalesReturn,ShopModules.PurchaseReturn,ShopModules.CashRegister,
            ShopModules.Discount,ShopModules.SalesReports];
        var result=new List<OwnerBusinessPreview>();
        using(var row=cmd.ExecuteReader())
        {
            while(row.Read())
            {
                ShopModules modules=ShopModules.None;
                for(int j=0;j<flags.Length;j++) if(row.GetInt64(13+j)==1) modules|=flags[j];
                result.Add(new OwnerBusinessPreview(row.GetString(0),row.GetInt64(1),
                    row.GetInt64(2),row.GetString(3),row.GetInt64(4),row.GetString(5),
                    row.GetString(6),row.GetString(7),row.GetInt64(8),row.GetString(9),
                    row.GetInt64(10),modules,row.GetInt64(11)==1,row.GetInt64(12)==1));
            }
        }
        return result.AsReadOnly();
    }
}
