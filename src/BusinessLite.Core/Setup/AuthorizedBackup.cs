using System.Diagnostics;
using BusinessLite.Core.Database;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

public sealed partial class OwnerPreviewSession
{
    // First release: one owner controls every business and every location,
    // including inactive historical businesses. Multi-owner export is denied.
    // The host must still enforce private filesystem storage before exposing this UI.
    internal BackupInfo CreateInstallationBackup(string username, string password, string destination, string passphrase)
    {
        lock (gate)
        {
            RequireActiveSession();
            using var operation = LockBackupOperation();
            string credentialHash = AuthorizeBackupCredentials(username, password);
            var info = LocalBackup.Create(path, destination, passphrase,
                snapshot => RequireBackupAuthority(snapshot, credentialHash),
                () => RequireBackupAuthority(path, credentialHash));
            lastAccess = Stopwatch.GetTimestamp();
            return info;
        }
    }

    // Preview a same-installation package only. No live replacement or
    // cross-machine recovery until the maintenance and security protocol exists.
    internal BackupInfo InspectInstallationBackup(string username, string password, string package, string passphrase)
    {
        lock (gate)
        {
            RequireActiveSession();
            using var operation = LockBackupOperation();
            string credentialHash = AuthorizeBackupCredentials(username, password);
            var info = LocalBackup.Inspect(package, Path.GetDirectoryName(path)!, passphrase,
                snapshot => RequireBackupAuthority(snapshot, credentialHash));
            RequireBackupAuthority(path, credentialHash);
            lastAccess = Stopwatch.GetTimestamp();
            return info;
        }
    }

    // Dry-run preparation only: the modified candidate is discarded by Inspect.
    // No live database replacement is permitted through an active owner session.
    internal RestorePreparationInfo PrepareInstallationRestore(string username, string password, string package, string passphrase)
    {
        lock (gate)
        {
            RequireActiveSession();
            using var operation = LockBackupOperation();
            string credentialHash = AuthorizeBackupCredentials(username, password);
            RestorePreparationInfo? plan = null;
            var info = LocalBackup.Inspect(package, Path.GetDirectoryName(path)!, passphrase, snapshot =>
            {
                RequireBackupAuthority(snapshot, credentialHash);
                plan = RestorePreparation.Prepare(path, snapshot);
            });
            RequireBackupAuthority(path, credentialHash);
            lastAccess = Stopwatch.GetTimestamp();
            return (plan ?? throw new InvalidOperationException("Restore preparation unavailable.")) with { Backup = info };
        }
    }

    // A trusted offline host calls this only after closing its normal workspace.
    // The lease spans sign-in, preview, consent and replacement. No cached UI
    // preview or reusable authorization token is accepted.
    internal static RestoreReplacementResult? ExecuteOfflineRestore(string database, string username,
        string password, string package, string passphrase, string safetyPackage, Func<bool> licenceValid,
        Func<RestorePreparationInfo, bool> approve, Func<RestoreFinancialReview, bool>? approveResume = null, bool noLossOnly = false)
    {
        ArgumentNullException.ThrowIfNull(licenceValid);
        ArgumentNullException.ThrowIfNull(approve);
        if (noLossOnly && approveResume is null) throw new ArgumentException("Resume review is required.");
        using var lease = InstallationLease.OpenMaintenance(database);
        if (!licenceValid())
            throw new UnauthorizedAccessException("A valid licence is required for restore.");
        using var session = OwnerAccess.SignIn(lease.DatabasePath, username, password, licenceValid);
        return session.ExecuteRestoreUnderLease(lease, username, password, package, passphrase, safetyPackage, approve, approveResume, noLossOnly);
    }

