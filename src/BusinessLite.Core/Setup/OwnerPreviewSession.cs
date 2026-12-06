using System.Diagnostics;
using BusinessLite.Core.Database;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

// Development-only preview session. Never an operational authorization token.
public sealed partial class OwnerPreviewSession : IDisposable
{
    private static readonly TimeSpan IdleLimit = TimeSpan.FromHours(24);

    private readonly string path;
    private readonly string installationId;
    private readonly long ownerId;
    private readonly long securityRevision;
    private readonly object gate = new();
    private readonly Func<bool> licenceValid;

    private long lastAccess = Stopwatch.GetTimestamp();
    private bool closed;

    internal OwnerPreviewSession(string path, OwnerBusinessPreview identity, Func<bool>? licenceValid = null)
    {
        this.path = path;
        this.licenceValid = licenceValid ?? (() => false);
        installationId = identity.InstallationId;
        ownerId = identity.OwnerId;
        securityRevision = identity.SecurityRevision;
    }

    public bool IsExpired
    {
        get
        {
            lock (gate)
                return IsExpiredUnsafe();
        }
    }

    private bool IsExpiredUnsafe() =>
        closed || Stopwatch.GetElapsedTime(lastAccess) >= IdleLimit;

    // Caller must hold gate. Expired sessions cannot become active again.
    private void RequireActiveSession()
    {
        if (!IsExpiredUnsafe())
            return;

        closed = true;
        throw new UnauthorizedAccessException("Owner preview expired.");
    }

    public IReadOnlyList<OwnerBusinessPreview> ListBusinesses() => Read(null, null);

    public OwnerBusinessPreview SelectBusiness(long businessId, long locationId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(businessId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(locationId);
        return Read(businessId, locationId).Single();
    }

    private IReadOnlyList<OwnerBusinessPreview> Read(long? businessId, long? locationId)
    {
        lock (gate)
        {
            RequireActiveSession();
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            var rows = OwnerScopeRepository.ReadScopes(db, tx, ownerId, businessId,
                locationId, installationId, securityRevision);
            tx.Commit();

            if (rows.Count == 0)
            {
                closed = true;
                throw new UnauthorizedAccessException("Owner preview access denied.");
            }

            lastAccess = Stopwatch.GetTimestamp();
            return rows;
        }
    }

    public void Dispose()
    {
        lock (gate)
            closed = true;
    }
}
