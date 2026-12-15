using System.Security.Cryptography;
using BusinessLite.Core.Database;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class LocalBackupTests
{
    [TestMethod]
    public void EncryptedSnapshotAndPackageVerification()
    {
        string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-Backup-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(folder, "data"), backups = Path.Combine(folder, "backups");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(backups);
        const string password = "Synthetic-backup-passphrase-only";
        string path = Path.Combine(data, "shop.db"), package = Path.Combine(backups, "first.blbackup");
        try
        {
            LocalDatabase.Create(path);
            using var source = LocalDatabase.Open(path);
            using var cmd = source.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Businesses(Id,Name,BusinessType,Currency,TimeZoneId)
                VALUES(1,'Synthetic shop one','Retail','INR','India Standard Time'),
                    (2,'Synthetic shop two','Retail','INR','India Standard Time');
                INSERT INTO Users(Id,UsernameKey,DisplayName,PasswordHash,AccountType)
                VALUES(1,'OWNER','Synthetic owner','SYNTHETIC_TEST_HASH','Normal');
                INSERT INTO BusinessUsers(BusinessId,UserId,Role) VALUES(1,1,'Owner'),(2,1,'Owner');
                INSERT INTO Locations(Id,BusinessId,Code,Name,IsDefault) VALUES(1,1,'MAIN','Main',1),(2,2,'MAIN','Main',1);
                INSERT INTO Units(Id,Code,Name,Dimension,TicksPerUnit) VALUES(1,'PCS','Piece','Count',1);
                INSERT INTO Products(Id,Name,BaseUnitId) VALUES(1,'Synthetic item',1);
                INSERT INTO BusinessProducts(Id,BusinessId,ProductId,DisplayName,SearchKey,SellingPricePaise)
                VALUES(1,1,1,'Synthetic item','SYNTHETIC ITEM',1000),(2,2,1,'Synthetic item','SYNTHETIC ITEM',2000);
                INSERT INTO ProductUnits(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
                VALUES(1,1,1,1,1,1,1),(2,2,2,1,1,1,1);
                INSERT INTO ReceiptProfiles(Id,BusinessId,Version,MerchantName,Layout,Logo)
                VALUES(1,1,1,'Synthetic shop one','Thermal80',randomblob(2500000));
                INSERT INTO Documents(Id,BusinessId,LocationId,Type,State,Series,Currency,BusinessDate,CreatedUtc,
                    ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId)
                VALUES(1,1,1,'Sale','Draft','S','INR','2026-01-01','2026-01-01T00:00:00Z',1,1000,0,1000,1);
                INSERT INTO DocumentLines(Id,BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,
                    ProductNameSnapshot,UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,
                    RatePaise,GrossPaise,DiscountPaise,NetPaise,StockApplicable)
                VALUES(1,1,1,1,1,1,'Synthetic item','PCS',1,1,1,1,1000,1000,0,1000,0);
                UPDATE Documents SET State='Posted',Number=1,PostedUtc=CreatedUtc,RequestKey='seed-sale',RequestHash=printf('%064d',1);
                INSERT INTO Payments(Id,BusinessId,LocationId,Direction,Method,Purpose,AmountPaise,Currency,CreatedUtc,ActorUserId,RequestKey,RequestHash)
                VALUES(1,1,1,'IN','UPI','Sale',1000,'INR','2026-01-01T00:00:00Z',1,'seed-sale:UPI',printf('%064d',1));
                INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise) VALUES(1,1,1,'INR',1000);
                """;
            cmd.ExecuteNonQuery();
            BackupInfo info;
            using (var writer = source.BeginTransaction(deferred: false))
            {
                cmd.Transaction = writer;
                cmd.CommandText = "INSERT INTO Businesses(Id,Name,BusinessType,Currency,TimeZoneId) VALUES(3,'Uncommitted shop','Retail','INR','India Standard Time');";
                cmd.ExecuteNonQuery();
                info = LocalBackup.Create(path, package, password);
                Check(info.Businesses == 2 && info.PostedDocuments == 1 && info.Payments == 1 &&
                    info.Products == 2 && info.SnapshotBytes > 2 * 1024 * 1024, "Committed multi-business snapshot");
                writer.Rollback();
            }
            cmd.Transaction = null;
            byte[] original = File.ReadAllBytes(package);
            Check(LocalBackup.Inspect(package, data, password) == info, "Verified package metadata");
            Reject<IOException>(() => LocalBackup.Create(path, package, password), "No overwrite");
            Reject<CryptographicException>(() => LocalBackup.Inspect(package, data, "Different-synthetic-password"), "Wrong key");
            string altered = Path.Combine(backups, "altered.blbackup");
            byte[] changed = original.ToArray();
            changed[^1] ^= 1;
            File.WriteAllBytes(altered, changed);
            Reject<CryptographicException>(() => LocalBackup.Inspect(altered, data, password), "Tampered chunk");
            File.WriteAllBytes(altered, original[..^1]);
            Reject<InvalidDataException>(() => LocalBackup.Inspect(altered, data, password), "Truncated package");
            changed = original.ToArray();
            changed[47] ^= 1;
            File.WriteAllBytes(altered, changed);
            Reject<CryptographicException>(() => LocalBackup.Inspect(altered, data, password), "Tampered authenticated header");
            cmd.CommandText = "SELECT COUNT(*) FROM Businesses;";
            Check(Convert.ToInt64(cmd.ExecuteScalar()) == 2, "Inspect never modifies source");
            cmd.CommandText = "INSERT INTO Businesses(Id,Name,BusinessType,Currency,TimeZoneId) VALUES(3,'Later shop','Retail','INR','India Standard Time');";
            cmd.ExecuteNonQuery();
            Check(LocalBackup.Inspect(package, data, password).Businesses == 2, "Older snapshot remains unchanged");
            Check(File.ReadAllBytes(package).SequenceEqual(original), "Previous backup preserved");
            cmd.CommandText = "CREATE VIEW UnexpectedBackupView AS SELECT Id FROM Businesses;";
            cmd.ExecuteNonQuery();
            string rejected = Path.Combine(backups, "invalid-schema.blbackup");
            Reject<InvalidDataException>(() => LocalBackup.Create(path, rejected, password), "Unexpected schema rejected");
            Check(!File.Exists(rejected), "Invalid backup not published");
            Check(!Directory.EnumerateDirectories(data, ".backup-stage-*").Any() &&
                !Directory.EnumerateFiles(backups, "*.partial").Any(), "Owned temporary files cleaned");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }
}
