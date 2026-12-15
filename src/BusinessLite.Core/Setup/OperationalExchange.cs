using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record ExchangeReceipt(long ReturnId, SaleReceipt Replacement, ExchangeSettlement Settlement);

public sealed partial class OwnerPreviewSession
{
    // Reuse the durable checkout marker so a crash after exchange posting is
    // recovered as its replacement invoice, never as another financial posting.
    internal ExchangeReceipt PostOperationalExchange(OwnerBusinessPreview expected, string key, long documentId,
        int? lineNumber, long? quantity, long? priorQuantity, long expectedNet, long expectedReceived,
        IReadOnlyList<PosPreviewLine> replacements, long replacementTotal, long cash, long upi,
        bool upiConfirmed, string reason)
    {
        if (!Guid.TryParseExact(key, "N", out _)) throw new ArgumentException("Invalid exchange request.");
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.SalesReturn);
            string marker = SaleMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadPending(scope, marker) is not null)
                throw new InvalidOperationException("Resolve the pending POS checkout before exchanging items.");
            WritePendingMarker(marker, key);
            return PostExchange(scope, key, documentId, lineNumber, quantity, priorQuantity, expectedNet,
                expectedReceived, replacements, replacementTotal, cash, upi, upiConfirmed, reason);
        }
    }

    // First production posting boundary: one selected original line (or all remaining
    // items), one replacement cart, fully settled replacement. No fabricated payments.
    internal ExchangeReceipt PostExchange(OwnerBusinessPreview expected, string key, long documentId,
        int? lineNumber, long? quantity, long? priorQuantity, long expectedNet, long expectedReceived,
        IReadOnlyList<PosPreviewLine> replacements, long replacementTotal, long cash, long upi,
        bool upiConfirmed, string reason)
    {
        if (!Guid.TryParseExact(key, "N", out _) || cash < 0 || upi < 0 || replacementTotal <= 0)
            throw new ArgumentException("Invalid exchange request.");
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.SalesReturn);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: false);
            var before = ReadOrderPaymentHistoryCore(db, tx, scope, documentId);
            if (before.Returned || before.HasExchange || before.Total != expectedNet || before.Received != expectedReceived)
                throw new InvalidOperationException("Invoice changed or has an existing exchange. Review history.");
            long value = before.Total;
            if (lineNumber.HasValue)
            {
                var line = before.ReturnQuantities.SingleOrDefault(x => x.Number == lineNumber.Value)
                    ?? throw new ArgumentException("Select an original item.");
                if (priorQuantity != line.Returned)
                    throw new InvalidOperationException("Return quantity changed.");
                value = before.QuoteReturnPayable(line.Quote(quantity ?? line.Remaining).Net);
            }
            else if (quantity.HasValue || priorQuantity.HasValue)
                throw new ArgumentException("Select an item before specifying quantity.");
            var quote = ExchangeSettlement.Calculate(before.Total, before.Received, value, replacementTotal);
            if (checked(cash + upi) != quote.AmountToCollect || upiConfirmed != (upi > 0))
                throw new ArgumentException("Confirm only the additional amount due.");
            long cashRefund = Math.Min(quote.AmountToRefund, before.Entries.Where(x => x.Method == "Cash").Sum(x => x.Amount));
            long upiRefund = quote.AmountToRefund - cashRefund;
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT PartyId FROM Documents WHERE BusinessId=$b AND LocationId=$l AND Id=$doc;";
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$doc", documentId);
            object? partyValue = cmd.ExecuteScalar();
            long? party = partyValue is long id ? id : null;
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$b AND RequestKey=$key);";
            cmd.Parameters.AddWithValue("$key", key);
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                throw new InvalidOperationException("Exchange request already used; review order history.");
            long returnId = ReturnSaleInTransaction(db, tx, scope, documentId, cashRefund, upiRefund, reason,
                lineNumber, expectedNet, expectedReceived, quantity, priorQuantity, quote.CreditToReplacement);
            var replacement = SaleWriter.PostInTransaction(db, tx, scope, key, replacements, replacementTotal,
                cash, upi, cash, upiConfirmed, party, exchangeCredit: quote.CreditToReplacement);
            cmd.Parameters.Clear();
            cmd.CommandText = """
                INSERT INTO DocumentLinks(BusinessId,FromDocumentId,ToDocumentId,Kind)
                VALUES($b,$r,$n,'Exchange');
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$r", returnId);
            cmd.Parameters.AddWithValue("$n", replacement.Id);
            cmd.ExecuteNonQuery();
            if (quote.CreditToReplacement > 0)
            {
                cmd.CommandText = """
                    INSERT INTO DocumentLinks(BusinessId,FromDocumentId,ToDocumentId,Kind,AppliedPaise)
                    VALUES($b,$r,$n,'CreditOffset',$credit);
                    """;
                cmd.Parameters.AddWithValue("$credit", quote.CreditToReplacement);
                cmd.ExecuteNonQuery();
            }
            var oldAfter = ReadOrderPaymentHistoryCore(db, tx, scope, documentId);
            var newAfter = ReadOrderPaymentHistoryCore(db, tx, scope, replacement.Id);
            if (!oldAfter.HasExchange || !newAfter.HasExchange || oldAfter.Total != before.Total - value ||
                oldAfter.Received != before.Received - quote.AmountToRefund - quote.CreditToReplacement ||
                newAfter.Total != replacementTotal || newAfter.Outstanding != 0)
                throw new InvalidOperationException("Exchange settlement did not reconcile.");
            if (!licenceValid()) throw new UnauthorizedAccessException("A valid licence is required.");
            tx.Commit();
            return new(returnId, replacement, quote);
        }
    }
}
