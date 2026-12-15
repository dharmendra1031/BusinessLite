using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

internal sealed record RestoreFinancialReview(IReadOnlyList<string> ChangedTables, long OpenCashRegisters)
{
    internal bool CanResume => ChangedTables.Count == 0 && OpenCashRegisters == 0;
}

// Conservative V1 gate: no known financial or operational history may be lost.
// Compare actual rows, not just counts or sums. Price-only catalogue rollback
// is allowed after explicit owner review; other master changes require review.
internal static class RestoreFinancialChecks
{
    private static readonly (string Name, string Query)[] Histories =
    [
        ("InstallationSettings", "SELECT * FROM InstallationSettings ORDER BY Id;"),
        ("Users", "SELECT * FROM Users ORDER BY Id;"),
        ("Businesses", "SELECT * FROM Businesses ORDER BY Id;"),
        ("Locations", "SELECT * FROM Locations ORDER BY Id;"),
        ("BusinessUsers", "SELECT * FROM BusinessUsers ORDER BY BusinessId,UserId;"),
        ("UserLocations", "SELECT * FROM UserLocations ORDER BY BusinessId,UserId,LocationId;"),
        ("Units", "SELECT * FROM Units ORDER BY Id;"),
        ("Categories", "SELECT * FROM Categories ORDER BY Id;"),
        ("Products", "SELECT * FROM Products ORDER BY Id;"),
        ("BusinessProducts", """
            SELECT Id,BusinessId,ProductId,CategoryId,DisplayName,SearchKey,SkuKey,TrackStock,Active
            FROM BusinessProducts ORDER BY Id;
            """),
        ("ProductUnits", "SELECT * FROM ProductUnits ORDER BY Id;"),
        ("ProductCodes", "SELECT * FROM ProductCodes ORDER BY Id;"),
        ("Parties", "SELECT * FROM Parties ORDER BY Id;"),
        ("Documents", "SELECT * FROM Documents ORDER BY Id;"),
        ("DocumentLines", "SELECT * FROM DocumentLines ORDER BY Id;"),
        ("DocumentLinks", "SELECT * FROM DocumentLinks ORDER BY Id;"),
        ("DocumentLineLinks", "SELECT * FROM DocumentLineLinks ORDER BY Id;"),
        ("Payments", "SELECT * FROM Payments ORDER BY Id;"),
        ("PaymentAllocations", "SELECT * FROM PaymentAllocations ORDER BY Id;"),
        ("StockBalances", "SELECT * FROM StockBalances ORDER BY BusinessId,LocationId,BusinessProductId,Epoch;"),
        ("StockMovements", "SELECT * FROM StockMovements ORDER BY Id;"),
        ("CashRegisterSessions", "SELECT * FROM CashRegisterSessions ORDER BY Id;"),
        ("CashRegisterMovements", "SELECT * FROM CashRegisterMovements ORDER BY Id;"),
        ("ReceiptProfiles", "SELECT * FROM ReceiptProfiles ORDER BY Id;"),
        ("KhataEntries", "SELECT * FROM KhataEntries ORDER BY Id;")
    ];

    internal static RestoreFinancialReview Compare(string original, string restored)
    {
        using var before = LocalDatabase.Open(original);
        using var after = LocalDatabase.Open(restored);
        using var left = before.BeginTransaction(deferred: true);
        using var right = after.BeginTransaction(deferred: true);
        Validate(before, left);
        Validate(after, right);
        bool leftV10 = DocumentPayable.HasRoundOff(before, left);
        bool rightV10 = DocumentPayable.HasRoundOff(after, right);
        var changes = new List<string>();
        foreach (var (name, query) in Histories)
        {
            const string legacyDocuments = "SELECT *,NULL AS RoundOffPaise FROM Documents ORDER BY Id;";
            string leftQuery = name == "Documents" && !leftV10 && rightV10 ? legacyDocuments : query;
            string rightQuery = name == "Documents" && leftV10 && !rightV10 ? legacyDocuments : query;
            if (!SameRows(before, left, after, right, leftQuery, rightQuery)) changes.Add(name);
        }
        const string imageRows = "SELECT BusinessId,Kind,TargetId,Content FROM MasterImages ORDER BY BusinessId,Kind,TargetId;";
        const string noImages = "SELECT NULL,NULL,NULL,NULL WHERE 0;";
        if (!SameRows(before, left, after, right,
            MasterImageSchemaMigration.IsAvailable(before, left) ? imageRows : noImages,
            MasterImageSchemaMigration.IsAvailable(after, right) ? imageRows : noImages))
            changes.Add("MasterImages");
        using var command = after.CreateCommand();
        command.Transaction = right;
        command.CommandText = "SELECT COUNT(*) FROM CashRegisterSessions WHERE State='Open';";
        long open = Convert.ToInt64(command.ExecuteScalar());
        left.Commit();
        right.Commit();
        return new(changes.AsReadOnly(), open);
    }

