using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

// Return documents contain original invoice line snapshots with allocated quantities and amounts.
// Validate the linked line quantities and monetary snapshots before using their totals.
internal static class FullSaleReturn
{
    private const string MatchingReturn = """
        FROM DocumentLinks l JOIN Documents r ON r.BusinessId=l.BusinessId AND r.Id=l.FromDocumentId
        WHERE l.BusinessId=d.BusinessId AND l.ToDocumentId=d.Id AND l.Kind='ReturnAgainstInvoice'
            AND r.Type='SaleReturn' AND r.State='Posted' AND r.LocationId=d.LocationId
            AND r.Currency=d.Currency AND r.PartyId IS d.PartyId
            AND (r.RequestKey='full-return:'||d.Id OR r.RequestKey LIKE 'line-return:'||d.Id||':%')
            AND EXISTS(SELECT 1 FROM DocumentLines rl WHERE rl.BusinessId=r.BusinessId AND rl.DocumentId=r.Id)
            AND r.TotalPaise=(SELECT SUM(rl.NetPaise) FROM DocumentLines rl WHERE rl.BusinessId=r.BusinessId AND rl.DocumentId=r.Id)
            AND r.SubtotalPaise=(SELECT SUM(rl.GrossPaise) FROM DocumentLines rl WHERE rl.BusinessId=r.BusinessId AND rl.DocumentId=r.Id)
            AND NOT EXISTS(SELECT 1 FROM DocumentLines rl WHERE rl.BusinessId=r.BusinessId AND rl.DocumentId=r.Id
                AND NOT EXISTS(SELECT 1 FROM DocumentLineLinks ll JOIN DocumentLines ol
                    ON ol.BusinessId=ll.BusinessId AND ol.Id=ll.ToLineId
                    WHERE ll.BusinessId=rl.BusinessId AND ll.FromLineId=rl.Id AND ll.Kind='ReturnAgainstInvoice'
                        AND ol.DocumentId=d.Id AND ol.LineNo=rl.LineNo AND ol.BusinessProductId=rl.BusinessProductId
                        AND ol.ProductUnitId=rl.ProductUnitId AND rl.QuantityTicks<=ol.QuantityTicks
                        AND rl.BaseQuantityTicks<=ol.BaseQuantityTicks AND rl.NetPaise<=ol.NetPaise AND rl.GrossPaise<=ol.GrossPaise
                        AND (rl.CostPaise<=ol.CostPaise OR (rl.CostPaise IS NULL AND ol.CostPaise IS NULL))
                        AND ol.StockApplicable=rl.StockApplicable AND ol.RatePaise=rl.RatePaise
                        AND ol.ConversionNumerator=rl.ConversionNumerator AND ol.ConversionDenominator=rl.ConversionDenominator
                        AND ll.AppliedBaseTicks=rl.BaseQuantityTicks AND ll.AppliedPaise=rl.NetPaise
                        AND (SELECT SUM(q.QuantityTicks) FROM DocumentLineLinks lx JOIN DocumentLines q
                            ON q.BusinessId=lx.BusinessId AND q.Id=lx.FromLineId
                            WHERE lx.BusinessId=ol.BusinessId AND lx.ToLineId=ol.Id AND lx.Kind='ReturnAgainstInvoice')<=ol.QuantityTicks
                        AND (SELECT SUM(lx.AppliedBaseTicks) FROM DocumentLineLinks lx WHERE lx.BusinessId=ol.BusinessId
                            AND lx.ToLineId=ol.Id AND lx.Kind='ReturnAgainstInvoice')<=ol.BaseQuantityTicks
                        AND (SELECT SUM(lx.AppliedPaise) FROM DocumentLineLinks lx WHERE lx.BusinessId=ol.BusinessId
                            AND lx.ToLineId=ol.Id AND lx.Kind='ReturnAgainstInvoice')<=ol.NetPaise
                        AND (SELECT COUNT(*) FROM DocumentLineLinks lx WHERE lx.BusinessId=rl.BusinessId
                            AND lx.FromLineId=rl.Id AND lx.Kind='ReturnAgainstInvoice')=1))
        """;
    internal const string NetTotal = "(CASE WHEN d.Type='Sale' THEN d.TotalPaise-COALESCE((SELECT SUM(r.TotalPaise) " + MatchingReturn + "),0) ELSE d.TotalPaise END)";

