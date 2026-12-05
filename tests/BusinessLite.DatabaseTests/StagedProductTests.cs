using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

internal static class StagedProductTests
{
    internal static void Run(string folder)
    {
        string path=Path.Combine(folder,"catalogue.db");
        const string dev="Synthetic-Developer-123",pw="Synthetic-Owner-456";
        DeveloperSetup.Commission(path,"developer","Developer",dev);
        long a=DeveloperSetup.StageBusiness(path,"developer",dev,"Snacks","Counter",ShopProfile.BillingOnly,"owner","Owner",pw);
        long b=DeveloperSetup.StageBusiness(path,"developer",dev,"Retail","Kirana",ShopProfile.FullRetail,"owner","",pw,true);
        long c=DeveloperSetup.StageBusiness(path,"developer",dev,"Other","Retail",ShopProfile.FullRetail,"other","Other",pw);
        using var session=OwnerAccess.SignIn(path,"owner",pw);
        var x=session.ListBusinesses().Single(s=>s.BusinessId==a);
        var y=session.ListBusinesses().Single(s=>s.BusinessId==b);
        Check(OwnerPreviewSession.StandardUnits.Any(u=>u.Code=="PCS") && OwnerPreviewSession.StandardUnits.Any(u=>u.Code=="KG" && u.TicksPerUnit==1000),"Standard unit definitions");
        long samosa=session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new(" Samosa ","PCS",1000,false,"S-1"));
        long tea=session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new("Tea","CUP",null));
        long rice=session.CreateStagedProduct(b,y.LocationId,y.SettingsRevision,new("Rice","KG",6000,true,"S-1"));
        Check(session.SearchStagedProducts(a,x.LocationId).Count==2 && session.SearchStagedProducts(b,y.LocationId).Single().Id==rice,"Catalogue business isolation");
        Check(session.SearchStagedProducts(a,x.LocationId," s-1 ").Single().Id==samosa,"Scoped exact SKU");
        Check(session.SearchStagedProducts(a,x.LocationId,"sa").Single().Name=="Samosa","Normalized prefix search");
        Check(session.SearchStagedProducts(a,x.LocationId,"%").Count==0,"Literal wildcard search");
        Check(session.SearchStagedProducts(a,x.LocationId,"Tea").Single().SellingPricePaise is null,"Blank selling price remains NULL");
        Check(session.SearchStagedProducts(b,y.LocationId).Single().TrackStock,"Inventory enabled permits tracking");
        Reject<ArgumentException>(()=>session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new("Bad","KG",6000,true)),"Inventory OFF rejects tracking");
        Reject<ArgumentException>(()=>session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new("Bad","XYZ",100)),"Unknown base unit rejected");
        Reject<ArgumentException>(()=>session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new(" ","PCS",100)),"Missing name rejected");
        Reject<ArgumentOutOfRangeException>(()=>session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new("Bad","PCS",0)),"Zero price rejected");
        Reject<SqliteException>(()=>session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new("Duplicate","BOX",100,false,"s-1")),"Duplicate scoped SKU rollback");
        using var db=LocalDatabase.Open(path);
        Check(Scalar("SELECT COUNT(*) FROM Products;")==3 && Scalar("SELECT COUNT(*) FROM BusinessProducts;")==3 &&
            Scalar("SELECT COUNT(*) FROM ProductUnits WHERE IsBase=1 AND Numerator=1 AND Denominator=1;")==3,"Atomic identity listing and base unit");
        Check(Scalar("SELECT COUNT(*) FROM Units WHERE Code='BOX';")==0,"Duplicate rollback leaves no extra unit");
        Check(session.UpdateStagedPrice(a,x.LocationId,x.SettingsRevision,tea,0,1500)==1,"Price edit increments revision");
        Check(session.SearchStagedProducts(a,x.LocationId,"Tea").Single().SellingPricePaise==1500,"Price edit persisted");
        Reject<InvalidOperationException>(()=>session.UpdateStagedPrice(a,x.LocationId,x.SettingsRevision,tea,0,2000),"Stale price edit denied");
        Reject<InvalidOperationException>(()=>session.UpdateStagedPrice(a,x.LocationId,x.SettingsRevision,rice,0,2000),"Cross-business price edit denied");
        Check(session.SearchStagedProducts(b,y.LocationId).Single().SellingPricePaise==6000,"Other business price unchanged");
        Execute($"UPDATE Businesses SET SettingsRevision=SettingsRevision+1 WHERE Id={a};");
        Reject<InvalidOperationException>(()=>session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision,new("Stale","PCS",100)),"Stale settings revision denied");
        using(var other=OwnerAccess.SignIn(path,"other",pw))
        {
            var z=other.ListBusinesses().Single();
            Check(z.BusinessId==c && other.SearchStagedProducts(c,z.LocationId).Count==0,"Unrelated catalogue empty");
            Reject<UnauthorizedAccessException>(()=>other.SearchStagedProducts(a,x.LocationId),"Unrelated owner scope denied");
        }
        Execute($"UPDATE Businesses SET SetupComplete=1 WHERE Id={b};");
        Reject<InvalidOperationException>(()=>session.CreateStagedProduct(b,y.LocationId,y.SettingsRevision,new("Live","PCS",100)),"Completed business staging denied");
        Execute("UPDATE InstallationSettings SET SetupComplete=1;");
        Reject<InvalidOperationException>(()=>session.SearchStagedProducts(a,x.LocationId),"Completed installation staging denied");
        Execute("UPDATE InstallationSettings SET SetupComplete=0;");
        Execute($"UPDATE BusinessUsers SET Active=0 WHERE BusinessId={a};");
        Reject<UnauthorizedAccessException>(()=>session.CreateStagedProduct(a,x.LocationId,x.SettingsRevision+1,new("Revoked","PCS",100)),"Revoked owner cannot stage product");
        Check(Scalar("SELECT COUNT(*) FROM Documents;")==0 && Scalar("SELECT COUNT(*) FROM Payments;")==0 &&
            Scalar("SELECT COUNT(*) FROM StockBalances;")==0 && Scalar("SELECT COUNT(*) FROM StockMovements;")==0,"Catalogue never posts financial or stock records");
        Check(Scalar("SELECT COUNT(*) FROM AuditEvents WHERE Action IN ('StageProduct','StageProductPrice');")==4,"Catalogue audit atomic");
        using var check=db.CreateCommand();check.CommandText="PRAGMA foreign_key_check;";
        Check(check.ExecuteScalar() is null,"Catalogue foreign keys");
        void Execute(string sql) { using var cmd=db.CreateCommand();cmd.CommandText=sql;cmd.ExecuteNonQuery(); }
        long Scalar(string sql) { using var cmd=db.CreateCommand();cmd.CommandText=sql;return Convert.ToInt64(cmd.ExecuteScalar()); }
    }
    private static void Check(bool ok,string name)
    {
        if(!ok) throw new Exception("FAIL "+name);
        Console.WriteLine("PASS "+name);
    }
    private static void Reject<T>(Action action,string name) where T:Exception
    {
        try { action(); }
        catch(T) { Check(true,name);return; }
        throw new Exception("Expected rejection: "+name);
    }
}
