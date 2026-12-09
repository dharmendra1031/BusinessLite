using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

internal static class UnitSchemaUpgradeTests
{
    internal static void Run(string folder)
    {
        string sourcePath = Path.Combine(folder, "legacy-v3.db");
        string copyPath = Path.Combine(folder, "upgraded-v4.db");
        using (var source = new SqliteConnection($"Data Source={sourcePath};Foreign Keys=True;Pooling=False"))
        {
            source.Open();
            Execute(source, "PRAGMA journal_mode=WAL;");
            foreach (string name in new[] { "BusinessLite.SchemaV1.sql", "BusinessLite.SchemaV2.sql" })
            {
                using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream(name)
                    ?? throw new InvalidOperationException("Missing legacy schema.");
                using var reader = new StreamReader(resource);
                Execute(source, reader.ReadToEnd());
            }
            Execute(source, """
                PRAGMA application_id=1112295764;
                PRAGMA user_version=3;
                INSERT INTO InstallationSettings(Id,InstallationId,CreatedUtc)
                VALUES(1,'00000000-0000-4000-8000-000000000001','2026-12-05T00:00:00Z');
                INSERT INTO Businesses(Id,Name,BusinessType,Currency,TimeZoneId)
                VALUES(1,'Retail','Kirana','INR','India Standard Time');
                INSERT INTO Locations(Id,BusinessId,Code,Name,IsDefault) VALUES(1,1,'MAIN','Main',1);
                INSERT INTO Users(Id,UsernameKey,DisplayName,PasswordHash,AccountType)
                VALUES(1,'OWNER','Synthetic owner','TEST_ONLY_NOT_A_REAL_PASSWORD_HASH','Normal');
                INSERT INTO BusinessUsers(BusinessId,UserId,Role) VALUES(1,1,'Owner');
                INSERT INTO Units(Id,Code,Name,Dimension,TicksPerUnit)
                VALUES(1,'KG','Kilogram','Mass',1000),(2,'BAG','Bag','Package',1);
                INSERT INTO Products(Id,Name,BaseUnitId) VALUES(1,'Rice',1);
                INSERT INTO BusinessProducts(Id,BusinessId,ProductId,DisplayName,SearchKey,SellingPricePaise)
                VALUES(1,1,1,'Rice','RICE',6000);
                INSERT INTO ProductUnits(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
                VALUES(10,1,1,1,1,1,1),(20,1,1,2,50,1,0);
                INSERT INTO ProductCodes(BusinessId,BusinessProductId,ProductUnitId,CodeKey)
                VALUES(1,1,20,'RICE-BAG-50');
                INSERT INTO ReceiptProfiles(Id,BusinessId,Version,MerchantName,Layout)
                VALUES(1,1,1,'Retail','Thermal80');
                INSERT INTO Documents(Id,BusinessId,LocationId,Type,State,Series,Currency,BusinessDate,CreatedUtc,ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId)
                VALUES(1,1,1,'Sale','Draft','S','INR','2026-12-05','2026-12-05T00:00:00Z',1,300000,0,300000,1);
                INSERT INTO DocumentLines(Id,BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,ProductNameSnapshot,UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,RatePaise,GrossPaise,DiscountPaise,NetPaise,StockApplicable)
                VALUES(1,1,1,1,1,20,'Rice','BAG',1,50000,50,1,300000,300000,0,300000,0);
                UPDATE Documents SET State='Posted',Number=1,PostedUtc='2026-12-05T00:00:00Z',RequestKey='legacy-sale',RequestHash=printf('%064d',1);
                """);
        }

        LocalDatabase.CreateUnitSchemaUpgradeCopy(sourcePath, copyPath);

        using var copy = LocalDatabase.Open(copyPath);
        Check(Scalar(copy, "PRAGMA user_version;") == 8, "Upgraded copy version");
        Check(Scalar(copy, "SELECT COUNT(*) FROM KhataEntries;") == 0, "No invented debts on upgrade");
        Check(Scalar(copy, "SELECT SUM(CreditLimitPaise) FROM Parties;") == 0, "Legacy contacts cannot issue new credit by default");
        Check(Scalar(copy, "SELECT COUNT(*) FROM Parties WHERE BusinessId=1 AND OwnerUserId=1 AND Role='Owner';") == 1,
            "Legacy owner identity created without guessing a contact match");
        Check(Scalar(copy, "SELECT COUNT(*) FROM Businesses WHERE length(PublicId)=32;") == 1,
            "Legacy business has a stable public identity");
        Check(Scalar(copy, "SELECT BillingEnabled FROM Businesses WHERE Id=1;") == 1, "Legacy billing stays enabled");
        Check(Scalar(copy, "SELECT COUNT(*) FROM ProductUnits WHERE Id IN (10,20);") == 2, "Original unit IDs preserved");
        Check(Scalar(copy, "SELECT COUNT(*) FROM ProductCodes WHERE ProductUnitId=20;") == 1, "Original barcode reference preserved");
        Execute(copy, """
            INSERT INTO ProductUnits(BusinessId,BusinessProductId,UnitId,Numerator,Denominator)
            VALUES(1,1,2,25,1);
            UPDATE ProductUnits SET Active=0 WHERE Id=20;
            """);
        Check(Scalar(copy, "SELECT COUNT(*) FROM DocumentLines WHERE ProductUnitId=20 AND ConversionNumerator=50 AND BaseQuantityTicks=50000;") == 1,
            "Posted historical conversion preserved after retirement");
        using (var cmd = copy.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_key_check;";
            if (cmd.ExecuteScalar() is not null)
                throw new InvalidOperationException("Upgraded copy foreign keys.");
        }

        using var legacy = new SqliteConnection($"Data Source={sourcePath};Mode=ReadOnly;Pooling=False");
        legacy.Open();
        Check(Scalar(legacy, "PRAGMA user_version;") == 3 &&
            Scalar(legacy, "SELECT COUNT(*) FROM ProductUnits;") == 2 &&
            Scalar(legacy, "SELECT Active FROM ProductUnits WHERE Id=20;") == 1,
            "Original database remains unchanged");
        try
        {
            LocalDatabase.CreateUnitSchemaUpgradeCopy(sourcePath, copyPath);
        }
        catch (IOException)
        {
            Console.WriteLine("PASS Existing upgrade destination not overwritten");
            return;
        }

        throw new InvalidOperationException("Upgrade overwrote existing destination.");
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException(name);

        Console.WriteLine("PASS " + name);
    }
}