    private static bool SameRows(SqliteConnection before, SqliteTransaction left,
        SqliteConnection after, SqliteTransaction right, string leftSql, string rightSql)
    {
        using var a = before.CreateCommand();
        using var b = after.CreateCommand();
        a.Transaction = left;
        b.Transaction = right;
        a.CommandText = leftSql;
        b.CommandText = rightSql;
        using var x = a.ExecuteReader();
        using var y = b.ExecuteReader();
        if (x.FieldCount != y.FieldCount) return false;
        while (x.Read())
        {
            if (!y.Read()) return false;
            for (int i = 0; i < x.FieldCount; i++)
            {
                object first = x.GetValue(i), second = y.GetValue(i);
                if (first is byte[] bytes)
                {
                    if (second is not byte[] other || !bytes.AsSpan().SequenceEqual(other)) return false;
                }
                else if (!Equals(first, second)) return false;
            }
        }
        return !y.Read();
    }

    private static void Validate(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        void Require(string sql, string message)
        {
            cmd.CommandText = sql;
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 0) throw new InvalidDataException(message);
        }
        bool v10 = DocumentPayable.HasRoundOff(db, tx);
        // Use the same sale balance and return/exchange rules as live reports.
        Require($"""
            WITH balances AS MATERIALIZED (
                SELECT {FullSaleReturn.NetTotalFor(v10)} AS Net,
                    COALESCE((SELECT SUM(CASE WHEN p.Direction='OUT' THEN -a.AppliedPaise ELSE a.AppliedPaise END)
                        FROM PaymentAllocations a JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                        WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id),0)+{ExchangeCredit.NetFor(v10)} AS Received,
                    CASE WHEN {FullSaleReturn.InvalidLinksFor(v10)} OR
                        EXISTS(SELECT 1 FROM PaymentAllocations a LEFT JOIN Payments p
                            ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                            WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id AND
                            (p.Id IS NULL OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId
                            OR p.Currency<>d.Currency OR a.AppliedPaise<>p.AmountPaise
                            OR NOT ({CollectionReversal.ValidSalePayment} OR {FullSaleReturn.ValidRefundFor(v10)})
                            OR (SELECT COUNT(*) FROM PaymentAllocations ax WHERE ax.BusinessId=p.BusinessId AND ax.PaymentId=p.Id)<>1))
                        THEN 1 ELSE 0 END AS Invalid
                FROM Documents d WHERE d.Type='Sale' AND d.State='Posted'
            )
            SELECT EXISTS(SELECT 1 FROM balances WHERE Invalid<>0 OR Net<0 OR Received<0 OR Received>Net);
            """, "Sales and refund balances require reconciliation.");
        Require("""
            SELECT EXISTS(SELECT 1 FROM PaymentAllocations a
                JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                JOIN Documents d ON d.BusinessId=a.BusinessId AND d.Id=a.DocumentId
                WHERE d.State<>'Posted' OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId
                    OR p.Currency<>d.Currency OR a.AppliedPaise<>p.AmountPaise)
            OR EXISTS(SELECT 1 FROM Payments p
                WHERE (SELECT COUNT(*) FROM PaymentAllocations a WHERE a.BusinessId=p.BusinessId AND a.PaymentId=p.Id)
                    +(SELECT COUNT(*) FROM KhataEntries k WHERE k.BusinessId=p.BusinessId AND k.PaymentId=p.Id)<>1)
            OR EXISTS(SELECT 1 FROM Documents d WHERE d.Type='PurchaseInvoice' AND d.State='Posted'
                AND (COALESCE((SELECT SUM(a.AppliedPaise) FROM PaymentAllocations a
                    WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id),0)>d.TotalPaise
                    OR EXISTS(SELECT 1 FROM PaymentAllocations a JOIN Payments p
                        ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                        WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id
                        AND (p.Direction<>'OUT' OR p.Purpose NOT IN ('Purchase','SupplierPayment')))))
            OR EXISTS(SELECT 1 FROM KhataEntries k JOIN KhataEntries d ON d.BusinessId=k.BusinessId AND d.Id=k.DebtId
                JOIN Payments p ON p.BusinessId=k.BusinessId AND p.Id=k.PaymentId
                WHERE d.DebtId IS NOT NULL OR p.Direction<>'IN' OR p.Purpose<>'Collection'
                    OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId OR p.Currency<>d.Currency
                    OR p.RequestKey<>k.RequestKey||':khata' OR p.RequestHash<>k.RequestHash)
            OR EXISTS(SELECT 1 FROM KhataEntries d WHERE d.DebtId IS NULL AND
                COALESCE((SELECT SUM(p.AmountPaise) FROM KhataEntries k JOIN Payments p
                    ON p.BusinessId=k.BusinessId AND p.Id=k.PaymentId
                    WHERE k.BusinessId=d.BusinessId AND k.DebtId=d.Id),0)>d.AmountPaise);
            """, "Payment allocation or Khata requires reconciliation.");
        Require("""
            WITH movement AS (
                SELECT ResultBaseTicks,SUM(DeltaBaseTicks) OVER(
                    PARTITION BY BusinessId,LocationId,BusinessProductId,Epoch ORDER BY Id
                    ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS Running
                FROM StockMovements
            ), totals AS (
                SELECT BusinessId,LocationId,BusinessProductId,Epoch,SUM(DeltaBaseTicks) AS Ticks,
                    COUNT(*) AS Movements,COUNT(DeltaValuePaise) AS KnownCosts,SUM(DeltaValuePaise) AS Value
                FROM StockMovements GROUP BY BusinessId,LocationId,BusinessProductId,Epoch
            )
            SELECT EXISTS(SELECT 1 FROM movement WHERE Running<>ResultBaseTicks OR Running<0 OR Running>1000000000000)
            OR EXISTS(SELECT 1 FROM StockBalances b LEFT JOIN totals t
                ON t.BusinessId=b.BusinessId AND t.LocationId=b.LocationId
                    AND t.BusinessProductId=b.BusinessProductId AND t.Epoch=b.Epoch
                WHERE b.BaseTicks<>COALESCE(t.Ticks,0)
                    OR (t.Movements=t.KnownCosts AND b.ValuePaise IS NOT t.Value))
            OR EXISTS(SELECT 1 FROM StockMovements m JOIN DocumentLines l ON l.BusinessId=m.BusinessId AND l.Id=m.SourceLineId
                JOIN Documents d ON d.BusinessId=l.BusinessId AND d.Id=l.DocumentId
                WHERE d.State<>'Posted' OR d.LocationId<>m.LocationId OR l.StockApplicable<>1);
            """, "Stock quantity or known valuation requires reconciliation.");
        Require("""
            SELECT EXISTS(SELECT 1 FROM CashRegisterMovements m JOIN Payments p ON p.BusinessId=m.BusinessId AND p.Id=m.PaymentId
                WHERE m.Kind='Payment' AND (p.Method<>'Cash' OR p.ActorUserId<>m.ActorUserId OR p.CreatedUtc<>m.CreatedUtc
                    OR m.DeltaPaise<>CASE WHEN p.Direction='IN' THEN p.AmountPaise ELSE -p.AmountPaise END))
            OR EXISTS(SELECT 1 FROM CashRegisterSessions s WHERE
                s.OpeningPaise+COALESCE((SELECT SUM(m.DeltaPaise) FROM CashRegisterMovements m
                    WHERE m.BusinessId=s.BusinessId AND m.SessionId=s.Id),0) NOT BETWEEN 0 AND 1000000000000);
            """, "Cash register movements require reconciliation.");
    }
}
