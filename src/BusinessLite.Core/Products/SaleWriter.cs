using BusinessLite.Core.Parties;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Security;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

internal sealed record SaleReceipt(long Id, string Series, long Number, long TotalPaise);

// Internal transaction foundation. Not exposed through the preview session or UI.
// A future operational entry point must enforce signed licence and live session
// authorization before calling this writer. Tests use a disposable completed fixture.
internal static class SaleWriter
{
    internal static SaleReceipt Post(string path, OwnerBusinessPreview identity, string requestKey,
        IReadOnlyList<PosPreviewLine> lines, long expectedTotal, long cash, long upi, long tender, bool upiConfirmed, long? customerId = null, DateOnly? dueDate = null, bool roundCash = false)
    {
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        if (roundCash && !DocumentPayable.HasRoundOff(db, tx))
            RoundOffSchemaMigration.Apply(db, tx);
        var receipt = PostInTransaction(db, tx, identity, requestKey, lines, expectedTotal, cash, upi, tender, upiConfirmed,
            customerId, dueDate, roundCash: roundCash);
        tx.Commit();
        return receipt;
    }

    // Caller owns the immediate transaction and must enforce operational licence/session authorization.
    internal static SaleReceipt PostInTransaction(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview identity,
        string requestKey, IReadOnlyList<PosPreviewLine> lines, long expectedTotal, long cash, long upi, long tender,
        bool upiConfirmed, long? customerId = null, DateOnly? dueDate = null, long exchangeCredit = 0, bool roundCash = false)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count is < 1 or > 200 || !Guid.TryParseExact(requestKey, "N", out _))
            throw new ArgumentException("A valid sale request identity and 1–200 lines are required.");
        // Rounding is only valid after the atomic schema upgrade.
        if (roundCash)
        {
            using var version = db.CreateCommand();
            version.Transaction = tx;
            version.CommandText = "PRAGMA user_version;";
            if (Convert.ToInt64(version.ExecuteScalar()) is not (10 or 11))
                throw new InvalidOperationException("Cash round-off requires the V10 schema.");
        }
        var snapshot = lines.ToArray();
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            identity.BusinessId,
            identity.LocationId,
            identity.OwnerId,
            identity.SettingsRevision,
            expectedTotal,
            cash,
            upi,
            tender,
            upiConfirmed,
            Lines = snapshot
        })));
        if (roundCash)
            hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hash + ":cash-roundoff-v1")));
        if (exchangeCredit != 0)
            hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hash + ":exchange:" +
                exchangeCredit.ToString(CultureInfo.InvariantCulture))));
        if (customerId.HasValue)
            hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hash + ":customer:" +
                customerId.Value.ToString(CultureInfo.InvariantCulture))));
        if (dueDate.HasValue)
            hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hash + ":due:" +
                dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        var scope = OwnerScopeRepository.ReadScopes(db, tx, identity.OwnerId, identity.BusinessId,
            identity.LocationId, identity.InstallationId, identity.SecurityRevision).SingleOrDefault()
            ?? throw new UnauthorizedAccessException("Owner sale scope denied.");
        if (roundCash && (scope.Currency != "INR" || dueDate.HasValue || exchangeCredit != 0 || upi != 0 || upiConfirmed))
            throw new ArgumentException("Cash round-off requires an INR full-cash sale.");
        if (!scope.InstallationSetupComplete || !scope.BusinessSetupComplete)
            throw new InvalidOperationException("Complete installation and business setup first.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;

        void Set(string sql, params (string Name, object? Value)[] parameters)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            foreach (var (name, value) in parameters)
                cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        Set("""
            SELECT Id,Series,Number,TotalPaise,RequestHash,LocationId,ActorUserId,Type,State
            FROM Documents WHERE BusinessId=$b AND RequestKey=$key;
            """, ("$b", scope.BusinessId), ("$key", requestKey));
        SaleReceipt? replay = null;
        using (var row = cmd.ExecuteReader())
        {
            if (row.Read())
            {
                if (row.GetString(4) != hash || row.GetInt64(5) != scope.LocationId ||
                    row.GetInt64(6) != scope.OwnerId || row.GetString(7) != "Sale" || row.GetString(8) != "Posted")
                    throw new InvalidOperationException("Request identity belongs to a different sale.");
                replay = new(row.GetInt64(0), row.GetString(1), row.GetInt64(2),
                    CashRoundOff.SalePayable(row.GetInt64(3), scope.Currency, roundCash));
            }
        }
        if (replay is not null) return replay;

        if (!scope.Modules.HasFlag(ShopModules.Billing))
            throw new InvalidOperationException("Billing is disabled for this business.");
        if (scope.SettingsRevision != identity.SettingsRevision)
            throw new InvalidOperationException("Business settings changed; reload.");
        var payment = ProductRepository.ValidatePosPreviewCheckout(db, tx, scope, snapshot,
            expectedTotal, cash, upi, tender, upiConfirmed, credit: dueDate.HasValue, exchangeCredit: exchangeCredit, roundCash: roundCash);
        string? customer = null;
        if (customerId.HasValue)
        {
            if (!scope.Modules.HasFlag(ShopModules.Customer))
                throw new InvalidOperationException("Customer module is disabled.");
            Set("SELECT Name FROM Parties WHERE BusinessId=$b AND Id=$p AND Active=1 AND Role IN ('Customer','Both');",
                ("$b", scope.BusinessId), ("$p", customerId));
            customer = cmd.ExecuteScalar() as string ?? throw new ArgumentException("Select an active customer.");
        }
        var stock = SaleStockPosting.Prepare(db, tx, scope, snapshot);

        string zone = BusinessDate.ReadTimeZone(db, tx, scope.BusinessId);
        DateTime now = DateTime.UtcNow;
        string utc = now.ToString("O", CultureInfo.InvariantCulture);
        var businessDay = BusinessDate.FromUtc(now, zone);
        string date = businessDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (dueDate.HasValue)
            CustomerCreditPolicy.Validate(db, tx, scope, customerId, payment.OutstandingPaise, businessDay, dueDate.Value);
        Set("SELECT Id FROM ReceiptProfiles WHERE BusinessId=$b ORDER BY Version DESC LIMIT 1;",
            ("$b", scope.BusinessId));
        long profile = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Receipt profile unavailable."));
        Set("""
            UPDATE NumberSequences SET NextNumber=NextNumber+1
            WHERE BusinessId=$b AND Type='Sale' AND Series='S' AND NextNumber<1000000000000
            RETURNING NextNumber-1;
            """, ("$b", scope.BusinessId));
        long number = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Invoice sequence unavailable."));

        Set("""
            INSERT INTO Documents(BusinessId,LocationId,Type,State,Series,Currency,BusinessDate,
                CreatedUtc,ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId,InventoryTracked,PartyId,PartyNameSnapshot,CreditDueDate)
            VALUES($b,$l,'Sale','Draft','S',$currency,$date,$utc,$actor,$total,0,$total,$profile,$tracked,$party,$name,$due)
            RETURNING Id;
            """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$currency", scope.Currency),
            ("$date", date), ("$utc", utc), ("$actor", scope.OwnerId), ("$total", expectedTotal), ("$profile", profile),
            ("$tracked", stock.Count > 0 ? 1 : 0), ("$party", customerId), ("$name", customer),
            ("$due", dueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        long id = Convert.ToInt64(cmd.ExecuteScalar());
        long payable = CashRoundOff.SalePayable(expectedTotal, scope.Currency, roundCash);
        if (roundCash)
        {
            Set("""
                UPDATE Documents SET RoundOffPaise=$round
                WHERE BusinessId=$b AND Id=$id AND State='Draft';
                """, ("$round", payable - expectedTotal), ("$b", scope.BusinessId), ("$id", id));
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Round-off snapshot failed.");
        }
        int lineNo = 0;
        foreach (var line in snapshot)
        {
            var unit = line.Match.Unit;
            long rate = line.Match.QuoteGross(unit.TicksPerUnit)
                ?? throw new InvalidOperationException("Unit price unavailable.");
            if (rate > 100_000_000_000)
                throw new ArgumentException("Selected-unit rate exceeds the document storage limit.");
            bool tracked = stock.TryGetValue(line.Match.ProductId, out var balance);
            long? cost = balance?.AllocateCost(line.BaseTicks);
            Set("""
                INSERT INTO DocumentLines(BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,
                    ProductNameSnapshot,UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,
                    ConversionNumerator,ConversionDenominator,RatePaise,GrossPaise,DiscountPaise,NetPaise,StockApplicable,CostPaise)
                VALUES($b,$doc,$line,$p,$unit,$name,$code,$qty,$base,$n,$d,$rate,$gross,0,$gross,$tracked,$cost)
                RETURNING Id;
                """, ("$b", scope.BusinessId), ("$doc", id), ("$line", ++lineNo),
                ("$p", line.Match.ProductId), ("$unit", unit.Id), ("$name", line.Match.ProductName),
                ("$code", unit.UnitCode), ("$qty", line.QuantityTicks), ("$base", line.BaseTicks),
                ("$n", unit.Numerator), ("$d", unit.Denominator), ("$rate", rate), ("$gross", line.GrossPaise),
                ("$tracked", tracked ? 1 : 0), ("$cost", cost));
            long sourceLineId = Convert.ToInt64(cmd.ExecuteScalar());
            if (balance is not null)
                SaleStockPosting.Deduct(db, tx, scope, balance, sourceLineId, line.BaseTicks, cost, utc);
        }

        void WritePayment(string method, long amount, long? cashTender, long? change)
        {
            if (amount == 0) return;
            Set("""
                INSERT INTO Payments(BusinessId,LocationId,PartyId,Direction,Method,Purpose,AmountPaise,Currency,
                    CreatedUtc,ActorUserId,RequestKey,RequestHash,TenderPaise,ChangePaise)
                VALUES($b,$l,$party,'IN',$method,'Sale',$amount,$currency,$utc,$actor,$key,$hash,$tender,$change)
                RETURNING Id;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$method", method), ("$amount", amount),
                ("$currency", scope.Currency), ("$utc", utc), ("$actor", scope.OwnerId),
                ("$key", requestKey + ":" + method), ("$hash", hash), ("$tender", cashTender), ("$change", change),
                ("$party", customerId));
            long paymentId = Convert.ToInt64(cmd.ExecuteScalar());
            CashRegisterPosting.RecordPayment(db, tx, scope, paymentId);
            Set("""
                INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise)
                VALUES($b,$pay,$doc,$currency,$amount);
                """, ("$b", scope.BusinessId), ("$pay", paymentId), ("$doc", id),
                ("$currency", scope.Currency), ("$amount", amount));
            cmd.ExecuteNonQuery();
        }

        WritePayment("Cash", payment.CashPaise, payment.TenderPaise, payment.ChangePaise);
        WritePayment("UPI", payment.UpiPaise, null, null);
        Set("""
            UPDATE Documents SET State='Posted',Number=$number,PostedUtc=$utc,RequestKey=$key,RequestHash=$hash
            WHERE BusinessId=$b AND Id=$id AND State='Draft';
            """, ("$number", number), ("$utc", utc), ("$key", requestKey), ("$hash", hash),
            ("$b", scope.BusinessId), ("$id", id));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Invoice posting failed.");
        Set("""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$actor,'PostSale','Document',$utc,$summary);
            """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId), ("$utc", utc), ("$summary", "Sale #" + id));
        cmd.ExecuteNonQuery();
        return new(id, "S", number, payable);
    }
}