    // Return adjustment is the difference between two rounded cumulative amounts.
    // Prior raw value comes from immutable linked return documents, not a new ledger.
    private const string PriorRaw = """
        COALESCE((SELECT SUM(pr.TotalPaise) FROM DocumentLinks pl
            JOIN Documents pr ON pr.BusinessId=pl.BusinessId AND pr.Id=pl.FromDocumentId
            WHERE pl.BusinessId=d.BusinessId AND pl.ToDocumentId=d.Id
                AND pl.Kind='ReturnAgainstInvoice' AND pr.Type='SaleReturn'
                AND pr.State='Posted' AND pr.Id<r.Id),0)
        """;
    private static readonly string RoundedMatchingReturn = MatchingReturn + """
        AND ((d.RoundOffPaise IS NULL AND r.RoundOffPaise IS NULL)
             OR (d.RoundOffPaise IS NOT NULL AND r.RoundOffPaise IS NOT NULL
        """ + " AND " + DocumentPayable.Sql("r", true) +
        "=((" + PriorRaw + "+r.TotalPaise+50)/100)*100-((" + PriorRaw + "+50)/100)*100)) ";

    internal static string NetTotalFor(bool v10) => !v10 ? NetTotal :
        "(CASE WHEN d.Type='Sale' THEN " + DocumentPayable.Sql("d", true) +
        "-COALESCE((SELECT SUM(" + DocumentPayable.Sql("r", true) + ") " +
        RoundedMatchingReturn + "),0) ELSE " + DocumentPayable.Sql("d", true) + " END)";
    internal static string InvalidLinksFor(bool v10) => !v10 ? InvalidLinks :
        InvalidLinks.Replace(MatchingReturn, RoundedMatchingReturn, StringComparison.Ordinal)
            .Replace(ExchangeCredit.IncomingLinkCount, ExchangeCredit.IncomingLinkCountFor(true), StringComparison.Ordinal);
    internal static string ValidRefundFor(bool v10) => !v10 ? ValidRefund :
        ValidRefund.Replace(MatchingReturn, RoundedMatchingReturn, StringComparison.Ordinal);
    internal const string Returned = """
        (EXISTS(SELECT 1 FROM DocumentLines ol WHERE ol.BusinessId=d.BusinessId AND ol.DocumentId=d.Id)
        AND NOT EXISTS(SELECT 1 FROM DocumentLines ol WHERE ol.BusinessId=d.BusinessId AND ol.DocumentId=d.Id
            AND COALESCE((SELECT SUM(ll.AppliedBaseTicks) FROM DocumentLineLinks ll WHERE ll.BusinessId=ol.BusinessId
                AND ll.ToLineId=ol.Id AND ll.Kind='ReturnAgainstInvoice'),0)<>ol.BaseQuantityTicks))
        """;
    internal const string InvalidLinks = """
        ((SELECT COUNT(*) FROM DocumentLinks l WHERE l.BusinessId=d.BusinessId
            AND (l.FromDocumentId=d.Id OR l.ToDocumentId=d.Id)
            AND l.Kind IN ('ReturnAgainstInvoice','CreditOffset','Exchange','Reversal'))
        <> CASE WHEN d.Type='Sale' THEN (SELECT COUNT(*)
        """ + " " + MatchingReturn + ")+" + ExchangeCredit.IncomingLinkCount + " ELSE 0 END)";
    internal const string ValidRefund = """
        (p.Direction='OUT' AND p.Purpose='SaleRefund' AND EXISTS(SELECT 1
        """ + " " + MatchingReturn + " AND p.RequestKey='return-refund:'||r.Id||':'||p.Method))";
}

