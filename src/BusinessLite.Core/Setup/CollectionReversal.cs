using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Parties;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

// Schema v9 already supports outgoing sale refunds and immutable allocations.
// Reserve this exact key namespace for full collection corrections only.
// All balance readers validate the referenced original before subtracting it.
internal static class CollectionReversal
{
    internal const string Prefix = "collection-reversal:";
    internal const string ValidSalePayment = """
        ((p.Direction='IN' AND p.Purpose IN ('Sale','Collection')) OR
         (p.Direction='OUT' AND p.Purpose='SaleRefund' AND d.PartyId IS NOT NULL AND EXISTS(
            SELECT 1 FROM Payments original JOIN PaymentAllocations oa
                ON oa.BusinessId=original.BusinessId AND oa.PaymentId=original.Id
            WHERE original.BusinessId=p.BusinessId AND original.Id<p.Id
                AND p.RequestKey='collection-reversal:'||original.Id
                AND original.Direction='IN' AND original.Purpose='Collection'
                AND original.PartyId=p.PartyId AND original.LocationId=p.LocationId
                AND original.Currency=p.Currency AND original.Method=p.Method
                AND original.AmountPaise=p.AmountPaise AND oa.AppliedPaise=p.AmountPaise
                AND oa.DocumentId=a.DocumentId
                AND (SELECT COUNT(*) FROM PaymentAllocations ox
                    WHERE ox.BusinessId=original.BusinessId AND ox.PaymentId=original.Id)=1)))
        """;
}

public sealed partial class OwnerPreviewSession
{
    internal long ReverseOrderCollection(OwnerBusinessPreview expected, long documentId, long paymentId,
        long expectedOutstanding, string reason)
    {
        reason = reason.Trim();
        if (documentId <= 0 || paymentId <= 0 || expectedOutstanding < 0 || reason.Length is < 1 or > 200)
            throw new ArgumentException("Select a collection and enter a correction reason.");
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.CustomerCredit);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: false);
            var current = OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
                installationId, securityRevision).SingleOrDefault()
                ?? throw new UnauthorizedAccessException("Payment correction access denied.");
            if (!current.InstallationSetupComplete || !current.BusinessSetupComplete ||
                current.SettingsRevision != scope.SettingsRevision ||
                !current.Modules.HasFlag(ShopModules.Billing | ShopModules.CustomerCredit))
                throw new InvalidOperationException("Business settings changed. Reopen the order.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            void Set(string sql, params (string Name, object Value)[] values)
            {
                cmd.CommandText = sql;
                cmd.Parameters.Clear();
                foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value);
            }
            Set("""
                SELECT p.PartyId,p.Method,p.AmountPaise
                FROM Payments p JOIN PaymentAllocations a ON a.BusinessId=p.BusinessId AND a.PaymentId=p.Id
                JOIN Documents d ON d.BusinessId=a.BusinessId AND d.Id=a.DocumentId
                WHERE p.BusinessId=$b AND p.LocationId=$l AND p.Id=$pay AND a.DocumentId=$doc
                    AND d.LocationId=$l AND d.Type='Sale' AND d.State='Posted'
                    AND p.Direction='IN' AND p.Purpose='Collection' AND p.PartyId IS NOT NULL
                    AND p.PartyId=d.PartyId AND p.Currency=d.Currency AND p.Currency=$currency
                    AND p.AmountPaise=a.AppliedPaise;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$pay", paymentId),
                ("$doc", documentId), ("$currency", scope.Currency));
            long party, amount;
            string method;
            using (var row = cmd.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidOperationException("Only an allocated customer collection can be reversed.");
                party = row.GetInt64(0); method = row.GetString(1); amount = row.GetInt64(2);
            }
            string key = CollectionReversal.Prefix + paymentId.ToString(CultureInfo.InvariantCulture);
            Set("SELECT EXISTS(SELECT 1 FROM Payments WHERE BusinessId=$b AND RequestKey=$key);",
                ("$b", scope.BusinessId), ("$key", key));
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                throw new InvalidOperationException("This collection has already been reversed. Refresh payment history.");
            Set("""
                SELECT EXISTS(SELECT 1 FROM DocumentLinks WHERE BusinessId=$b AND ToDocumentId=$doc AND Kind='ReturnAgainstInvoice');
                """, ("$b", scope.BusinessId), ("$doc", documentId));
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                throw new InvalidOperationException("Collection correction after a product return is not supported.");
            var invoice = PartyLedgerService.ReadInvoices(db, tx, current, party, documentId, salesOnly: true).Single();
            if (invoice.Balance.OutstandingPaise != expectedOutstanding || invoice.PaidPaise < amount)
                throw new InvalidOperationException("Invoice balance changed. Reopen the order.");
            string utc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                scope.BusinessId,
                scope.LocationId,
                scope.OwnerId,
                documentId,
                paymentId,
                party,
                method,
                amount,
                reason
            })));
            Set("""
                INSERT INTO Payments(BusinessId,LocationId,PartyId,Direction,Method,Purpose,AmountPaise,
                    Currency,CreatedUtc,ActorUserId,RequestKey,RequestHash)
                VALUES($b,$l,$p,'OUT',$method,'SaleRefund',$amount,$currency,$utc,$actor,$key,$hash) RETURNING Id;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", party), ("$method", method),
                ("$amount", amount), ("$currency", scope.Currency), ("$utc", utc), ("$actor", scope.OwnerId),
                ("$key", key), ("$hash", hash));
            long reversed = Convert.ToInt64(cmd.ExecuteScalar());
            CashRegisterPosting.RecordPayment(db, tx, current, reversed);
            Set("""
                INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise)
                VALUES($b,$pay,$doc,$currency,$amount);
                """, ("$b", scope.BusinessId), ("$pay", reversed), ("$doc", documentId),
                ("$currency", scope.Currency), ("$amount", amount));
            cmd.ExecuteNonQuery();
            Set("""
                INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
                VALUES($b,$actor,'ReverseCollection','Payment',$utc,$summary);
                """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId), ("$utc", utc),
                ("$summary", $"Collection #{paymentId}; correction #{reversed}; invoice #{documentId}; {reason}"));
            cmd.ExecuteNonQuery();
            tx.Commit();
            return reversed;
        }
    }
}
