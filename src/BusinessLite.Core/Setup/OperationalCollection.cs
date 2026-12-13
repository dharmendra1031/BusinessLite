using BusinessLite.Core.Database;
using BusinessLite.Core.Parties;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

internal sealed record OrderCollectionState(long DocumentId, long PartyId, string Number, long Total, long Received, string Currency)
{
    public long Balance => Total - Received;
}
public sealed partial class OwnerPreviewSession
{
    internal OrderCollectionState ReadOrderCollection(OwnerBusinessPreview expected, long documentId)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.CustomerCredit);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            var current = OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
                installationId, securityRevision).SingleOrDefault()
                ?? throw new UnauthorizedAccessException("Collection access denied.");
            if (current.SettingsRevision != scope.SettingsRevision || !current.Modules.HasFlag(ShopModules.Billing | ShopModules.CustomerCredit)
                || !current.InstallationSetupComplete || !current.BusinessSetupComplete)
                throw new InvalidOperationException("Business settings changed; reopen orders.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT PartyId FROM Documents WHERE BusinessId=$b AND LocationId=$l
                    AND Id=$doc AND Type='Sale' AND State='Posted' AND PartyId IS NOT NULL;
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$doc", documentId);
            long party = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Select a named customer invoice."));
            var invoice = PartyLedgerService.ReadInvoices(db, tx, current, party, documentId, salesOnly: true).SingleOrDefault()
                ?? throw new InvalidOperationException("Customer invoice unavailable.");
            tx.Commit();
            return new(documentId, party, invoice.Series + "-" + invoice.Number, invoice.TotalPaise, invoice.PaidPaise, current.Currency);
        }
    }

    internal PartyPaymentReceipt CollectOrderPayment(OwnerBusinessPreview expected, long partyId, long documentId,
        string key, long amount, long expectedOutstanding, string method, bool upiConfirmed)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.CustomerCredit);
            return PartyLedgerService.Pay(path, scope, partyId, documentId, key, amount, expectedOutstanding,
                method, upiConfirmed, salesOnly: true);
        }
    }
}