public sealed partial class OwnerPreviewSession
{
    internal long ReturnFullSale(OwnerBusinessPreview expected, long documentId, long expectedCash, long expectedUpi, string reason, int? lineNumber = null, long? expectedNet = null, long? expectedReceived = null, long? quantityTicks = null, long? expectedReturnedTicks = null)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.SalesReturn);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: false);
            long returned = ReturnSaleInTransaction(db, tx, scope, documentId, expectedCash, expectedUpi, reason,
                lineNumber, expectedNet, expectedReceived, quantityTicks, expectedReturnedTicks);
            tx.Commit();
            return returned;
        }
    }

    // Same posting rules as a standalone return. The caller owns the immediate
    // transaction; never commit or acknowledge an external refund inside this helper.
    internal static long ReturnSaleInTransaction(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long documentId, long expectedCash, long expectedUpi, string reason, int? lineNumber = null,
        long? expectedNet = null, long? expectedReceived = null, long? quantityTicks = null, long? expectedReturnedTicks = null, long exchangeCredit = 0)
    {
        reason = reason.Trim();
        if (documentId <= 0 || lineNumber is <= 0 || quantityTicks is <= 0 ||
            (quantityTicks.HasValue && (!lineNumber.HasValue || !expectedReturnedTicks.HasValue)) ||
            expectedCash < 0 || expectedUpi < 0 || reason.Length is < 1 or > 200)
            throw new ArgumentException("Select an invoice and enter a return reason.");
        var current = OwnerScopeRepository.ReadScopes(db, tx, scope.OwnerId, scope.BusinessId, scope.LocationId,
            scope.InstallationId, scope.SecurityRevision).SingleOrDefault() ?? throw new UnauthorizedAccessException("Return access denied.");
        if (!current.InstallationSetupComplete || !current.BusinessSetupComplete ||
            !current.Modules.HasFlag(ShopModules.Billing | ShopModules.SalesReturn) ||
            current.SettingsRevision != scope.SettingsRevision)
            throw new InvalidOperationException("Business settings changed.");
        var settlement = ReadOrderPaymentHistoryCore(db, tx, current, documentId);
        if (settlement.HasExchange)
            throw new InvalidOperationException("Further product returns on an exchanged invoice require separate exchange reconciliation.");
        if (settlement.Returned) throw new InvalidOperationException("Invoice already returned. Review history.");
        if ((expectedNet.HasValue && expectedNet != settlement.Total) || (expectedReceived.HasValue && expectedReceived != settlement.Received))
            throw new InvalidOperationException("Invoice balance changed. Reopen invoice.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        void Set(string sql, params (string Name, object? Value)[] values)
        {
            cmd.CommandText = sql;
            cmd.Parameters.Clear();
            foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        Set("""
            SELECT PartyId,SubtotalPaise,DiscountPaise,InventoryTracked FROM Documents
            WHERE BusinessId=$b AND LocationId=$l AND Id=$doc AND Type='Sale' AND State='Posted';
            """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$doc", documentId));
        long? party;
        long subtotal, discount;
        bool tracked;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidOperationException("Original invoice unavailable.");
            party = row.IsDBNull(0) ? null : row.GetInt64(0);
            subtotal = row.GetInt64(1);
            discount = row.GetInt64(2);
            tracked = row.GetInt64(3) != 0;
        }
        Set("""
            SELECT ol.Id,ol.BusinessProductId,ol.BaseQuantityTicks,ol.NetPaise,ol.GrossPaise,ol.StockApplicable,ol.CostPaise,ol.LineNo
            FROM DocumentLines ol WHERE ol.BusinessId=$b AND ol.DocumentId=$doc ORDER BY ol.LineNo;
            """, ("$b", scope.BusinessId), ("$doc", documentId));
        var originals = new List<(long Id, long Product, long Ticks, long Net, long Gross, bool Tracked, long? Cost, int Number)>();
        using (var row = cmd.ExecuteReader())
            while (row.Read())
                originals.Add((row.GetInt64(0), row.GetInt64(1), row.GetInt64(2), row.GetInt64(3), row.GetInt64(4),
                    row.GetInt64(5) != 0, row.IsDBNull(6) ? null : row.GetInt64(6), row.GetInt32(7)));
        if (originals.Count is < 1 or > 200 || originals.Sum(x => x.Net) != subtotal - discount ||
            originals.Sum(x => x.Gross) != subtotal || tracked != originals.Any(x => x.Tracked))
            throw new InvalidOperationException("Original lines require reconciliation.");
        var lines = new List<(long Id, long Product, long Ticks, long Net, long Gross, bool Tracked, long? Cost, int Number,
            long Quantity, long OriginalTicks, long? OriginalCost, long PriorQuantity)>();
        foreach (var original in originals)
        {
            var state = settlement.ReturnQuantities.Single(x => x.Number == original.Number);
            if (state.Remaining == 0 || (lineNumber.HasValue && original.Number != lineNumber.Value)) continue;
            if (expectedReturnedTicks.HasValue && expectedReturnedTicks.Value != state.Returned)
                throw new InvalidOperationException("Returned quantity changed. Reopen invoice.");
            long quantity = quantityTicks ?? state.Remaining;
            var part = state.Quote(quantity);
            long? cost = original.Cost.HasValue ? ReturnQuantityState.Portion(original.Cost.Value, state.Original, state.Returned, quantity) : null;
            lines.Add((original.Id, original.Product, part.BaseTicks, part.Net, part.Gross, original.Tracked, cost,
                original.Number, quantity, original.Ticks, original.Cost, state.Returned));
        }
        if (lines.Count == 0) throw new InvalidOperationException("Selected item has already been returned.");
        if (settlement.QuoteReturnPayable(settlement.RawRemaining) != settlement.Total)
            throw new InvalidOperationException("Return value requires reconciliation.");
        if (lines.Any(x => x.Tracked) && !current.Modules.HasFlag(ShopModules.Inventory))
            throw new InvalidOperationException("Enable inventory before returning tracked goods.");
        long returnRaw = lines.Sum(x => x.Net);
        long returnValue = settlement.QuoteReturnPayable(returnRaw);
        long returnGross = lines.Sum(x => x.Gross);
        long refundable = Math.Max(0, returnValue - settlement.Outstanding);
        if (exchangeCredit < 0 || exchangeCredit > refundable) throw new ArgumentException("Invalid exchange credit.");
        long refund = refundable - exchangeCredit;
        long cashAvailable = settlement.Entries.Where(x => x.Method == "Cash").Sum(x => x.Amount);
        long upiAvailable = settlement.Entries.Where(x => x.Method == "UPI").Sum(x => x.Amount);
        long cashRefund = Math.Min(cashAvailable, refund);
        if (cashAvailable < 0 || upiAvailable < 0 || expectedCash != cashRefund ||
            expectedUpi != refund - cashRefund || expectedUpi > upiAvailable)
            throw new InvalidOperationException("Refund amount changed. Reopen invoice.");
        DateTime now = DateTime.UtcNow;
        string utc = now.ToString("O", CultureInfo.InvariantCulture);
        string date = BusinessDate.FromUtc(now, BusinessDate.ReadTimeZone(db, tx, scope.BusinessId))
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string key = lineNumber.HasValue
            ? "line-return:" + documentId.ToString(CultureInfo.InvariantCulture) + ":" + lineNumber.Value.ToString(CultureInfo.InvariantCulture) + ":" + lines.Single().PriorQuantity.ToString(CultureInfo.InvariantCulture)
            : "full-return:" + documentId.ToString(CultureInfo.InvariantCulture);
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            documentId,
            lineNumber,
            quantityTicks,
            expectedReturnedTicks,
            expectedCash,
            expectedUpi,
            reason
        })));
        Set("""
            INSERT INTO NumberSequences(BusinessId,Type,Series,NextNumber) VALUES($b,'SaleReturn','R',1)
            ON CONFLICT(BusinessId,Type,Series) DO NOTHING;
            """, ("$b", scope.BusinessId));
        cmd.ExecuteNonQuery();
        Set("""
            UPDATE NumberSequences SET NextNumber=NextNumber+1
            WHERE BusinessId=$b AND Type='SaleReturn' AND Series='R' AND NextNumber<1000000000000 RETURNING NextNumber-1;
            """, ("$b", scope.BusinessId));
        long number = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Return sequence unavailable."));
        Set("""
            INSERT INTO Documents(BusinessId,LocationId,Type,State,Series,PartyId,Currency,BusinessDate,CreatedUtc,
                ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId,PartyNameSnapshot,InventoryTracked)
            SELECT BusinessId,LocationId,'SaleReturn','Draft','R',PartyId,Currency,$date,$utc,
                $actor,$gross,$discount,$net,ReceiptProfileId,PartyNameSnapshot,$tracked
            FROM Documents WHERE BusinessId=$b AND Id=$doc RETURNING Id;
            """, ("$b", scope.BusinessId), ("$doc", documentId), ("$date", date), ("$utc", utc), ("$actor", scope.OwnerId),
            ("$gross", returnGross), ("$discount", returnGross - returnRaw), ("$net", returnRaw), ("$tracked", lines.Any(x => x.Tracked) ? 1 : 0));
        long returned = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Return creation failed."));
        if (settlement.RoundedCash)
        {
            Set("""
                UPDATE Documents SET RoundOffPaise=$round WHERE BusinessId=$b AND Id=$return AND State='Draft';
                """, ("$round", returnValue - returnRaw), ("$b", scope.BusinessId), ("$return", returned));
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Return round-off snapshot failed.");
        }
        foreach (var line in lines)
        {
            Set("""
                INSERT INTO DocumentLines(BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,ProductNameSnapshot,
                    UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,RatePaise,
                    GrossPaise,DiscountPaise,NetPaise,CostPaise,StockApplicable)
                SELECT BusinessId,$return,LineNo,BusinessProductId,ProductUnitId,ProductNameSnapshot,
                    UnitCodeSnapshot,$quantity,$base,ConversionNumerator,ConversionDenominator,RatePaise,
                    $gross,$discount,$net,$cost,StockApplicable
                FROM DocumentLines WHERE BusinessId=$b AND Id=$line RETURNING Id;
                """, ("$return", returned), ("$b", scope.BusinessId), ("$line", line.Id),
                ("$quantity", line.Quantity), ("$base", line.Ticks), ("$gross", line.Gross),
                ("$discount", line.Gross - line.Net), ("$net", line.Net), ("$cost", line.Cost));
            long newLine = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Return line failed."));
            Set("""
                INSERT INTO DocumentLineLinks(BusinessId,FromLineId,ToLineId,Kind,AppliedBaseTicks,AppliedPaise)
                VALUES($b,$new,$old,'ReturnAgainstInvoice',$ticks,$net);
                """, ("$b", scope.BusinessId), ("$new", newLine), ("$old", line.Id), ("$ticks", line.Ticks), ("$net", line.Net));
            cmd.ExecuteNonQuery();
            if (line.Tracked)
            {
                Set("""
                    SELECT Epoch,DeltaBaseTicks,DeltaValuePaise FROM StockMovements
                    WHERE BusinessId=$b AND LocationId=$l AND BusinessProductId=$p AND SourceLineId=$line AND Leg='Sale';
                    """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", line.Product), ("$line", line.Id));
                long epoch;
                using (var row = cmd.ExecuteReader())
                {
                    if (!row.Read() || row.GetInt64(1) != -line.OriginalTicks ||
                        (row.IsDBNull(2) ? (long?)null : row.GetInt64(2)) != -line.OriginalCost)
                        throw new InvalidOperationException("Original stock movement requires reconciliation.");
                    epoch = row.GetInt64(0);
                }
                var balance = IncomingStockPosting.Load(db, tx, current, line.Product, false);
                if (balance.Epoch != epoch) throw new InvalidOperationException("Stock epoch changed.");
                IncomingStockPosting.Add(db, tx, current, balance, newLine, line.Ticks, line.Cost, "Return", utc);
            }
        }
        Set("""
            UPDATE Documents SET State='Posted',Number=$number,PostedUtc=$utc,RequestKey=$key,RequestHash=$hash
            WHERE BusinessId=$b AND Id=$return AND State='Draft';
            """, ("$b", scope.BusinessId), ("$return", returned), ("$number", number), ("$utc", utc), ("$key", key), ("$hash", hash));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Return posting failed.");
        Set("""
            INSERT INTO DocumentLinks(BusinessId,FromDocumentId,ToDocumentId,Kind)
            VALUES($b,$return,$doc,'ReturnAgainstInvoice');
            """, ("$b", scope.BusinessId), ("$return", returned), ("$doc", documentId));
        cmd.ExecuteNonQuery();
        void Refund(string method, long amount)
        {
            if (amount == 0) return;
            Set("""
                INSERT INTO Payments(BusinessId,LocationId,PartyId,Direction,Method,Purpose,AmountPaise,Currency,
                    CreatedUtc,ActorUserId,RequestKey,RequestHash)
                VALUES($b,$l,$p,'OUT',$method,'SaleRefund',$amount,$currency,$utc,$actor,$key,$hash) RETURNING Id;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", party), ("$method", method),
                ("$amount", amount), ("$currency", scope.Currency), ("$utc", utc), ("$actor", scope.OwnerId),
                ("$key", "return-refund:" + returned.ToString(CultureInfo.InvariantCulture) + ":" + method), ("$hash", hash));
            long payment = Convert.ToInt64(cmd.ExecuteScalar());
            CashRegisterPosting.RecordPayment(db, tx, current, payment);
            Set("""
                INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise)
                VALUES($b,$pay,$doc,$currency,$amount);
                """, ("$b", scope.BusinessId), ("$pay", payment), ("$doc", documentId),
                ("$currency", scope.Currency), ("$amount", amount));
            cmd.ExecuteNonQuery();
        }
        Refund("Cash", expectedCash);
        Refund("UPI", expectedUpi);
        if (exchangeCredit == 0)
        {
            var after = ReadOrderPaymentHistoryCore(db, tx, current, documentId);
            if (after.Total != settlement.Total - returnValue || after.Received != settlement.Received - refund ||
                lines.Any(x => after.ReturnQuantities.Single(q => q.Number == x.Number).Returned != x.PriorQuantity + x.Quantity))
                throw new InvalidOperationException("Return settlement did not reconcile.");
        }
        Set("""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$actor,'PostSaleReturn','Document',$utc,$summary);
            """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId), ("$utc", utc),
            ("$summary", $"Return #{returned}; original invoice #{documentId}; {reason}"));
        cmd.ExecuteNonQuery();
        return returned;
    }
}