    private RestoreReplacementResult? ExecuteRestoreUnderLease(InstallationLease lease, string username,
        string password, string package, string passphrase, string safetyPackage, Func<RestorePreparationInfo, bool> approve,
        Func<RestoreFinancialReview, bool>? approveResume, bool noLossOnly)
    {
        lock (gate)
        {
            lease.RequireMaintenance();
            using var operation = LockBackupOperation();
            string credentialHash = AuthorizeBackupCredentials(username, password);
            RestoreReplacementResult? result = null;
            LocalBackup.InspectWithMetadata(package, Path.GetDirectoryName(path)!, passphrase, (snapshot, backup) =>
            {
                RequireBackupAuthority(snapshot, credentialHash);
                var plan = RestorePreparation.Prepare(path, snapshot) with { Backup = backup };
                // The same decrypted candidate is used for replacement. Do not
                // reopen the selected package after the owner confirms.
                if (noLossOnly && !RestoreFinancialChecks.Compare(path, snapshot).CanResume)
                    throw new InvalidOperationException("Restore would change protected history or has an open cash register.");
                if (!approve(plan)) return;
                RequireBackupAuthority(path, credentialHash);
                RequireBackupAuthority(snapshot, credentialHash);
                result = RestoreReplacement.Replace(lease, snapshot, safetyPackage, passphrase, () =>
                {
                    RequireBackupAuthority(path, credentialHash);
                    RequireBackupAuthority(snapshot, credentialHash);
                });
                if (approveResume is not null)
                {
                    var reviewed = RestoreRecovery.ReviewReplacement(lease,
                        () => RequireBackupAuthority(path, credentialHash), approveResume);
                    result = result with { FinancialReview = reviewed.Review, AcceptedReviewArchive = reviewed.Archive };
                    if (noLossOnly && reviewed.Archive is null)
                    {
                        var rollback = RestoreRecovery.RollbackDuringReplacement(lease);
                        result = result with { RolledBackReviewArchive = rollback.ReviewArchive };
                    }
                }
            });
            return result;
        }
    }

    private FileStream LockBackupOperation() =>
        new(path + ".backup-operation.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private string AuthorizeBackupCredentials(string username, string password)
    {
        if (!licenceValid()) throw new UnauthorizedAccessException("A valid licence is required for backup.");
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? actor = CredentialAuthenticator.Authenticate(db, tx,
            CredentialAuthenticator.UsernameKey(username), password, "Normal");
        // Commit failed-attempt throttling even when authorization is denied.
        tx.Commit();
        if (actor != ownerId)
            throw new UnauthorizedAccessException("Reauthenticate the current owner.");
        return RequireBackupAuthority(path, null);
    }

    private string RequireBackupAuthority(string database, string? expectedHash)
    {
        RequireActiveSession();
        if (!licenceValid()) throw new UnauthorizedAccessException("A valid licence is required for backup.");
        using var db = LocalDatabase.Open(database);
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT u.PasswordHash
            FROM InstallationSettings i JOIN Users u ON u.Id=$owner
            WHERE i.Id=1 AND i.InstallationId=$installation AND i.SetupComplete=1
                AND u.Active=1 AND u.AccountType='Normal' AND u.SecurityRevision=$revision
                AND EXISTS(SELECT 1 FROM Businesses)
                AND NOT EXISTS(SELECT 1 FROM Businesses b WHERE NOT EXISTS(
                    SELECT 1 FROM BusinessUsers m WHERE m.BusinessId=b.Id AND m.UserId=u.Id
                        AND m.Role='Owner' AND m.Active=1 AND m.AllLocations=1))
                AND NOT EXISTS(SELECT 1 FROM BusinessUsers m WHERE m.Role='Owner' AND m.UserId<>u.Id);
            """;
        cmd.Parameters.AddWithValue("$owner", ownerId);
        cmd.Parameters.AddWithValue("$installation", installationId);
        cmd.Parameters.AddWithValue("$revision", securityRevision);
        string? hash = cmd.ExecuteScalar() as string;
        if (hash is null || (expectedHash is not null && !string.Equals(hash, expectedHash, StringComparison.Ordinal)))
            throw new UnauthorizedAccessException("Full installation ownership and current credentials required.");
        tx.Commit();
        return hash;
    }
}
