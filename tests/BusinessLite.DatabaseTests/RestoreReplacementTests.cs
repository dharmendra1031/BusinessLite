using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class RestoreReplacementTests
{
    [TestMethod]
    public void ExclusiveOfflineReplacementRetainsOriginalAndBlocksStartup()
    {
        string root = Path.Combine(Path.GetTempPath(), "BusinessLite-Restore-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(root, "data"), output = Path.Combine(root, "backups");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(output);
        string path = Path.Combine(data, "shop.db"), backup = Path.Combine(output, "before.blbackup"),
            safety = Path.Combine(output, "safety.blbackup");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456", recovery = "Synthetic-recovery-789";
        try
        {
            DeveloperSetup.Commission(path, "developer", "Developer", dev);
            long business = DeveloperSetup.StageBusiness(path, "developer", dev, "Test shop", "Retail",
                ShopProfile.BillingOnly, "owner", "Owner", pw);
            using (var owner = OwnerAccess.SignIn(path, "owner", pw, () => true))
            {
                var scope = owner.ListBusinesses().Single();
                owner.CreateStagedProduct(business, scope.LocationId, scope.SettingsRevision,
                    new("Original item", "PCS", 1000));
            }
            LocalBackup.Create(path, backup, recovery);
            using (var db = LocalDatabase.Open(path))
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "UPDATE BusinessProducts SET SellingPricePaise=2000; UPDATE NumberSequences SET NextNumber=1051 WHERE Type='Sale';";
                cmd.ExecuteNonQuery();
            }
            using (var host = InstallationLease.OpenHost(path))
                Reject<IOException>(() => { using var other = InstallationLease.OpenMaintenance(path); });
            RestoreReplacementResult? result = null;
            using (var maintenance = InstallationLease.OpenMaintenance(path))
            {
                string pending = path + ".pending-sale-test";
                File.WriteAllText(pending, "synthetic pending request");
                Reject<InvalidOperationException>(() => LocalBackup.Inspect(backup, data, recovery, candidate =>
                    RestoreReplacement.Replace(maintenance, candidate, safety, recovery)));
                Check(!File.Exists(safety) && !File.Exists(maintenance.ReviewMarker), "Pending request blocks replacement");
                File.Delete(pending);
                LocalBackup.Inspect(backup, data, recovery, candidate =>
                {
                    result = RestoreReplacement.Replace(maintenance, candidate, safety, recovery);
                });
                Check(File.Exists(maintenance.ReviewMarker), "Review marker retained");
            }
            var restored = result ?? throw new InvalidOperationException("Missing replacement result.");
            Check(File.Exists(restored.OriginalPath) && File.Exists(safety), "Original and encrypted safety backup retained");
            Check(ReadPrice(path) == 1000 && ReadPrice(restored.OriginalPath) == 2000, "Correct restored and original prices");
            using (var db = LocalDatabase.Open(path))
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT NextNumber FROM NumberSequences WHERE Type='Sale';";
                Check(Convert.ToInt64(cmd.ExecuteScalar()) == 1051, "Restored invoice sequence preserved");
            }
            Check(LocalBackup.Inspect(safety, data, recovery).Products == 1, "Safety package remains readable");
            Reject<InvalidOperationException>(() => { using var host = InstallationLease.OpenHost(path); });
            Reject<InvalidOperationException>(() => { using var maintenance = InstallationLease.OpenMaintenance(path); });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static long ReadPrice(string path)
    {
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT SellingPricePaise FROM BusinessProducts;";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected rejection: " + typeof(T).Name);
    }
}
