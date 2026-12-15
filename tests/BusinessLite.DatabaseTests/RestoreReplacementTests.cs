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
            using (var recoveryLease = InstallationLease.OpenRecovery(path))
            {
                Reject<IOException>(() => { using var host = InstallationLease.OpenHost(path); });
                // Unrecognized live bytes must not be overwritten or unlock billing.
                byte[] candidateBytes = File.ReadAllBytes(path);
                using (var changed = new FileStream(path, FileMode.Append, FileAccess.Write))
                    changed.WriteByte(1);
                Reject<InvalidDataException>(() => RestoreRecovery.Rollback(recoveryLease));
                Check(File.Exists(recoveryLease.ReviewMarker), "Unexpected live bytes remain blocked");
                File.WriteAllBytes(path, candidateBytes);
                var rollback = RestoreRecovery.Rollback(recoveryLease);
                Check(File.Exists(rollback.ReviewArchive) && rollback.RetainedOriginal == restored.OriginalPath &&
                    rollback.AbandonedCandidate is not null && File.Exists(rollback.AbandonedCandidate),
                    "Rollback retains journal, original and abandoned candidate");
                Check(ReadPrice(path) == 2000 && ReadPrice(rollback.AbandonedCandidate!) == 1000,
                    "Rollback restores exact original business data");
            }
            using (var host = InstallationLease.OpenHost(path))
                Check(ReadPrice(path) == 2000, "Startup allowed after verified rollback");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void InterruptedRestoreJournalRecovery()
    {
        string root = Path.Combine(Path.GetTempPath(), "BusinessLite-Interrupted-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string live = Path.Combine(root, "shop.db"), candidate = Path.Combine(root, "candidate.db");
        try
        {
            LocalDatabase.Create(live);
            LocalDatabase.Create(candidate);
            byte[] originalBytes = File.ReadAllBytes(live);
            string original = live + ".pre-restore-" + Guid.NewGuid().ToString("N") + ".db";
            using (var maintenance = InstallationLease.OpenMaintenance(live))
                RestoreRecovery.WriteMarker(maintenance, original, candidate);
            // Interruption before replacement: live is already the original.
            using (var recovery = InstallationLease.OpenRecovery(live))
            {
                var result = RestoreRecovery.Rollback(recovery);
                Check(File.Exists(result.ReviewArchive) && result.RetainedOriginal is null &&
                    result.AbandonedCandidate is null, "Pre-replacement interruption");
            }
            Check(File.ReadAllBytes(live).SequenceEqual(originalBytes), "Original bytes unchanged");

            original = live + ".pre-restore-" + Guid.NewGuid().ToString("N") + ".db";
            using (var maintenance = InstallationLease.OpenMaintenance(live))
                RestoreRecovery.WriteMarker(maintenance, original, candidate);
            File.Move(live, original);
            // Simulate missing live file with the verified original retained.
            using (var recovery = InstallationLease.OpenRecovery(live))
            {
                var result = RestoreRecovery.Rollback(recovery);
                Check(result.RetainedOriginal == original && File.Exists(original), "Missing live recovered without consuming original");
            }
            Check(File.ReadAllBytes(live).SequenceEqual(originalBytes), "Recovered exact original bytes");

            File.WriteAllText(live + ".restore-review", "incomplete journal");
            using (var recovery = InstallationLease.OpenRecovery(live))
                Reject<InvalidDataException>(() => RestoreRecovery.Rollback(recovery));
            Reject<InvalidOperationException>(() => { using var host = InstallationLease.OpenHost(live); });
            Check(File.ReadAllBytes(live).SequenceEqual(originalBytes), "Invalid journal never changes original");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void AuthorizedOfflineRestoreRequiresFreshConsent()
    {
        string root = Path.Combine(Path.GetTempPath(), "BusinessLite-RestoreAuth-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(root, "data"), output = Path.Combine(root, "backup");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(output);
        string path = Path.Combine(data, "shop.db"), package = Path.Combine(output, "old.blbackup"),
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
                owner.CreateStagedProduct(business, scope.LocationId, scope.SettingsRevision, new("Item", "PCS", 1000));
            }
            using (var db = LocalDatabase.Open(path))
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    UPDATE InstallationSettings SET SetupComplete=1;
                    UPDATE Businesses SET SetupComplete=1;
                    UPDATE BusinessUsers SET AllLocations=1 WHERE Role='Owner';
                    """;
                cmd.ExecuteNonQuery();
            }
            using (var owner = OwnerAccess.SignIn(path, "owner", pw, () => true))
                owner.CreateInstallationBackup("owner", pw, package, recovery);
            using (var db = LocalDatabase.Open(path))
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "UPDATE BusinessProducts SET SellingPricePaise=2000;";
                cmd.ExecuteNonQuery();
            }

            bool valid = true;
            int confirmations = 0;
            RestoreReplacementResult? Execute(Func<RestorePreparationInfo, bool> approve) =>
                OwnerPreviewSession.ExecuteOfflineRestore(path, "owner", pw, package, recovery, safety, () => valid, approve);

            using (var host = InstallationLease.OpenHost(path))
                Reject<IOException>(() => Execute(_ => true));
            valid = false;
            Reject<UnauthorizedAccessException>(() => Execute(_ => true));
            valid = true;
            Check(Execute(plan =>
            {
                confirmations++;
                Check(plan.Backup?.Products == 1 && plan.CurrentPostedDocuments == 0, "Consent receives verified backup metadata");
                return false;
            }) is null, "Cancellation does not replace database");
            Check(ReadPrice(path) == 2000 && !File.Exists(safety) && !File.Exists(path + ".restore-review"),
                "No replacement or safety package on cancellation");
            Reject<UnauthorizedAccessException>(() => Execute(_ =>
            {
                valid = false;
                return true;
            }));
            valid = true;
            Check(ReadPrice(path) == 2000 && !File.Exists(safety), "Licence recheck before replacement");

            var result = Execute(plan =>
            {
                confirmations++;
                Check(plan.Backup?.Businesses == 1, "Confirmed exact staged package");
                return true;
            }) ?? throw new InvalidOperationException("Expected authorized replacement.");
            Check(confirmations == 2 && ReadPrice(path) == 1000 && ReadPrice(result.OriginalPath) == 2000,
                "Authorized replacement with preserved original");
            Check(File.Exists(result.SafetyPackage), "Encrypted safety package");
            Reject<InvalidOperationException>(() => { using var host = InstallationLease.OpenHost(path); });
            using (var lease = InstallationLease.OpenRecovery(path))
                RestoreRecovery.Rollback(lease);
            Check(ReadPrice(path) == 2000, "Verified rollback after authorized replacement");

            // Same row counts are insufficient: a changed master identity must
            // block acceptance even if all invoices and payment counts match.
            using (var db = LocalDatabase.Open(path))
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "UPDATE BusinessProducts SET DisplayName='Changed item';";
                cmd.ExecuteNonQuery();
            }
            string secondSafety = Path.Combine(output, "second.blbackup");
            Reject<InvalidOperationException>(() => OwnerPreviewSession.ExecuteOfflineRestore(path, "owner", pw,
                package, recovery, secondSafety, () => valid, _ => true, _ => true, noLossOnly: true));
            Check(ReadPrice(path) == 2000 && !File.Exists(secondSafety) && !File.Exists(path + ".restore-review"),
                "Protected history difference rejected before replacement in UI mode");
            var blocked = OwnerPreviewSession.ExecuteOfflineRestore(path, "owner", pw, package, recovery,
                secondSafety, () => valid, _ => true, _ => throw new InvalidOperationException("Must not offer resume"))
                ?? throw new InvalidOperationException("Expected replacement review.");
            Check(blocked.FinancialReview is { CanResume: false } review &&
                review.ChangedTables.Contains("BusinessProducts") && blocked.AcceptedReviewArchive is null,
                "Changed operational master blocks resume");
            Reject<InvalidOperationException>(() => { using var host = InstallationLease.OpenHost(path); });
            using (var lease = InstallationLease.OpenRecovery(path))
                RestoreRecovery.Rollback(lease);
            using (var db = LocalDatabase.Open(path))
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "UPDATE BusinessProducts SET DisplayName='Item';";
                cmd.ExecuteNonQuery();
            }
            var declined = OwnerPreviewSession.ExecuteOfflineRestore(path, "owner", pw, package, recovery,
                Path.Combine(output, "declined.blbackup"), () => valid, _ => true, _ => false, noLossOnly: true)
                ?? throw new InvalidOperationException("Expected declined replacement.");
            Check(declined.RolledBackReviewArchive is not null && File.Exists(declined.RolledBackReviewArchive) &&
                ReadPrice(path) == 2000 && !File.Exists(path + ".restore-review"), "Declined resume rolls back before leaving maintenance");
            int resumeApprovals = 0;
            var accepted = OwnerPreviewSession.ExecuteOfflineRestore(path, "owner", pw, package, recovery,
                Path.Combine(output, "third.blbackup"), () => valid, _ => true, review =>
                {
                    resumeApprovals++;
                    return review.CanResume;
                }) ?? throw new InvalidOperationException("Expected accepted replacement.");
            Check(resumeApprovals == 1 && accepted.FinancialReview is { CanResume: true } &&
                accepted.AcceptedReviewArchive is not null && File.Exists(accepted.AcceptedReviewArchive),
                "No-loss restore with explicit second consent can archive review");
            using (var host = InstallationLease.OpenHost(path))
                Check(ReadPrice(path) == 1000, "Normal startup after no-loss restore");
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
