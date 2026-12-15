using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class AuthorizedBackupTests
{
    [TestMethod]
    public void WholeInstallationBackupAuthorization()
    {
        string root = Path.Combine(Path.GetTempPath(), "BusinessLite-BackupAuth-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(root, "data"), output = Path.Combine(root, "backup");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(output);
        string path = Path.Combine(data, "shop.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456", recovery = "Synthetic-recovery-789";
        try
        {
            DeveloperSetup.Commission(path, "developer", "Developer", dev);
            DeveloperSetup.StageBusiness(path, "developer", dev, "First shop", "Retail",
                ShopProfile.BillingOnly, "owner", "Owner", pw);
            DeveloperSetup.StageBusiness(path, "developer", dev, "Second shop", "Retail",
                ShopProfile.BillingOnly, "owner", "", pw, true);
            bool valid = true;
            using var session = OwnerAccess.SignIn(path, "owner", pw, () => valid);
            using var db = LocalDatabase.Open(path);
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                UPDATE InstallationSettings SET SetupComplete=1;
                UPDATE Businesses SET SetupComplete=1;
                UPDATE BusinessUsers SET AllLocations=1 WHERE Role='Owner';
                """;
            cmd.ExecuteNonQuery();
            string package = Path.Combine(output, "good.blbackup");
            var saved = session.CreateInstallationBackup("owner", pw, package, recovery);
            Check(saved.Businesses == 2, "Same owner can back up two businesses");
            Check(session.InspectInstallationBackup("owner", pw, package, recovery) == saved, "Authorized preview");
            cmd.CommandText = "UPDATE NumberSequences SET NextNumber=1051 WHERE Type='Sale' AND Series='S';";
            cmd.ExecuteNonQuery();
            var plan = session.PrepareInstallationRestore("owner", pw, package, recovery);
            Check(plan.Backup == saved && plan.SequenceChanges.Count == 2 &&
                plan.SequenceChanges.All(x => x.BackupNext == 1 && x.PreparedNext == 1051),
                "Restore preparation retains current invoice high-water marks");
            cmd.CommandText = "SELECT MIN(NextNumber) FROM NumberSequences WHERE Type='Sale' AND Series='S';";
            Check(Convert.ToInt64(cmd.ExecuteScalar()) == 1051, "Dry-run does not replace current database");
            Check(session.InspectInstallationBackup("owner", pw, package, recovery) == saved,
                "Encrypted backup remains unchanged after dry-run");
            cmd.CommandText = "UPDATE Users SET SecurityRevision=SecurityRevision+1 WHERE AccountType='Developer';";
            cmd.ExecuteNonQuery();
            Reject<InvalidOperationException>(() => session.PrepareInstallationRestore("owner", pw, package, recovery));
            cmd.CommandText = "UPDATE Users SET SecurityRevision=SecurityRevision-1 WHERE AccountType='Developer';";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "UPDATE BusinessUsers SET Active=0 WHERE BusinessId=(SELECT MAX(Id) FROM Businesses);";
            cmd.ExecuteNonQuery();
            Reject<UnauthorizedAccessException>(() => session.PrepareInstallationRestore("owner", pw, package, recovery));
            cmd.CommandText = "UPDATE BusinessUsers SET Active=1;";
            cmd.ExecuteNonQuery();
            Check(!Directory.EnumerateDirectories(data, ".backup-stage-*").Any(), "Dry-run candidate cleaned");
            string denied = Path.Combine(output, "denied.blbackup");
            Reject<UnauthorizedAccessException>(() => session.CreateInstallationBackup("owner", "Wrong-test-password", denied, recovery));
            valid = false;
            Reject<UnauthorizedAccessException>(() => session.CreateInstallationBackup("owner", pw, denied, recovery));
            valid = true;
            using (var held = File.Open(path + ".backup-operation.lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Reject<IOException>(() => session.CreateInstallationBackup("owner", pw, denied, recovery));
            cmd.CommandText = "UPDATE BusinessUsers SET AllLocations=0 WHERE BusinessId=(SELECT MAX(Id) FROM Businesses);";
            cmd.ExecuteNonQuery();
            Reject<UnauthorizedAccessException>(() => session.CreateInstallationBackup("owner", pw, denied, recovery));
            cmd.CommandText = """
                UPDATE BusinessUsers SET AllLocations=1;
                INSERT INTO Users(UsernameKey,DisplayName,PasswordHash,AccountType)
                VALUES('OTHER','Other owner','SYNTHETIC_TEST_HASH','Normal');
                INSERT INTO BusinessUsers(BusinessId,UserId,Role,AllLocations)
                SELECT MAX(b.Id),u.Id,'Owner',1 FROM Businesses b CROSS JOIN Users u WHERE u.UsernameKey='OTHER';
                """;
            cmd.ExecuteNonQuery();
            Reject<UnauthorizedAccessException>(() => session.CreateInstallationBackup("owner", pw, denied, recovery));
            Reject<UnauthorizedAccessException>(() => session.InspectInstallationBackup("owner", pw, package, recovery));
            Check(!File.Exists(denied) && File.Exists(package), "Denied export cannot replace known-good backup");
        }
        finally { Directory.Delete(root, recursive: true); }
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
