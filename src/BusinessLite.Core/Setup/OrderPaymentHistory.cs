using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record OrderPaymentEntry(long Id, string CreatedUtc, string Method, string Purpose, long Amount, bool Reversed);
internal sealed record OrderPaymentHistory(long Total, long Received, IReadOnlyList<OrderPaymentEntry> Entries, bool Returned, IReadOnlyList<int> ReturnedLines, IReadOnlyList<ReturnQuantityState> ReturnQuantities, bool HasExchange, bool RoundedCash = false)
{
    public long RawRemaining => ReturnQuantities.Sum(x => x.RemainingNet);
    public long QuoteReturnPayable(long rawAmount)
    {
        long original = ReturnQuantities.Sum(x => x.Net);
        return CashRoundOff.ReturnPayable(original, original - RawRemaining, rawAmount, RoundedCash);
    }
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

    internal static OrderPaymentHistory ReadOrderPaymentHistoryCore(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long documentId)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$doc", documentId);
        bool v10 = DocumentPayable.HasRoundOff(db, tx);
        string roundedPolicy = v10 ? "d.RoundOffPaise IS NOT NULL" : "0";
        cmd.CommandText = $"""
            SELECT {FullSaleReturn.NetTotalFor(v10)},d.Currency,{FullSaleReturn.InvalidLinksFor(v10)},{FullSaleReturn.Returned},
                {ExchangeCredit.IncomingFor(v10)},{ExchangeCredit.OutgoingFor(v10)},{ExchangeCredit.HasExchangeFor(v10)}, {roundedPolicy}
            FROM Documents d WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Id=$doc
                AND d.Type='Sale' AND d.State='Posted';
            """;
        long total;
        bool returned, hasExchange, roundedCash;
        long incoming, outgoing;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidOperationException("Posted sale unavailable in this location.");
            if (row.GetString(1) != scope.Currency || row.GetInt64(2) != 0)
                throw new InvalidOperationException("Order requires financial reconciliation.");
            total = row.GetInt64(0);
            returned = row.GetInt64(3) != 0;
            incoming = row.GetInt64(4);
            outgoing = row.GetInt64(5);
            hasExchange = row.GetInt64(6) != 0;
            roundedCash = row.GetInt64(7) != 0;
        }
        cmd.CommandText = $"""
            SELECT p.Id,p.CreatedUtc,p.Method,CASE WHEN p.RequestKey LIKE 'return-refund:%' THEN 'ReturnRefund' ELSE p.Purpose END,
                CASE WHEN p.Direction='OUT' THEN -a.AppliedPaise ELSE a.AppliedPaise END,
                CASE WHEN p.Id IS NULL OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId
                    OR p.Currency<>d.Currency OR p.AmountPaise<>a.AppliedPaise
                    OR NOT ({CollectionReversal.ValidSalePayment} OR {FullSaleReturn.ValidRefundFor(v10)})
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
        if (incoming > 0) entries.Add(new(0, "", "Credit", "ExchangeCredit", incoming, false));
        if (outgoing > 0) entries.Add(new(0, "", "Credit", "ExchangeCredit", -outgoing, false));
        received = checked(received + incoming - outgoing);
        if (!new InvoiceBalance(total, received).IsValid)
            throw new InvalidOperationException("Payment balance requires reconciliation.");
        cmd.CommandText = """
            SELECT ol.LineNo,ol.QuantityTicks,ol.BaseQuantityTicks,ol.NetPaise,ol.GrossPaise,u.TicksPerUnit,
                COALESCE(SUM(rl.QuantityTicks),0),COALESCE(SUM(ll.AppliedBaseTicks),0),COALESCE(SUM(ll.AppliedPaise),0),
                COALESCE(SUM(rl.GrossPaise),0),ol.CostPaise,SUM(rl.CostPaise)
            FROM DocumentLines ol JOIN ProductUnits pu ON pu.BusinessId=ol.BusinessId
                AND pu.BusinessProductId=ol.BusinessProductId AND pu.Id=ol.ProductUnitId
            JOIN Units u ON u.Id=pu.UnitId
            LEFT JOIN DocumentLineLinks ll ON ll.BusinessId=ol.BusinessId AND ll.ToLineId=ol.Id AND ll.Kind='ReturnAgainstInvoice'
            LEFT JOIN DocumentLines rl ON rl.BusinessId=ll.BusinessId AND rl.Id=ll.FromLineId
            WHERE ol.BusinessId=$b AND ol.DocumentId=$doc GROUP BY ol.Id ORDER BY ol.LineNo;
            """;
        var quantities = new List<ReturnQuantityState>();
        using (var row = cmd.ExecuteReader())
        {
            while (row.Read())
            {
                var q = new ReturnQuantityState(row.GetInt32(0), row.GetInt64(1), row.GetInt64(2), row.GetInt64(3),
                    row.GetInt64(4), row.GetInt32(5), row.GetInt64(6));
                if (q.Returned < 0 || q.Returned > q.Original ||
                    q.CumulativeBase(q.Returned) != row.GetInt64(7) ||
                    ReturnQuantityState.Portion(q.Net, q.Original, 0, q.Returned) != row.GetInt64(8) ||
                    ReturnQuantityState.Portion(q.Gross, q.Original, 0, q.Returned) != row.GetInt64(9) ||
                    (!row.IsDBNull(10) && ReturnQuantityState.Portion(row.GetInt64(10), q.Original, 0, q.Returned) !=
                        (row.IsDBNull(11) ? 0 : row.GetInt64(11))))
                    throw new InvalidOperationException("Returned quantities or value require reconciliation.");
                quantities.Add(q);
            }
        }
        long originalRaw = quantities.Sum(x => x.Net);
        long remainingRaw = quantities.Sum(x => x.RemainingNet);
        long expectedTotal = CashRoundOff.ReturnPayable(originalRaw, originalRaw - remainingRaw, remainingRaw, roundedCash);
        if (quantities.Count == 0 || expectedTotal != total ||
            returned != quantities.All(x => x.Remaining == 0))
            throw new InvalidOperationException("Return balance requires reconciliation.");
        var returnedLines = quantities.Where(x => x.Remaining == 0).Select(x => x.Number).ToArray();
        return new(total, received, entries.AsReadOnly(), returned, returnedLines, quantities.AsReadOnly(), hasExchange, roundedCash);
    }
}
