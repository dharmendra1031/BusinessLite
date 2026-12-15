using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Parties;

internal sealed record KhataDebt(long Id, string Date, string? DueDate, string Memo, long AmountPaise, long ReceivedPaise)
{
    internal long Outstanding => AmountPaise - ReceivedPaise;
}

internal static class KhataService
{
    internal static IReadOnlyList<KhataDebt> Read(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long party, bool allLocations = false)
    {
        var result = new List<KhataDebt>();
        VisitDebts(db, tx, scope, party, (_, debt) => result.Add(debt), allLocations);
        return result.AsReadOnly();
    }

    internal static void VisitDebts(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long? party, Action<long, KhataDebt> visit, bool allLocations = false)
    {
        string partyFilter = party.HasValue ? "d.PartyId=$p" : "1=1";
        string locationFilter = allLocations ? "1=1" : "d.LocationId=$l";
        // Individual statements are chronological; bulk totals do not need sorting.
        string ordering = party.HasValue ? "ORDER BY d.BusinessDate,d.Id" : "";
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT d.Id,d.BusinessDate,d.DueDate,d.Memo,d.AmountPaise,COALESCE(SUM(p.AmountPaise),0),d.Currency,
                MAX(CASE WHEN k.Id IS NOT NULL AND (p.Id IS NULL OR p.Direction<>'IN' OR p.Purpose<>'Collection'
                    OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId OR p.Currency<>d.Currency
                    OR p.RequestKey<>k.RequestKey||':khata' OR p.RequestHash<>k.RequestHash
                    OR EXISTS(SELECT 1 FROM PaymentAllocations a WHERE a.BusinessId=p.BusinessId AND a.PaymentId=p.Id))
                    THEN 1 ELSE 0 END),d.PartyId
            FROM KhataEntries d LEFT JOIN KhataEntries k ON k.BusinessId=d.BusinessId AND k.DebtId=d.Id
            LEFT JOIN Payments p ON p.BusinessId=k.BusinessId AND p.Id=k.PaymentId
            WHERE d.BusinessId=$b AND {partyFilter} AND d.DebtId IS NULL AND {locationFilter}
            GROUP BY d.Id {ordering};
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        if (!allLocations) cmd.Parameters.AddWithValue("$l", scope.LocationId);
        if (party.HasValue) cmd.Parameters.AddWithValue("$p", party.Value);
        using var row = cmd.ExecuteReader();
        while (row.Read())
        {
            var debt = new KhataDebt(row.GetInt64(0), row.GetString(1), row.IsDBNull(2) ? null : row.GetString(2),
                row.GetString(3), row.GetInt64(4), row.GetInt64(5));
            if (row.GetString(6) != scope.Currency || row.GetInt64(7) != 0 || debt.Outstanding < 0)
                throw new InvalidOperationException("Khata history requires reconciliation.");
            visit(row.GetInt64(8), debt);
        }
    }

