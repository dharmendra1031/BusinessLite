using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

internal sealed record RestoreReplacementResult(RestorePreparationInfo Preparation, BackupInfo Restored,
    string OriginalPath, string SafetyPackage)
{
    internal RestoreFinancialReview? FinancialReview { get; init; }
    internal string? AcceptedReviewArchive { get; init; }
    internal string? RolledBackReviewArchive { get; init; }
}

// Unexposed maintenance primitive. The future recovery host must authenticate,
// enforce filesystem ACL and bind explicit consent to the selected backup.
// Do not call while any workspace or external SQLite tool holds the database.
internal static class RestoreReplacement
{
    internal static RestoreReplacementResult Replace(InstallationLease lease, string candidatePath,
        string safetyPackage, string recoveryPassphrase, Action? beforeReplacement = null)
    {
        lease.RequireMaintenance();
        string live = lease.DatabasePath;
        string parent = Path.GetDirectoryName(live)!;
        candidatePath = Path.GetFullPath(candidatePath);
        string stage = Path.GetDirectoryName(candidatePath)!;
        if (!string.Equals(Path.GetDirectoryName(stage), parent, StringComparison.Ordinal) ||
            !Path.GetFileName(stage).StartsWith(".backup-stage-", StringComparison.Ordinal) ||
            Path.GetFileName(candidatePath) != "snapshot.db" ||
            (File.GetAttributes(stage) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(candidatePath) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Expected a private staged restore candidate.");

        // Pending request markers carry unresolved posting outcomes. Empty
        // persistent lock files are not pending requests and are left alone.
        if (Directory.EnumerateFiles(parent, Path.GetFileName(live) + ".pending-*")
            .Any(file => !file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Resolve all pending transactions before restore.");

        var created = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        LocalBackup.ValidateSnapshot(live, created);
        LocalBackup.ValidateSnapshot(candidatePath, created);
        var preparation = RestorePreparation.Prepare(live, candidatePath);
        var prepared = LocalBackup.ValidateSnapshot(candidatePath, created);

        // Publish an encrypted verified safety package before changing the live DB.
        safetyPackage = Path.GetFullPath(safetyPackage);
        LocalBackup.Create(live, safetyPackage, recoveryPassphrase);
        CheckpointAndClose(live);
        CheckpointAndClose(candidatePath);

        string original = live + ".pre-restore-" + Guid.NewGuid().ToString("N") + ".db";
        // Record exact pre/post replacement file identities before changing live data.
        // A torn or unrecognized journal must block startup and require review.
        beforeReplacement?.Invoke();
        RestoreRecovery.WriteMarker(lease, original, candidatePath);
        File.Replace(candidatePath, live, original);
        var restored = LocalBackup.ValidateSnapshot(live, created);
        if (restored != prepared)
            throw new InvalidOperationException("Restored database verification mismatch. Recovery required.");
        return new(preparation, restored, original, safetyPackage);
    }

    private static void CheckpointAndClose(string path)
    {
        using (var db = LocalDatabase.Open(path))
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            using var reader = cmd.ExecuteReader();
            if (!reader.Read() || reader.GetInt64(0) != 0)
                throw new InvalidOperationException("Database is busy. Close every connection before restore.");
        }
        if (File.Exists(path + "-wal") || File.Exists(path + "-shm"))
            throw new InvalidOperationException("Database sidecars remain. Do not delete them manually.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        file.Flush(flushToDisk: true);
    }
}
