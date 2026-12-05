using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

internal static class SetupTests
{
    internal static void Run(string folder)
    {
        string path = Path.Combine(folder, "setup.db");
        const string developerPassword = "Synthetic-Dev-Only-123";
        const string ownerPassword = "Synthetic-Owner-Only-456";
        DeveloperSetup.Commission(path,"developer","Test Developer",developerPassword);
        Check(DeveloperSetup.VerifyDeveloper(path,"DEVELOPER",developerPassword),"Developer valid login");
        Check(!DeveloperSetup.VerifyDeveloper(path,"developer","wrong"),"Wrong password");
        Check(!DeveloperSetup.VerifyDeveloper(path,"unknown",developerPassword),"Unknown developer");
        Check(DeveloperSetup.VerifyDeveloper(path,"developer",developerPassword),"Valid login resets attempts");
        using var db = LocalDatabase.Open(path);
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Users WHERE AccountType='Developer'"))==1,"One developer");
        Check(!Convert.ToString(Scalar("SELECT PasswordHash FROM Users"))!.Contains(developerPassword),"Password not plaintext");
        try { DeveloperSetup.Commission(path,"other","Other",developerPassword); throw new Exception("Overwrite accepted"); }
        catch(IOException) { Check(true,"Commission refuses existing database"); }
        long first = DeveloperSetup.StageBusiness(path,"developer",developerPassword,"Snacks","Counter",ShopProfile.BillingOnly,"owner1","Owner One",ownerPassword);
        long second = DeveloperSetup.StageBusiness(path,"developer",developerPassword,"Retail","Kirana",ShopProfile.FullRetail,"owner2","Owner Two",ownerPassword);
        Check(first != second,"Independent businesses");
        Check(Convert.ToInt64(Scalar($"SELECT InventoryEnabled FROM Businesses WHERE Id={first}"))==0,"Billing only inventory off");
        Check(Convert.ToInt64(Scalar($"SELECT PurchaseEnabled+InventoryEnabled+CustomerCreditEnabled+CashRegisterEnabled FROM Businesses WHERE Id={second}"))==4,"Full retail defaults");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Locations WHERE IsDefault=1"))==2,"Default location per business");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM BusinessUsers WHERE Role='Owner'"))==2,"Owner memberships");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM ReceiptProfiles"))==2,"Receipt profiles");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM NumberSequences WHERE NextNumber=1"))==2,"Fresh sequences");
        Check(Convert.ToInt64(Scalar("SELECT SUM(SetupComplete) FROM Businesses"))==0 &&
              Convert.ToInt64(Scalar("SELECT SetupComplete FROM InstallationSettings"))==0,"Not ready without licence/setup completion");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Documents"))==0,"No fake sales");
        Check(!DeveloperSetup.VerifyDeveloper(path,"owner1",ownerPassword),"Owner cannot use Developer login");
        try { DeveloperSetup.StageBusiness(path,"owner1",ownerPassword,"Unauthorized","Counter",ShopProfile.BillingOnly,"x","X",ownerPassword); throw new Exception("Unauthorized setup"); }
        catch(UnauthorizedAccessException) { Check(true,"Owner cannot stage business"); }
        try { DeveloperSetup.StageBusiness(path,"developer",developerPassword,"Duplicate","Counter",ShopProfile.BillingOnly,"owner1","Duplicate",ownerPassword); throw new Exception("Duplicate accepted"); }
        catch(SqliteException ex) when(ex.SqliteErrorCode==19) { Check(true,"Duplicate owner rejected"); }
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Businesses"))==2 &&
              Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Users"))==3,"Failed setup no extra records");
        for(int i=0;i<5;i++) Check(!DeveloperSetup.VerifyDeveloper(path,"developer","wrong"),"Failed attempt "+(i+1));
        Check(!DeveloperSetup.VerifyDeveloper(path,"developer",developerPassword),"Temporary lockout persists");
        Check(Convert.ToInt64(Scalar("SELECT FailedAttempts FROM Users WHERE AccountType='Developer'"))==5,"Lockout persisted in DB");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM AuditEvents WHERE Action='StageBusiness'"))==2,"Setup audit");
        Check(Scalar("PRAGMA foreign_key_check;") is null,"Setup foreign keys");

        object? Scalar(string sql) { using var cmd=db.CreateCommand(); cmd.CommandText=sql; return cmd.ExecuteScalar(); }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL "+name);
        Console.WriteLine("PASS "+name);
    }
}