    // Recording an already incurred debt does not move cash or stock. A new POS
    // credit extension still checks the combined business-wide exposure.
    internal static long Post(string path, OwnerBusinessPreview identity, long party, string key,
        long amount, string memo, DateOnly? due = null, long? debtId = null, long? expectedOutstanding = null,
        string? method = null, bool upiConfirmed = false)
    {
        memo = memo.Trim();
        if (!Guid.TryParseExact(key, "N", out _) || party <= 0 || amount is <= 0 or > QuantityConversion.MaximumLinePaise
            || memo.Length is < 1 or > 200 || (debtId.HasValue && (debtId <= 0 || expectedOutstanding is null ||
                expectedOutstanding < amount || expectedOutstanding > QuantityConversion.MaximumLinePaise ||
                due.HasValue || method is not ("Cash" or "UPI") || upiConfirmed != (method == "UPI")))
            || (!debtId.HasValue && (method is not null || expectedOutstanding is not null || upiConfirmed)))
            throw new ArgumentException("Enter valid khata details.");
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            identity.BusinessId,
            identity.LocationId,
            identity.OwnerId,
            party,
            amount,
            memo,
            due,
            debtId,
            expectedOutstanding,
            method,
            upiConfirmed
        })));
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        var scope = OwnerScopeRepository.ReadScopes(db, tx, identity.OwnerId, identity.BusinessId,
            identity.LocationId, identity.InstallationId, identity.SecurityRevision).SingleOrDefault()
            ?? throw new UnauthorizedAccessException("Khata access denied.");
        if (!scope.InstallationSetupComplete || !scope.BusinessSetupComplete || scope.SettingsRevision != identity.SettingsRevision ||
            !scope.Modules.HasFlag(ShopModules.CustomerCredit))
            throw new InvalidOperationException("Enable customer credit and complete setup.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        void Set(string sql, params (string Name, object? Value)[] args)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            foreach (var (name, value) in args)
                cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        Set("SELECT Id,RequestHash,LocationId,PartyId,ActorUserId FROM KhataEntries WHERE BusinessId=$b AND RequestKey=$key;",
            ("$b", scope.BusinessId), ("$key", key));
        long? replay = null;
        using (var row = cmd.ExecuteReader())
        {
            if (row.Read())
            {
                if (row.GetString(1) != hash || row.GetInt64(2) != scope.LocationId || row.GetInt64(3) != party ||
                    row.GetInt64(4) != scope.OwnerId)
                    throw new InvalidOperationException("Request key belongs to a different khata entry.");
                replay = row.GetInt64(0);
            }
        }
        if (replay.HasValue) { tx.Commit(); return replay.Value; }
        Set("SELECT EXISTS(SELECT 1 FROM Parties WHERE BusinessId=$b AND Id=$p AND ($settle=1 OR (Active=1 AND Role IN ('Customer','Both'))));",
            ("$b", scope.BusinessId), ("$p", party), ("$settle", debtId.HasValue ? 1 : 0));
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 1)
            throw new ArgumentException("Select an available customer.");
        long? payment = null;
        string zone = BusinessDate.ReadTimeZone(db, tx, scope.BusinessId);
        var now = DateTime.UtcNow;
        string utc = now.ToString("O", CultureInfo.InvariantCulture);
        string date = BusinessDate.FromUtc(now, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (debtId.HasValue)
        {
            var debt = Read(db, tx, scope, party).SingleOrDefault(x => x.Id == debtId.Value)
                ?? throw new InvalidOperationException("Khata debt unavailable.");
            if (debt.Outstanding != expectedOutstanding || amount > debt.Outstanding)
                throw new InvalidOperationException("Outstanding changed or payment exceeds balance.");
            Set("""
                INSERT INTO Payments(BusinessId,LocationId,PartyId,Direction,Method,Purpose,AmountPaise,
                    Currency,CreatedUtc,ActorUserId,RequestKey,RequestHash)
                VALUES($b,$l,$p,'IN',$method,'Collection',$amount,$currency,$utc,$actor,$key,$hash) RETURNING Id;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", party),
                ("$method", method), ("$amount", amount), ("$currency", scope.Currency),
                ("$utc", utc), ("$actor", scope.OwnerId), ("$key", key + ":khata"), ("$hash", hash));
            payment = Convert.ToInt64(cmd.ExecuteScalar());
            CashRegisterPosting.RecordPayment(db, tx, scope, payment.Value);
        }
        Set("""
            INSERT INTO KhataEntries(BusinessId,LocationId,PartyId,DebtId,PaymentId,AmountPaise,Currency,
                BusinessDate,DueDate,Memo,CreatedUtc,ActorUserId,RequestKey,RequestHash)
            VALUES($b,$l,$p,$debt,$payment,$amount,$currency,$date,$due,$memo,$utc,$actor,$key,$hash) RETURNING Id;
            """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", party), ("$debt", debtId),
            ("$payment", payment), ("$amount", debtId.HasValue ? null : (long?)amount), ("$currency", scope.Currency),
            ("$date", date), ("$due", due?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("$memo", memo), ("$utc", utc), ("$actor", scope.OwnerId), ("$key", key), ("$hash", hash));
        long id = Convert.ToInt64(cmd.ExecuteScalar());
        Set("""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$actor,$action,$target,$utc,$summary);
            """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId),
            ("$action", debtId.HasValue ? "CollectKhata" : "RecordKhata"), ("$target", "Khata:" + id),
            ("$utc", utc), ("$summary", memo));
        cmd.ExecuteNonQuery();
        tx.Commit();
        return id;
    }
}
