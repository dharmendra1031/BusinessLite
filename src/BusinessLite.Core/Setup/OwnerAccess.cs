using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

// Display snapshot only: it is not a session, permission token or posting authority.
public sealed record OwnerBusinessPreview(
    string InstallationId, long OwnerId, long SecurityRevision, string OwnerName,
    long BusinessId, string BusinessName, string BusinessType, string Currency,
    long LocationId, string LocationName, long SettingsRevision, ShopModules Modules,
    bool InstallationSetupComplete, bool BusinessSetupComplete)
{
    public override string ToString() => $"{BusinessName} (#{BusinessId}) — {LocationName}";
}

public static class OwnerAccess
{
    // Development-only setup preview. A real operational session must separately
    // enforce licence, completed setup and current permission on every operation.
    public static IReadOnlyList<OwnerBusinessPreview> ListBusinesses(
        string path, string username, string password)
        => Read(path, username, password, null, null);

    // Reauthenticate and re-read the exact selected scope rather than trusting UI values.
    public static OwnerBusinessPreview SelectBusiness(
        string path, string username, string password, long businessId, long locationId)
    {
        if (businessId <= 0 || locationId <= 0) throw new ArgumentOutOfRangeException(nameof(businessId));
        return Read(path, username, password, businessId, locationId).Single();
    }

    private static IReadOnlyList<OwnerBusinessPreview> Read(
        string path, string username, string password, long? businessId, long? locationId)
    {
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? owner = CredentialAuthenticator.Authenticate(db, tx, CredentialAuthenticator.UsernameKey(username), password, "Normal");
        if (!owner.HasValue)
        {
            tx.Commit(); // Persist existing failed-attempt throttling.
            throw new UnauthorizedAccessException("Owner access denied.");
        }

        var result = ReadScopes(db, tx, owner.Value, businessId, locationId, null, null);
        tx.Commit();
        if (result.Count == 0) throw new UnauthorizedAccessException("Owner access denied.");
        return result;
    }

    public static OwnerPreviewSession SignIn(string path, string username, string password)
        => SignIn(path, username, password, () => false);

    // Trusted native host only. Public preview entry point cannot enable live posting.
    internal static OwnerPreviewSession SignIn(string path, string username, string password, Func<bool> licenceValid)
    {
        path = Path.GetFullPath(path);
        var rows = Read(path, username, password, null, null);
        return new OwnerPreviewSession(path, rows[0], licenceValid);
    }

    internal static IReadOnlyList<OwnerBusinessPreview> ReadScopes(
        SqliteConnection db, SqliteTransaction tx, long owner, long? businessId, long? locationId,
        string? installationId, long? securityRevision)
        => OwnerScopeRepository.ReadScopes(db, tx, owner, businessId, locationId, installationId, securityRevision);
}
