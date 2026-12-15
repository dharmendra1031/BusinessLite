using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Parties;

internal sealed record PartyInvoice(long Id, string Type, string Series, long Number, string BusinessDate,
    long TotalPaise, long PaidPaise, string? CreditDueDate)
{
    internal InvoiceBalance Balance => new(TotalPaise, PaidPaise);
}
internal sealed record PartyLedger(long PartyId, string Currency, long ReceivablePaise, long PayablePaise,
    IReadOnlyList<PartyInvoice> Invoices, IReadOnlyList<KhataDebt> KhataDebts);
internal sealed record PartyPaymentReceipt(long PaymentId, long DocumentId, long AmountPaise);

// Internal completed-fixture transaction foundation. Not an operational session
// boundary. Returns and offsets deliberately fail closed until their posting
// and allocation rules are implemented; never report a guessed balance.
internal static class PartyLedgerService
{
    internal static PartyLedger Read(string path, OwnerBusinessPreview identity, long partyId)
    {
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: true);
        var scope = Authorize(db, tx, identity);
        RequireParty(db, tx, scope, partyId);
        var invoices = ReadInvoices(db, tx, scope, partyId, null);
        long receivable = 0, payable = 0;
        foreach (var invoice in invoices)
        {
            if (invoice.Type == "Sale")
                receivable = checked(receivable + invoice.Balance.OutstandingPaise);
            else
                payable = checked(payable + invoice.Balance.OutstandingPaise);
        }
        var khata = KhataService.Read(db, tx, scope, partyId);
        receivable = checked(receivable + khata.Sum(d => d.Outstanding));
        tx.Commit();
        return new(partyId, scope.Currency, receivable, payable, invoices, khata);
    }

    internal static PartyPaymentReceipt Pay(string path, OwnerBusinessPreview identity, long partyId,
        long documentId, string key, long amount, long expectedOutstanding, string method, bool upiConfirmed, bool salesOnly = false)
    {
        if (!Guid.TryParseExact(key, "N", out _) || amount <= 0 || expectedOutstanding < amount ||
            expectedOutstanding > QuantityConversion.MaximumLinePaise ||
            method is not ("Cash" or "UPI") || upiConfirmed != (method == "UPI"))
            throw new ArgumentException("Invalid payment details or confirmation.");
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            identity.BusinessId,
            identity.LocationId,
            identity.OwnerId,
            partyId,
            documentId,
            amount,
            expectedOutstanding,
            method,
            upiConfirmed
        })));
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        var scope = Authorize(db, tx, identity);
        RequireParty(db, tx, scope, partyId);
        if (salesOnly)
        {
            if (!scope.Modules.HasFlag(ShopModules.Billing | ShopModules.CustomerCredit))
                throw new InvalidOperationException("Enable billing and customer credit.");
            if (ReadInvoices(db, tx, scope, partyId, documentId, salesOnly: true).Count != 1)
                throw new InvalidOperationException("Customer sale invoice unavailable.");
        }
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        void Set(string sql, params (string Name, object? Value)[] args)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            foreach (var (name, value) in args)
                cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        Set("""
            SELECT p.Id,p.RequestHash,p.LocationId,p.ActorUserId,p.PartyId,a.DocumentId,p.AmountPaise
            FROM Payments p JOIN PaymentAllocations a ON a.BusinessId=p.BusinessId AND a.PaymentId=p.Id
            WHERE p.BusinessId=$b AND p.RequestKey=$key;
            """, ("$b", scope.BusinessId), ("$key", key + ":ledger"));
        PartyPaymentReceipt? replay = null;
        using (var row = cmd.ExecuteReader())
        {
            if (row.Read())
            {
                if (row.GetString(1) != hash || row.GetInt64(2) != scope.LocationId ||
                    row.GetInt64(3) != scope.OwnerId || row.IsDBNull(4) || row.GetInt64(4) != partyId ||
                    row.GetInt64(5) != documentId || row.GetInt64(6) != amount)
                    throw new InvalidOperationException("Request key belongs to a different payment.");
                replay = new(row.GetInt64(0), documentId, amount);
                if (row.Read()) throw new InvalidOperationException("Payment replay is inconsistent.");
            }
        }
        if (replay is not null)
        {
            tx.Commit();
            return replay;
        }
        if (scope.SettingsRevision != identity.SettingsRevision)
            throw new InvalidOperationException("Business settings changed; refresh the ledger.");
        var invoice = ReadInvoices(db, tx, scope, partyId, documentId, salesOnly: salesOnly).SingleOrDefault()
            ?? throw new InvalidOperationException("Invoice is not available for this party and location.");
        bool sale = invoice.Type == "Sale";
        if (!scope.Modules.HasFlag(sale ? ShopModules.CustomerCredit : ShopModules.SupplierPayables))
            throw new InvalidOperationException("Required credit module is disabled.");
        if (!invoice.Balance.CanCollect(amount, expectedOutstanding))
            throw new InvalidOperationException("Outstanding changed or payment exceeds the balance.");
        string utc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        Set("""
            INSERT INTO Payments(BusinessId,LocationId,PartyId,Direction,Method,Purpose,AmountPaise,
                Currency,CreatedUtc,ActorUserId,RequestKey,RequestHash)
            VALUES($b,$l,$p,$direction,$method,$purpose,$amount,$currency,$utc,$actor,$key,$hash)
            RETURNING Id;
            """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", partyId),
            ("$direction", sale ? "IN" : "OUT"), ("$method", method),
            ("$purpose", sale ? "Collection" : "SupplierPayment"), ("$amount", amount),
            ("$currency", scope.Currency), ("$utc", utc), ("$actor", scope.OwnerId),
            ("$key", key + ":ledger"), ("$hash", hash));
        long paymentId = Convert.ToInt64(cmd.ExecuteScalar());
        CashRegisterPosting.RecordPayment(db, tx, scope, paymentId);
        Set("""
            INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise)
            VALUES($b,$pay,$doc,$currency,$amount);
            """, ("$b", scope.BusinessId), ("$pay", paymentId), ("$doc", documentId),
            ("$currency", scope.Currency), ("$amount", amount));
        cmd.ExecuteNonQuery();
        Set("""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$actor,$action,'Payment',$utc,$summary);
            """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId),
            ("$action", sale ? "CollectCredit" : "PaySupplier"), ("$utc", utc),
            ("$summary", "Payment #" + paymentId + " invoice #" + documentId));
        cmd.ExecuteNonQuery();
        tx.Commit();
        return new(paymentId, documentId, amount);
    }

    private static OwnerBusinessPreview Authorize(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview identity)
    {
        var scope = OwnerScopeRepository.ReadScopes(db, tx, identity.OwnerId, identity.BusinessId,
            identity.LocationId, identity.InstallationId, identity.SecurityRevision).SingleOrDefault()
            ?? throw new UnauthorizedAccessException("Party ledger access denied.");
        if (!scope.InstallationSetupComplete || !scope.BusinessSetupComplete)
            throw new InvalidOperationException("Complete setup before using the ledger.");
        return scope;
    }

    private static void RequireParty(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope, long id)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM Parties WHERE BusinessId=$b AND Id=$p);";
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", id);
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 1)
            throw new ArgumentException("Party is not available in this business.");
        // Inactive contacts may settle historical obligations; never grant new credit here.
    }

    internal static IReadOnlyList<PartyInvoice> ReadInvoices(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long party, long? document, bool allLocations = false, bool salesOnly = false)
    {
        var invoices = new List<PartyInvoice>();
        VisitInvoices(db, tx, scope, party, document, (_, invoice) => invoices.Add(invoice), allLocations, salesOnly);
        return invoices.AsReadOnly();
    }

    // Both individual ledgers and the bulk report share identical financial validation.
    // A null party means named invoices in the selected location, never anonymous sales.
    internal static void VisitInvoices(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long? party, long? document, Action<long, PartyInvoice> visit, bool allLocations = false, bool salesOnly = false)
    {
        string partyFilter = party.HasValue ? "d.PartyId=$p" : "d.PartyId IS NOT NULL";
        string locationFilter = allLocations ? "1=1" : "d.LocationId=$l";
        // Individual statements are chronological; bulk totals do not need sorting.
        string ordering = party.HasValue ? "ORDER BY d.BusinessDate,d.Id" : "";
        bool v10 = DocumentPayable.HasRoundOff(db, tx);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT d.Id,d.Type,d.Series,d.Number,d.BusinessDate,{FullSaleReturn.NetTotalFor(v10)},
                COALESCE(SUM(CASE WHEN d.Type='Sale' AND p.Direction='OUT' THEN -a.AppliedPaise ELSE a.AppliedPaise END),0)+CASE WHEN d.Type='Sale' THEN {ExchangeCredit.NetFor(v10)} ELSE 0 END,
                MAX(CASE WHEN a.Id IS NOT NULL AND
                    (p.Id IS NULL OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId OR
                    p.Currency<>d.Currency OR a.AppliedPaise<>p.AmountPaise OR
                    (SELECT COUNT(*) FROM PaymentAllocations ax WHERE ax.BusinessId=p.BusinessId AND ax.PaymentId=p.Id)<>1 OR
                    (d.Type='Sale' AND NOT ({CollectionReversal.ValidSalePayment} OR {FullSaleReturn.ValidRefundFor(v10)})) OR
                    (d.Type='PurchaseInvoice' AND (p.Direction<>'OUT' OR p.Purpose NOT IN ('Purchase','SupplierPayment'))))
                    THEN 1 ELSE 0 END),
                {FullSaleReturn.InvalidLinksFor(v10)},
                d.Currency,d.CreditDueDate,d.PartyId
            FROM Documents d
            LEFT JOIN PaymentAllocations a ON a.BusinessId=d.BusinessId AND a.DocumentId=d.Id
            LEFT JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
            WHERE d.BusinessId=$b AND {locationFilter} AND {partyFilter} AND d.State='Posted'
                AND d.Type IN ('Sale','PurchaseInvoice') AND ($sales=0 OR d.Type='Sale') AND ($doc IS NULL OR d.Id=$doc)
            GROUP BY d.Id {ordering};
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        if (!allLocations) cmd.Parameters.AddWithValue("$l", scope.LocationId);
        if (party.HasValue) cmd.Parameters.AddWithValue("$p", party.Value);
        cmd.Parameters.AddWithValue("$doc", (object?)document ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sales", salesOnly ? 1 : 0);
        using var row = cmd.ExecuteReader();
        while (row.Read())
        {
            var item = new PartyInvoice(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetInt64(3),
                row.GetString(4), row.GetInt64(5), row.GetInt64(6), row.IsDBNull(10) ? null : row.GetString(10));
            if (row.GetInt64(7) != 0 || row.GetInt64(8) != 0 || row.GetString(9) != scope.Currency || !item.Balance.IsValid)
                throw new InvalidOperationException("Invoice history requires reconciliation before settlement.");
            visit(row.GetInt64(11), item);
        }
    }
}
