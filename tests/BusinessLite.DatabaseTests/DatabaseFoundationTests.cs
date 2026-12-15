using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

[TestClass]
public sealed class DatabaseFoundationTests
{
    [TestMethod]
    public void FoundationAndTransactionSchema()
    {
        var folder = Path.Combine(Path.GetTempPath(), "BusinessLite-DatabaseTest-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Initialize(Path.Combine(folder, "logs"));
            try
            {
                BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                    BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave,
                    new InvalidOperationException("SENSITIVE_TEST_VALUE"));
                string logPath = Path.Combine(folder, "logs", "application.log");
                string log = File.ReadAllText(logPath);
                Check(log.Contains("ProductSave | InvalidOperation") && !log.Contains("SENSITIVE_TEST_VALUE"), "Diagnostic log excludes exception messages");
                File.WriteAllText(logPath, new string('x', 1024 * 1024));
                BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(BusinessLite.Core.Diagnostics.DiagnosticOperation.ApplicationStart);
                Check(File.Exists(Path.Combine(folder, "logs", "application.previous.log")) &&
                    new FileInfo(logPath).Length < 1024, "Diagnostic log rotation");
                string unavailable = Path.Combine(folder, "logs-as-file");
                File.WriteAllText(unavailable, "blocked");
                BusinessLite.Core.Diagnostics.LocalDiagnostics.Initialize(unavailable);
                BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSearch);
                Check(File.ReadAllText(unavailable) == "blocked", "Logging failure is non-blocking");
            }
            finally { BusinessLite.Core.Diagnostics.LocalDiagnostics.Stop(); }
            foreach (var page in Enum.GetValues<BusinessLite.Core.Presentation.SetupPage>())
                Check(!string.IsNullOrWhiteSpace(BusinessLite.Core.Presentation.SetupNavigation.Title(page)), "Shared page title " + page);
            Check(BusinessLite.Core.Presentation.SetupNavigation.IsProductPage(BusinessLite.Core.Presentation.SetupPage.ProductPrice) &&
                !BusinessLite.Core.Presentation.SetupNavigation.IsProductPage(BusinessLite.Core.Presentation.SetupPage.Licence),
                "Shared product navigation classification");
            Check(BusinessLite.Core.Presentation.SetupNavigation.Breadcrumb(BusinessLite.Core.Presentation.SetupPage.BusinessSetup, true, false)
                == "SETTINGS  /  NEW BUSINESS", "Shared developer breadcrumb");
            Check(BusinessLite.Core.Presentation.SetupNavigation.WorkspaceLabel(false, true) == "OWNER WORKSPACE",
                "Shared owner workspace label");
            Check(BusinessLite.Core.Presentation.SetupNavigation.WorkspaceKind(false, false, false)
                == BusinessLite.Core.Presentation.SetupWorkspaceKind.SignedOut, "Signed-out navigation");
            Check(BusinessLite.Core.Presentation.SetupNavigation.WorkspaceKind(true, false, false)
                == BusinessLite.Core.Presentation.SetupWorkspaceKind.Developer, "Developer navigation");
            Check(BusinessLite.Core.Presentation.SetupNavigation.WorkspaceKind(false, true, false)
                == BusinessLite.Core.Presentation.SetupWorkspaceKind.OwnerSelection, "Unselected owner navigation");
            Check(BusinessLite.Core.Presentation.SetupNavigation.WorkspaceKind(false, true, true)
                == BusinessLite.Core.Presentation.SetupWorkspaceKind.OwnerBusiness, "Selected owner navigation");
            var path = Path.Combine(folder, "test.db");
            Reject<SqliteException>("Missing file does not initialize", () => { using var db = LocalDatabase.Open(path); });
            Check(!File.Exists(path), "Missing DB not created");
            LocalDatabase.Create(path);
            using var connection = LocalDatabase.Open(path);
            Check(Convert.ToInt64(Scalar("PRAGMA user_version;")) == LocalDatabase.SchemaVersion, "Schema version");
            Check(Convert.ToInt64(Scalar("PRAGMA foreign_keys;")) == 1, "Foreign keys enabled");
            Check(Convert.ToInt64(Scalar("PRAGMA synchronous;")) == 2, "FULL durability");
            Check((string?)Scalar("PRAGMA journal_mode;") == "wal", "WAL");
            Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%';")) == 27, "27 application tables");
            Check(Convert.ToInt64(Scalar("SELECT SetupComplete FROM InstallationSettings;")) == 0, "Setup not complete");
            var identity = Scalar("SELECT InstallationId FROM InstallationSettings;");
            Reject<IOException>("No overwrite", () => LocalDatabase.Create(path));
            Check(Equals(identity, Scalar("SELECT InstallationId FROM InstallationSettings;")), "Identity unchanged");

