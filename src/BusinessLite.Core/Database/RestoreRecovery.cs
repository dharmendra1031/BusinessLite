using System.Security.Cryptography;

namespace BusinessLite.Core.Database;

internal sealed record RestoreReview(Guid OperationId, string OriginalHash, string CandidateHash);

internal sealed record RestoreRollbackResult(string ReviewArchive, string? RetainedOriginal, string? AbandonedCandidate);

// Internal recovery primitive, not a user-accessible command. Only rollback to
// the exact pre-restore bytes is supported. Unknown state never enables billing.
// Hashes detect accidental changes; protected storage and trusted host authorization
// are required against intentional modification of both the journal and database.
internal static class RestoreRecovery
{
    private const string Version = "BusinessLite restore review v2";

    internal static void WriteMarker(InstallationLease lease, string original, string candidate)
    {
        lease.RequireMaintenance();
        string prefix = lease.DatabasePath + ".pre-restore-";
        if (!original.StartsWith(prefix, StringComparison.Ordinal) ||
            !original.EndsWith(".db", StringComparison.Ordinal) ||
            !Guid.TryParseExact(original[prefix.Length..^3], "N", out var id))
            throw new InvalidOperationException("Invalid original database identity.");
        RequireStandalone(lease.DatabasePath);
        RequireStandalone(candidate);
        string before = Hash(lease.DatabasePath), after = Hash(candidate);
        using var file = new FileStream(lease.ReviewMarker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(file, leaveOpen: true);
        writer.WriteLine(Version);
        writer.WriteLine(id.ToString("N"));
        writer.WriteLine(before);
        writer.WriteLine(after);
        writer.Flush();
        file.Flush(flushToDisk: true);
    }

    internal static RestoreRollbackResult Rollback(InstallationLease lease)
    {
        lease.RequireRecovery();
        return RollbackCore(lease);
    }

    internal static RestoreRollbackResult RollbackDuringReplacement(InstallationLease lease)
    {
        lease.RequireReplacementReview();
        return RollbackCore(lease);
    }

    private static RestoreRollbackResult RollbackCore(InstallationLease lease)
    {
        var review = ReadMarker(lease.ReviewMarker);
        string live = lease.DatabasePath;
        string original = live + ".pre-restore-" + review.OperationId.ToString("N") + ".db";
        RequireStandalone(live);
        RequireStandalone(original);
        string? liveHash = File.Exists(live) ? Hash(live) : null;
        bool hasOriginal = File.Exists(original);
        if (hasOriginal && Hash(original) != review.OriginalHash)
            throw new InvalidDataException("Retained original does not match the restore journal.");
        if (liveHash is not null && liveHash != review.OriginalHash && liveHash != review.CandidateHash)
            throw new InvalidDataException("Live database changed unexpectedly. Manual recovery required.");

        string? abandoned = null;
        if (liveHash != review.OriginalHash)
        {
            if (!hasOriginal)
                throw new InvalidDataException("Verified original database unavailable.");
            VerifyExact(original, review.OriginalHash);

            // Never consume the retained original. An interrupted rollback can
            // retry while the review marker still exists.
            string copy = live + ".rollback-stage-" + Guid.NewGuid().ToString("N");
            bool ownsCopy = false;
            try
            {
                using (var source = File.OpenRead(original))
                using (var target = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsCopy = true;
                    source.CopyTo(target);
                    target.Flush(flushToDisk: true);
                }
                if (Hash(copy) != review.OriginalHash)
                    throw new InvalidDataException("Rollback copy verification failed.");
                if (liveHash is null)
                    File.Move(copy, live, overwrite: false);
                else
                {
                    abandoned = live + ".abandoned-restore-" + Guid.NewGuid().ToString("N") + ".db";
                    File.Replace(copy, live, abandoned);
                }
                ownsCopy = false;
            }
            finally
            {
                if (ownsCopy) File.Delete(copy);
            }
        }

        VerifyExact(live, review.OriginalHash);
        // Retain the journal for review instead of silently deleting it. A
        // crash before archival leaves the verified original retryable.
        string archive = live + ".restore-rolled-back-" + review.OperationId.ToString("N") + ".review";
        File.Move(lease.ReviewMarker, archive, overwrite: false);
        return new(archive, hasOriginal ? original : null, abandoned);
    }

    // Only the same authenticated offline operation may accept a replacement.
    // If history differs or approval is declined, keep the review marker.
    internal static (RestoreFinancialReview Review, string? Archive) ReviewReplacement(InstallationLease lease,
        Action authorize, Func<RestoreFinancialReview, bool> approve)
    {
        lease.RequireReplacementReview();
        var marker = ReadMarker(lease.ReviewMarker);
        string live = lease.DatabasePath;
        string original = live + ".pre-restore-" + marker.OperationId.ToString("N") + ".db";
        VerifyExact(original, marker.OriginalHash);
        VerifyExact(live, marker.CandidateHash);
        var review = RestoreFinancialChecks.Compare(original, live);
        if (!review.CanResume || !approve(review))
            return (review, null);
        authorize();
        VerifyExact(original, marker.OriginalHash);
        VerifyExact(live, marker.CandidateHash);
        string archive = live + ".restore-accepted-" + marker.OperationId.ToString("N") + ".review";
        File.Move(lease.ReviewMarker, archive, overwrite: false);
        return (review, archive);
    }

    private static RestoreReview ReadMarker(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Unexpected restore journal location.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > 1024)
            throw new InvalidDataException("Invalid restore journal length.");
        using var reader = new StreamReader(file);
        string? version = reader.ReadLine(), operation = reader.ReadLine();
        string? original = reader.ReadLine(), candidate = reader.ReadLine();
        if (version != Version || !Guid.TryParseExact(operation, "N", out var id) ||
            !IsHash(original) || !IsHash(candidate) || reader.ReadLine() is not null)
            throw new InvalidDataException("Unsupported or incomplete restore journal. Manual recovery required.");
        return new(id, original!, candidate!);
    }

    private static bool IsHash(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static string Hash(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Unexpected database link. Manual recovery required.");
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static void RequireStandalone(string path)
    {
        if (File.Exists(path + "-wal") || File.Exists(path + "-shm") || File.Exists(path + "-journal"))
            throw new InvalidOperationException("Database sidecars remain. Manual recovery required.");
    }

    private static void VerifyExact(string path, string expected)
    {
        RequireStandalone(path);
        if (Hash(path) != expected)
            throw new InvalidDataException("Original database checksum mismatch.");
        LocalBackup.ValidateSnapshot(path, DateTimeOffset.UtcNow);
        RequireStandalone(path);
        if (Hash(path) != expected)
            throw new InvalidDataException("Database changed during verification.");
    }
}
