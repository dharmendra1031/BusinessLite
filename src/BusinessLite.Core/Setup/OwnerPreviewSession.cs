using BusinessLite.Core.Database;
using BusinessLite.Core.Security;
using System.Diagnostics;

namespace BusinessLite.Core.Setup;

// In-process, development-only preview and restricted catalogue staging session. Never an operational
// authorization token. No stored password or persisted session.
public sealed partial class OwnerPreviewSession : IDisposable
{
    private readonly string path;
    private readonly string installationId;
    private readonly long ownerId,securityRevision;
    private readonly object gate=new();
    private long lastAccess=Stopwatch.GetTimestamp();
    private bool closed;
    private static readonly TimeSpan IdleLimit=TimeSpan.FromHours(24);

    internal OwnerPreviewSession(string path,OwnerBusinessPreview identity)
    {
        this.path=path;installationId=identity.InstallationId;
        ownerId=identity.OwnerId;securityRevision=identity.SecurityRevision;
    }

    public bool IsExpired
    {
        get { lock(gate) return closed || Stopwatch.GetElapsedTime(lastAccess)>=IdleLimit; }
    }

    public IReadOnlyList<OwnerBusinessPreview> ListBusinesses() => Read(null,null);
    public OwnerBusinessPreview SelectBusiness(long businessId,long locationId)
    {
        if(businessId<=0 || locationId<=0) throw new ArgumentOutOfRangeException(nameof(businessId));
        return Read(businessId,locationId).Single();
    }

    private IReadOnlyList<OwnerBusinessPreview> Read(long? businessId,long? locationId)
    {
        lock(gate)
        {
            if(IsExpired) { closed=true;throw new UnauthorizedAccessException("Owner preview expired."); }
            using var db=LocalDatabase.Open(path);
            using var tx=db.BeginTransaction(deferred:true);
            var rows=OwnerScopeRepository.ReadScopes(db,tx,ownerId,businessId,locationId,installationId,securityRevision);
            tx.Commit();
            if(rows.Count==0)
            {
                closed=true;
                throw new UnauthorizedAccessException("Owner preview access denied.");
            }
            lastAccess=Stopwatch.GetTimestamp();
            return rows;
        }
    }

    public void Dispose() { lock(gate) closed=true; }
}