            Run("""
                INSERT INTO Businesses(Id,Name,BusinessType,Currency,TimeZoneId)
                VALUES(1,'Snacks','Counter','INR','India Standard Time'),
                      (2,'Retail','Kirana','INR','India Standard Time');
                INSERT INTO Locations(Id,BusinessId,Code,Name,IsDefault) VALUES
                    (1,1,'MAIN','Main',1),(2,2,'MAIN','Main',1);
                INSERT INTO Users(Id,UsernameKey,DisplayName,PasswordHash,AccountType)
                VALUES(1,'OWNER','Synthetic owner','TEST_ONLY_NOT_A_REAL_PASSWORD_HASH','Normal');
                INSERT INTO BusinessUsers(BusinessId,UserId,Role) VALUES(1,1,'Owner'),(2,1,'Owner');
                INSERT INTO UserLocations VALUES(1,1,1);
                INSERT INTO Units(Id,Code,Name,Dimension,TicksPerUnit) VALUES(1,'PCS','Piece','Count',1),(2,'BOX','Box','Package',1);
                INSERT INTO Categories(Id,BusinessId,Name,NameKey) VALUES(1,1,'Food','FOOD'),(2,2,'Food','FOOD');
                INSERT INTO Products(Id,Name,BaseUnitId) VALUES(1,'Tea',1),(2,'Biscuit',1);
                INSERT INTO BusinessProducts(Id,BusinessId,ProductId,CategoryId,DisplayName,SearchKey,SkuKey,SellingPricePaise)
                VALUES(1,1,1,1,'Tea','TEA','T',1000),
                      (2,2,1,2,'Tea','TEA','T',1500),
                      (3,1,2,1,'Biscuit','BISCUIT','B',NULL);
                INSERT INTO ProductUnits(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
                VALUES(1,1,1,1,1,1,1),(2,2,2,1,1,1,1),(3,1,3,1,1,1,1),(4,1,1,2,10,1,0);
                INSERT INTO ProductCodes(Id,BusinessId,BusinessProductId,ProductUnitId,CodeKey)
                VALUES(1,1,1,1,'CODE'),(2,2,2,2,'CODE');
                """);
            using (var transaction = connection.BeginTransaction())
            {
                string zone = BusinessDate.ReadTimeZone(connection, transaction, 1);
                Check(zone == "India Standard Time", "Business timezone read from stored settings");
                Check(BusinessDate.FromUtc(new DateTime(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc), zone)
                    == new DateOnly(2026, 12, 11), "Business date uses local midnight");
                Reject<InvalidOperationException>("Unknown business timezone denied",
                    () => BusinessDate.ReadTimeZone(connection, transaction, 999));
                transaction.Commit();
            }
            Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM BusinessProducts WHERE ProductId=1;")) == 2, "Shared identity independent listings");
            Check(Convert.ToInt64(Scalar("SELECT SellingPricePaise FROM BusinessProducts WHERE Id=1;")) == 1000 &&
                  Convert.ToInt64(Scalar("SELECT SellingPricePaise FROM BusinessProducts WHERE Id=2;")) == 1500, "Independent business price");
            Check(Scalar("SELECT SellingPricePaise FROM BusinessProducts WHERE Id=3;") is DBNull, "Optional price is NULL");

