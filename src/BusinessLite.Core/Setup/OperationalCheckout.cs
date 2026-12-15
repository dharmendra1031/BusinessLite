using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record PendingSale(string Key, SaleReceipt? Receipt);

public sealed partial class OwnerPreviewSession
{
    // Only the trusted native host supplies the real licence validator. The public
    // preview login has no posting authority. No licence or login secret is journaled.
    internal PendingSale? ResolvePendingSale(OwnerBusinessPreview expected)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected);
            string marker = SaleMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            return ReadPending(scope, marker);
        }
    }

    internal PendingSale PostOperationalSale(OwnerBusinessPreview expected, IReadOnlyList<PosPreviewLine> lines,
        long total, long cash, long upi, long tender, bool confirmed, long? customerId = null, DateOnly? dueDate = null, bool rejectPending = false)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected);
            string marker = SaleMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadPending(scope, marker) is { } pending)
            {
                if (rejectPending)
                    throw new InvalidOperationException("Resolve the existing checkout before posting or printing another invoice.");
                return pending;
            }
            // Fail known cart validation before reserving a request. The writer
            // repeats these checks atomically; a late failure leaves the marker.
            bool roundCash = scope.Currency == "INR" && upi == 0 && !confirmed && !dueDate.HasValue;
            ValidatePosPreviewCheckout(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
                lines, total, cash, upi, tender, confirmed, customerId, dueDate, roundCash);
            string key = Guid.NewGuid().ToString("N");
            WritePendingMarker(marker, key);
            if (!licenceValid()) throw new UnauthorizedAccessException("A valid licence is required.");
            var receipt = SaleWriter.Post(path, scope, key, lines, total, cash, upi, tender, confirmed, customerId, dueDate, roundCash);
            lastAccess = System.Diagnostics.Stopwatch.GetTimestamp();
            return new(key, receipt);
        }
    }

    internal void AcknowledgePendingSale(OwnerBusinessPreview expected, PendingSale outcome)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected);
            string marker = SaleMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadPending(scope, marker) != outcome)
                throw new InvalidOperationException("Pending checkout changed; resolve it again.");
            File.Delete(marker);
        }
    }

    private OwnerBusinessPreview OperationalScope(OwnerBusinessPreview expected, ShopModules required = ShopModules.Billing)
    {
        RequireActiveSession();
        if (expected.InstallationId != installationId || expected.OwnerId != ownerId ||
            expected.SecurityRevision != securityRevision || !licenceValid())
            throw new UnauthorizedAccessException("Current owner and valid licence required.");
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: true);
        var scope = OwnerScopeRepository.ReadScopes(db, tx, ownerId, expected.BusinessId,
            expected.LocationId, installationId, securityRevision).SingleOrDefault()
            ?? throw new UnauthorizedAccessException("Business access denied.");
        if (!scope.InstallationSetupComplete || !scope.BusinessSetupComplete ||
            !scope.Modules.HasFlag(required))
            throw new InvalidOperationException("Complete setup and enable the required module first.");
        if (scope.SettingsRevision != expected.SettingsRevision)
            throw new InvalidOperationException("Business settings changed; reopen checkout.");
        tx.Commit();
        lastAccess = System.Diagnostics.Stopwatch.GetTimestamp();
        return scope;
    }

    private string SaleMarker(OwnerBusinessPreview scope) =>
        path + $".pending-sale-{scope.InstallationId}-{scope.BusinessId}-{scope.LocationId}-{scope.OwnerId}";

    private static FileStream LockSaleMarker(string marker) =>
        new(marker + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    // Call while holding the operation's marker lock, before posting its document.
    private static void WritePendingMarker(string marker, string key)
    {
        using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(System.Text.Encoding.ASCII.GetBytes(key));
        file.Flush(true);
    }

    private PendingSale? ReadPending(OwnerBusinessPreview scope, string marker, string documentType = "Sale")
    {
        if (!File.Exists(marker)) return null;
        string key = File.ReadAllText(marker);
        if (!Guid.TryParseExact(key, "N", out _))
            throw new InvalidOperationException("Pending checkout marker is damaged; reconciliation required.");
        using var db = LocalDatabase.Open(path);
        // A writer cannot still be in flight for this marker: the native host
        // holds the same file lock, and the read takes SQLite's writer reservation.
        using var tx = db.BeginTransaction(deferred: false);
        if (OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
            installationId, securityRevision).Count != 1)
            throw new UnauthorizedAccessException("Business access denied.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        bool v10 = DocumentPayable.HasRoundOff(db, tx);
        cmd.CommandText = $"""
            SELECT Id,Series,Number,{DocumentPayable.Sql("d", v10)},Type,State,LocationId,ActorUserId
            FROM Documents d WHERE BusinessId=$b AND RequestKey=$key;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$key", key);
        SaleReceipt? receipt = null;
        using (var row = cmd.ExecuteReader())
        {
            if (row.Read())
            {
                if (row.GetString(4) != documentType || row.GetString(5) != "Posted" ||
                    row.GetInt64(6) != scope.LocationId || row.GetInt64(7) != scope.OwnerId)
                    throw new InvalidOperationException("Pending checkout needs reconciliation.");
                receipt = new(row.GetInt64(0), row.GetString(1), row.GetInt64(2), row.GetInt64(3));
            }
        }
        tx.Commit();
        return new(key, receipt);
    }
}
