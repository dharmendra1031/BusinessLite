using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record OrderPaymentEntry(long Id, string CreatedUtc, string Method, string Purpose, long Amount, bool Reversed);
internal sealed record OrderPaymentHistory(long Total, long Received, IReadOnlyList<OrderPaymentEntry> Entries, bool Returned, IReadOnlyList<int> ReturnedLines)
{
    public long Outstanding => Total - Received;
    public string PaymentStatus => Returned ? "Returned" : new InvoiceBalance(Total, Received).PaymentStatus;
}

public sealed partial class OwnerPreviewSession
{
    internal OrderPaymentHistory ReadOrderPaymentHistory(OwnerBusinessPreview expected, long documentId)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            var current = OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
                installationId, securityRevision).SingleOrDefault()
                ?? throw new UnauthorizedAccessException("Order access denied.");
            if (current.SettingsRevision != scope.SettingsRevision || !current.Modules.HasFlag(ShopModules.Billing)
                || !current.InstallationSetupComplete || !current.BusinessSetupComplete)
                throw new InvalidOperationException("Business settings changed; reopen orders.");
            var result = ReadOrderPaymentHistoryCore(db, tx, current, documentId);
            tx.Commit();
            return result;
        }
    }

    private static OrderPaymentHistory ReadOrderPaymentHistoryCore(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long documentId)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$doc", documentId);
        cmd.CommandText = $"""
            SELECT {FullSaleReturn.NetTotal},d.Currency,{FullSaleReturn.InvalidLinks},{FullSaleReturn.Returned}
            FROM Documents d WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Id=$doc
                AND d.Type='Sale' AND d.State='Posted';
            """;
        long total;
        bool returned;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidOperationException("Posted sale unavailable in this location.");
            if (row.GetString(1) != scope.Currency || row.GetInt64(2) != 0)
                throw new InvalidOperationException("Order requires financial reconciliation.");
            total = row.GetInt64(0);
            returned = row.GetInt64(3) != 0;
        }
        cmd.CommandText = $"""
            SELECT p.Id,p.CreatedUtc,p.Method,CASE WHEN p.RequestKey LIKE 'return-refund:%' THEN 'ReturnRefund' ELSE p.Purpose END,
                CASE WHEN p.Direction='OUT' THEN -a.AppliedPaise ELSE a.AppliedPaise END,
                CASE WHEN p.Id IS NULL OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId
                    OR p.Currency<>d.Currency OR p.AmountPaise<>a.AppliedPaise
                    OR NOT ({CollectionReversal.ValidSalePayment} OR {FullSaleReturn.ValidRefund})
                    OR (SELECT COUNT(*) FROM PaymentAllocations ax WHERE ax.BusinessId=p.BusinessId AND ax.PaymentId=p.Id)<>1
                    THEN 1 ELSE 0 END,
                EXISTS(SELECT 1 FROM Payments r WHERE r.BusinessId=p.BusinessId AND r.RequestKey='collection-reversal:'||p.Id)
            FROM Documents d JOIN PaymentAllocations a ON a.BusinessId=d.BusinessId AND a.DocumentId=d.Id
            LEFT JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
            WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Id=$doc
            ORDER BY p.Id;
            """;
        var entries = new List<OrderPaymentEntry>();
        long received = 0;
        using (var row = cmd.ExecuteReader())
        {
            while (row.Read())
            {
                if (row.GetInt64(5) != 0)
                    throw new InvalidOperationException("Payment allocation requires reconciliation.");
                var entry = new OrderPaymentEntry(row.GetInt64(0), row.GetString(1), row.GetString(2),
                    row.GetString(3), row.GetInt64(4), row.GetInt64(6) != 0);
                received = checked(received + entry.Amount);
                entries.Add(entry);
            }
        }
        if (!new InvoiceBalance(total, received).IsValid)
            throw new InvalidOperationException("Payment balance requires reconciliation.");
        cmd.CommandText = """
            SELECT ol.LineNo FROM DocumentLines ol WHERE ol.BusinessId=$b AND ol.DocumentId=$doc
                AND EXISTS(SELECT 1 FROM DocumentLineLinks ll WHERE ll.BusinessId=ol.BusinessId
                    AND ll.ToLineId=ol.Id AND ll.Kind='ReturnAgainstInvoice') ORDER BY ol.LineNo;
            """;
        var returnedLines = new List<int>();
        using (var row = cmd.ExecuteReader())
            while (row.Read()) returnedLines.Add(row.GetInt32(0));
        return new(total, received, entries.AsReadOnly(), returned, returnedLines.AsReadOnly());
    }
}