            Constraint("Cross-business location grant", "INSERT INTO UserLocations VALUES(1,1,2);");
            Constraint("Cross-business category parent", "INSERT INTO Categories(Id,BusinessId,Name,NameKey,ParentId) VALUES(3,1,'X','X',2);");
            Constraint("Cross-business listing category", "UPDATE BusinessProducts SET CategoryId=2 WHERE Id=1;");
            Constraint("Cross-business unit listing", "INSERT INTO ProductUnits(BusinessId,BusinessProductId,UnitId,Numerator,Denominator) VALUES(2,1,2,10,1);");
            Constraint("Wrong listing code unit", "INSERT INTO ProductCodes(BusinessId,BusinessProductId,ProductUnitId,CodeKey) VALUES(1,1,3,'OTHER');");
            Constraint("Cross-business code unit", "INSERT INTO ProductCodes(BusinessId,BusinessProductId,ProductUnitId,CodeKey) VALUES(1,1,2,'OTHER');");
            Constraint("Duplicate scoped barcode", "INSERT INTO ProductCodes(BusinessId,BusinessProductId,CodeKey) VALUES(1,3,'CODE');");
            Constraint("Second default location", "INSERT INTO Locations(BusinessId,Code,Name,IsDefault) VALUES(1,'OTHER','Other',1);");
            Constraint("Zero price", "UPDATE BusinessProducts SET SellingPricePaise=0 WHERE Id=1;");
            Constraint("Fractional money rejected", "UPDATE BusinessProducts SET SellingPricePaise=1.25 WHERE Id=1;");
            Constraint("Zero denominator", "UPDATE ProductUnits SET Denominator=0 WHERE Id=4;");
            Constraint("Invalid base conversion", "UPDATE ProductUnits SET Numerator=2 WHERE Id=1;");
            Constraint("Second base unit", "UPDATE ProductUnits SET Numerator=1,IsBase=1 WHERE Id=4;");
            Constraint("Credit without customer", "UPDATE Businesses SET CustomerCreditEnabled=1 WHERE Id=1;");
            Constraint("Transfer without inventory/branches", "UPDATE Businesses SET StockTransferEnabled=1 WHERE Id=1;");
            Constraint("History FK restrict", "DELETE FROM Products WHERE Id=1;");
            using (var transaction = connection.BeginTransaction())
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE BusinessProducts SET SellingPricePaise=2000 WHERE Id=1;";
                command.ExecuteNonQuery();
                transaction.Rollback();
            }
            Check(Convert.ToInt64(Scalar("SELECT SellingPricePaise FROM BusinessProducts WHERE Id=1;")) == 1000, "Rollback");
            Check((string?)Scalar("PRAGMA integrity_check;") == "ok", "Integrity");
            Check(Scalar("PRAGMA foreign_key_check;") is null, "Foreign key check");

            using (var second = LocalDatabase.Open(path))
            {
                using var command = second.CreateCommand();
                command.CommandText = "PRAGMA foreign_keys;";
                Check(Convert.ToInt64(command.ExecuteScalar()) == 1, "Foreign keys on second connection");
            }
            Run("PRAGMA user_version=999;");
            Reject<InvalidOperationException>("Unknown newer schema rejected", () => { using var db = LocalDatabase.Open(path); });
            Run("PRAGMA user_version=8;");
            Reject<InvalidOperationException>("Legacy schema rejected without upgrade", () => { using var db = LocalDatabase.Open(path); });
            Check(Convert.ToInt64(Scalar("PRAGMA user_version;")) == 8, "Rejected legacy database left unchanged");
            Run($"PRAGMA user_version={LocalDatabase.SchemaVersion};");
            var foreign = Path.Combine(folder, "foreign.db");
            using (var db = new SqliteConnection($"Data Source={foreign};Pooling=False"))
            { db.Open(); }
            Reject<InvalidOperationException>("Unrecognized database rejected", () => { using var db = LocalDatabase.Open(foreign); });

            // Synthetic direct SQL fixtures verify DDL only, not production posting services.
            Run("""
                INSERT INTO Parties(Id,BusinessId,Name,Role) VALUES(1,1,'Customer A','Customer'),(2,2,'Customer B','Customer');
                INSERT INTO ReceiptProfiles(Id,BusinessId,Version,MerchantName,Layout) VALUES(1,1,1,'Snacks','Thermal80'),(2,2,1,'Retail','Thermal80');
                INSERT INTO Documents(Id,BusinessId,LocationId,Type,State,Series,Currency,BusinessDate,CreatedUtc,ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId)
                VALUES(1,1,1,'Sale','Draft','S','INR','2026-12-05','2026-12-05T00:00:00Z',1,1000,0,1000,1),
                      (2,2,2,'Sale','Draft','S','INR','2026-12-05','2026-12-05T00:00:00Z',1,1500,0,1500,2);
                INSERT INTO DocumentLines(Id,BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,ProductNameSnapshot,UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,RatePaise,GrossPaise,DiscountPaise,NetPaise,StockApplicable)
                VALUES(1,1,1,1,1,1,'Tea','PCS',1,1,1,1,1000,1000,0,1000,0),
                      (2,2,2,1,2,2,'Tea','PCS',1,1,1,1,1500,1500,0,1500,0);
                INSERT INTO NumberSequences VALUES(1,'Sale','S',2),(2,'Sale','S',2);
                UPDATE Documents SET State='Posted',Number=1,PostedUtc='2026-12-05T00:00:00Z',RequestKey='sale-1',RequestHash=printf('%064d',1);
                INSERT INTO Payments(Id,BusinessId,LocationId,Direction,Method,Purpose,AmountPaise,Currency,CreatedUtc,ActorUserId,RequestKey,RequestHash,TenderPaise,ChangePaise)
                VALUES(1,1,1,'IN','Cash','Sale',1000,'INR','2026-12-05T00:00:00Z',1,'pay-1',printf('%064d',1),2000,1000),
                      (2,2,2,'IN','UPI','Sale',1500,'INR','2026-12-05T00:00:00Z',1,'pay-1',printf('%064d',2),NULL,NULL);
                INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise) VALUES(1,1,1,'INR',1000),(2,2,2,'INR',1500);
                INSERT INTO CashRegisterSessions(Id,BusinessId,LocationId,RegisterCode,State,OpenedUtc,OpenedBy,OpeningPaise)
                VALUES(1,1,1,'MAIN','Open','2026-12-05T00:00:00Z',1,0),(2,2,2,'MAIN','Open','2026-12-05T00:00:00Z',1,0);
                INSERT INTO CashRegisterMovements(BusinessId,LocationId,SessionId,PaymentId,DeltaPaise,Kind,CreatedUtc,ActorUserId,RequestKey)
                VALUES(1,1,1,1,1000,'Payment','2026-12-05T00:00:00Z',1,'drawer-1');
                INSERT INTO StockBalances(BusinessId,LocationId,BusinessProductId,Epoch,BaseTicks,ValuePaise) VALUES(2,2,2,1,100,NULL);
                """);
            Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Documents WHERE Number=1 AND State='Posted';")) == 2, "Independent invoice numbers");
            Check(Convert.ToInt64(Scalar("SELECT SUM(AppliedPaise) FROM PaymentAllocations WHERE BusinessId=1;")) == 1000, "Payment fixture");
            Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM StockMovements;")) == 0, "Billing-only fixture has no movements");
            Constraint("Cross-business document link", "INSERT INTO DocumentLinks(BusinessId,FromDocumentId,ToDocumentId,Kind) VALUES(1,1,2,'Exchange');");
            Constraint("Cross-business line link", "INSERT INTO DocumentLineLinks(BusinessId,FromLineId,ToLineId,Kind,AppliedBaseTicks) VALUES(1,1,2,'ReturnAgainstInvoice',1);");
            Constraint("Cross-business payment allocation", "INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise) VALUES(1,1,2,'INR',1);");
            Constraint("Wrong currency allocation", "INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise) VALUES(1,1,1,'USD',1);");
            Constraint("Negative stock", "UPDATE StockBalances SET BaseTicks=-1;");
            Constraint("Cross-business stock balance", "INSERT INTO StockBalances(BusinessId,LocationId,BusinessProductId,Epoch,BaseTicks) VALUES(1,1,2,1,5);");
            Constraint("Posted document cannot edit", "UPDATE Documents SET TotalPaise=900,DiscountPaise=100 WHERE Id=1;");
            Constraint("Posted line cannot edit", "UPDATE DocumentLines SET NetPaise=900,DiscountPaise=100 WHERE Id=1;");
            Constraint("Posted line cannot delete", "DELETE FROM DocumentLines WHERE Id=1;");

            // Multiple active packaging sizes and immutable conversion versions.
            Run("""
                INSERT INTO ProductUnits(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator)
                VALUES(5,1,1,2,24,1);
                """);
            Constraint("Duplicate active factor", "INSERT INTO ProductUnits(BusinessId,BusinessProductId,UnitId,Numerator,Denominator) VALUES(1,1,2,24,1);");
            Constraint("Conversion identity immutable", "UPDATE ProductUnits SET Numerator=25 WHERE Id=4;");
            Constraint("Base unit cannot retire", "UPDATE ProductUnits SET Active=0 WHERE Id=1;");
            Constraint("Base identity cannot change", "UPDATE Products SET BaseUnitId=2 WHERE Id=1;");
            Constraint("Referenced precision cannot change", "UPDATE Units SET TicksPerUnit=1000 WHERE Id=1;");
            Constraint("Unit identity cannot delete", "DELETE FROM ProductUnits WHERE Id=4;");
            Run("UPDATE ProductUnits SET Active=0 WHERE Id=4;");
            Run("INSERT INTO ProductUnits(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator) VALUES(6,1,1,2,10,1);");
            Constraint("Retired version cannot reactivate", "UPDATE ProductUnits SET Active=1 WHERE Id=4;");
            Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM ProductUnits WHERE BusinessProductId=1 AND UnitId=2;")) == 3 &&
                Convert.ToInt64(Scalar("SELECT COUNT(*) FROM ProductUnits WHERE BusinessProductId=1 AND UnitId=2 AND Active=1;")) == 2,
                "Retired factor retained; replacement receives a new identity");
            Constraint("Used receipt immutable", "UPDATE ReceiptProfiles SET MerchantName='Wrong' WHERE Id=1;");
            Constraint("Payment immutable", "UPDATE Payments SET AmountPaise=2000 WHERE Id=1;");
            Constraint("Allocation immutable", "DELETE FROM PaymentAllocations WHERE Id=1;");
            Constraint("UPI cannot enter drawer", "INSERT INTO CashRegisterMovements(BusinessId,LocationId,SessionId,PaymentId,DeltaPaise,Kind,CreatedUtc,ActorUserId,RequestKey) VALUES(2,2,2,2,1500,'Payment','2026-12-05T00:00:00Z',1,'upi-drawer');");
            Constraint("Duplicate open drawer", "INSERT INTO CashRegisterSessions(BusinessId,LocationId,RegisterCode,State,OpenedUtc,OpenedBy,OpeningPaise) VALUES(1,1,'MAIN','Open','2026-12-05T00:00:00Z',1,0);");
            Constraint("Duplicate payment drawer movement", "INSERT INTO CashRegisterMovements(BusinessId,LocationId,SessionId,PaymentId,DeltaPaise,Kind,CreatedUtc,ActorUserId,RequestKey) VALUES(1,1,1,1,1000,'Payment','2026-12-05T00:00:00Z',1,'drawer-2');");
            Check((string?)Scalar("PRAGMA integrity_check;") == "ok", "Transaction schema integrity");
            Check(Scalar("PRAGMA foreign_key_check;") is null, "Transaction schema foreign keys");

            // Upgrade experiment on a disposable snapshot only. Never mutate the live v9 fixture.
            RoundOffMigrationProbe.Run(connection, Path.Combine(folder, "roundoff-v10-candidate.db"));

            object? Scalar(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                return command.ExecuteScalar();
            }
            void Run(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
            void Constraint(string name, string sql)
            {
                try { Run(sql); }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { Console.WriteLine("PASS " + name); return; }
                throw new Exception("Constraint failed: " + name);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [TestMethod]
    public void SetupValidation() => SetupValidationTests.Run();

    [TestMethod]
    public void DeveloperSetupAndModuleSafety() => WithTemporaryFolder(SetupTests.Run);

    [TestMethod]
    public void OwnerAuthorizationAndIsolation() => WithTemporaryFolder(OwnerAccessTests.Run);

    [TestMethod]
    public void ProductCatalogueAndBarcodeSafety() => WithTemporaryFolder(StagedProductTests.Run);

    [TestMethod]
    public async Task ProductPresentationWorkflow()
    {
        string folder = CreateTemporaryFolder();
        try
        {
            await ProductWorkflowTests.RunAsync(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string CreateTemporaryFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-DatabaseTest-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void WithTemporaryFolder(Action<string> test)
    {
        string folder = CreateTemporaryFolder();
        try
        {
            test(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Check(bool condition, string name)
    {
        Assert.IsTrue(condition, name);
        Console.WriteLine("PASS " + name);
    }

    private static void Reject<T>(string name, Action action) where T : Exception
    {
        try { action(); }
        catch (T) { Console.WriteLine("PASS " + name); return; }
        Assert.Fail("Expected rejection: " + name);
    }
}
