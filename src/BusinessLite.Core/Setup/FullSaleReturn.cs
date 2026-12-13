using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

// Only a complete sale return is recognized in this batch. Unrecognized links
// continue to fail closed. The original invoice and receipt remain immutable.
internal static class FullSaleReturn
{
    private const string MatchingReturn = """
        FROM DocumentLinks l JOIN Documents r ON r.BusinessId=l.BusinessId AND r.Id=l.FromDocumentId
        WHERE l.BusinessId=d.BusinessId AND l.ToDocumentId=d.Id AND l.Kind='ReturnAgainstInvoice'
            AND r.Type='SaleReturn' AND r.State='Posted' AND r.LocationId=d.LocationId
            AND r.Currency=d.Currency AND r.PartyId IS d.PartyId
            AND r.TotalPaise=d.TotalPaise AND r.SubtotalPaise=d.SubtotalPaise AND r.DiscountPaise=d.DiscountPaise
            AND r.RequestKey='full-return:'||d.Id
        """;
    internal const string Returned = "EXISTS(SELECT 1 " + MatchingReturn + ")";
    internal const string NetTotal = "(CASE WHEN d.Type='Sale' AND " + Returned + " THEN 0 ELSE d.TotalPaise END)";
    internal const string InvalidLinks = """
        ((SELECT COUNT(*) FROM DocumentLinks l WHERE l.BusinessId=d.BusinessId
            AND (l.FromDocumentId=d.Id OR l.ToDocumentId=d.Id)
            AND l.Kind IN ('ReturnAgainstInvoice','CreditOffset','Exchange','Reversal'))
        <> CASE WHEN d.Type='Sale' AND
        """ + " " + Returned + " THEN 1 ELSE 0 END)";
    internal const string ValidRefund = """
        (p.Direction='OUT' AND p.Purpose='SaleRefund' AND EXISTS(SELECT 1
        """ + " " + MatchingReturn + " AND p.RequestKey='return-refund:'||r.Id||':'||p.Method))";
}

public sealed partial class OwnerPreviewSession
{
    internal long ReturnFullSale(OwnerBusinessPreview expected, long documentId, long expectedCash, long expectedUpi, string reason)
    {
        reason = reason.Trim();
        if (documentId <= 0 || expectedCash < 0 || expectedUpi < 0 || reason.Length is < 1 or > 200)
            throw new ArgumentException("Select an invoice and enter a return reason.");
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.SalesReturn);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: false);
            var current = OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
                installationId, securityRevision).SingleOrDefault() ?? throw new UnauthorizedAccessException("Return access denied.");
            if (!current.InstallationSetupComplete || !current.BusinessSetupComplete ||
                !current.Modules.HasFlag(ShopModules.Billing | ShopModules.SalesReturn) ||
                current.SettingsRevision != scope.SettingsRevision)
                throw new InvalidOperationException("Business settings changed.");
            var settlement = ReadOrderPaymentHistoryCore(db, tx, current, documentId);
            if (settlement.Returned) throw new InvalidOperationException("Invoice already returned. Review history.");
            if (settlement.Entries.Where(x => x.Method == "Cash").Sum(x => x.Amount) != expectedCash ||
                settlement.Entries.Where(x => x.Method == "UPI").Sum(x => x.Amount) != expectedUpi ||
                checked(expectedCash + expectedUpi) != settlement.Received)
                throw new InvalidOperationException("Refund amount changed. Reopen invoice.");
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
                SELECT Id,BusinessProductId,BaseQuantityTicks,NetPaise,GrossPaise,StockApplicable,CostPaise
                FROM DocumentLines WHERE BusinessId=$b AND DocumentId=$doc ORDER BY LineNo;
                """, ("$b", scope.BusinessId), ("$doc", documentId));
            var lines = new List<(long Id, long Product, long Ticks, long Net, long Gross, bool Tracked, long? Cost)>();
            using (var row = cmd.ExecuteReader())
                while (row.Read())
                    lines.Add((row.GetInt64(0), row.GetInt64(1), row.GetInt64(2), row.GetInt64(3), row.GetInt64(4),
                        row.GetInt64(5) != 0, row.IsDBNull(6) ? null : row.GetInt64(6)));
            if (lines.Count is < 1 or > 200 || lines.Sum(x => x.Net) != settlement.Total || lines.Sum(x => x.Gross) != subtotal ||
                subtotal - discount != settlement.Total || tracked != lines.Any(x => x.Tracked) ||
                (tracked && !current.Modules.HasFlag(ShopModules.Inventory)))
                throw new InvalidOperationException("Original lines require reconciliation.");
            DateTime now = DateTime.UtcNow;
            string utc = now.ToString("O", CultureInfo.InvariantCulture);
            string date = BusinessDate.FromUtc(now, BusinessDate.ReadTimeZone(db, tx, scope.BusinessId))
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string key = "full-return:" + documentId.ToString(CultureInfo.InvariantCulture);
            string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                documentId,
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
                    $actor,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId,PartyNameSnapshot,InventoryTracked
                FROM Documents WHERE BusinessId=$b AND Id=$doc RETURNING Id;
                """, ("$b", scope.BusinessId), ("$doc", documentId), ("$date", date), ("$utc", utc), ("$actor", scope.OwnerId));
            long returned = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Return creation failed."));
            foreach (var line in lines)
            {
                Set("""
                    INSERT INTO DocumentLines(BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,ProductNameSnapshot,
                        UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,RatePaise,
                        GrossPaise,DiscountPaise,NetPaise,CostPaise,StockApplicable)
                    SELECT BusinessId,$return,LineNo,BusinessProductId,ProductUnitId,ProductNameSnapshot,
                        UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,RatePaise,
                        GrossPaise,DiscountPaise,NetPaise,CostPaise,StockApplicable
                    FROM DocumentLines WHERE BusinessId=$b AND Id=$line RETURNING Id;
                    """, ("$return", returned), ("$b", scope.BusinessId), ("$line", line.Id));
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
                        if (!row.Read() || row.GetInt64(1) != -line.Ticks ||
                            (row.IsDBNull(2) ? (long?)null : row.GetInt64(2)) != -line.Cost)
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
            var after = ReadOrderPaymentHistoryCore(db, tx, current, documentId);
            if (!after.Returned || after.Total != 0 || after.Received != 0)
                throw new InvalidOperationException("Return settlement did not reconcile.");
            Set("""
                INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
                VALUES($b,$actor,'PostSaleReturn','Document',$utc,$summary);
                """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId), ("$utc", utc),
                ("$summary", $"Return #{returned}; original invoice #{documentId}; {reason}"));
            cmd.ExecuteNonQuery();
            tx.Commit();
            return returned;
        }
    }
}
