using System.Globalization;
using BusinessLite.Core.Database;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record CashRegisterState(long Id, bool IsOpen, long Opening, long CashIn, long CashOut, long? Counted)
{
    public long Expected => checked(Opening + CashIn - CashOut);
    public long? Difference => Counted.HasValue ? Counted.Value - Expected : null;
}

// One physical MAIN drawer per business/location. Call inside the payment writer's
// existing immediate transaction, so the payment and cash movement commit together.
internal static class CashRegisterPosting
{
    internal const long Maximum = 1_000_000_000_000;
    internal static CashRegisterState? Read(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope, bool openOnly = false)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT s.Id,s.State,s.OpeningPaise,
                COALESCE(SUM(CASE WHEN m.DeltaPaise>0 THEN m.DeltaPaise ELSE 0 END),0),
                COALESCE(SUM(CASE WHEN m.DeltaPaise<0 THEN -m.DeltaPaise ELSE 0 END),0),
                s.PhysicalPaise,s.ExpectedPaise
            FROM CashRegisterSessions s LEFT JOIN CashRegisterMovements m
                ON m.BusinessId=s.BusinessId AND m.LocationId=s.LocationId AND m.SessionId=s.Id
            WHERE s.BusinessId=$b AND s.LocationId=$l AND s.RegisterCode='MAIN'
                AND ($open=0 OR s.State='Open')
            GROUP BY s.Id ORDER BY (s.State='Open') DESC,s.Id DESC LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$open", openOnly ? 1 : 0);
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return null;
        var state = new CashRegisterState(row.GetInt64(0), row.GetString(1) == "Open", row.GetInt64(2),
            row.GetInt64(3), row.GetInt64(4), row.IsDBNull(5) ? null : row.GetInt64(5));
        if (state.Expected is < 0 or > Maximum || (!state.IsOpen && state.Expected != row.GetInt64(6)))
            throw new InvalidOperationException("Cash register requires reconciliation.");
        return state;
    }

    internal static void RecordPayment(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope, long paymentId)
    {
        if (!scope.Modules.HasFlag(ShopModules.CashRegister)) return;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Method,Direction,AmountPaise,CreatedUtc,ActorUserId,Currency
            FROM Payments WHERE BusinessId=$b AND LocationId=$l AND Id=$pay;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$pay", paymentId);
        long delta;
        string utc;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read() || row.GetInt64(4) != scope.OwnerId || row.GetString(5) != scope.Currency)
                throw new InvalidOperationException("Cash payment scope mismatch.");
            if (row.GetString(0) != "Cash") return;
            delta = row.GetString(1) == "IN" ? row.GetInt64(2) : -row.GetInt64(2);
            utc = row.GetString(3);
        }
        var state = Read(db, tx, scope, openOnly: true)
            ?? throw new InvalidOperationException("Open the cash register before accepting or paying cash.");
        if (checked(state.Expected + delta) is < 0 or > Maximum)
            throw new InvalidOperationException("Insufficient drawer cash or cash limit exceeded.");
        cmd.CommandText = """
            INSERT INTO CashRegisterMovements(BusinessId,LocationId,SessionId,PaymentId,DeltaPaise,Kind,CreatedUtc,ActorUserId,RequestKey)
            VALUES($b,$l,$session,$pay,$delta,'Payment',$utc,$actor,$key);
            """;
        cmd.Parameters.AddWithValue("$session", state.Id);
        cmd.Parameters.AddWithValue("$delta", delta);
        cmd.Parameters.AddWithValue("$utc", utc);
        cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
        cmd.Parameters.AddWithValue("$key", "payment:" + paymentId.ToString(CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}

public sealed partial class OwnerPreviewSession
{
    internal CashRegisterState? ReadCashRegister(OwnerBusinessPreview expected) => CashOperation(expected, false,
        (db, tx, scope) => CashRegisterPosting.Read(db, tx, scope));

    internal CashRegisterState OpenCashRegister(OwnerBusinessPreview expected, long opening)
        => CashOperation(expected, true, (db, tx, scope) =>
        {
            if (opening is < 0 or > CashRegisterPosting.Maximum) throw new ArgumentException("Invalid opening cash.");
            if (CashRegisterPosting.Read(db, tx, scope, true) is not null)
                throw new InvalidOperationException("Cash register is already open.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO CashRegisterSessions(BusinessId,LocationId,RegisterCode,State,OpenedUtc,OpenedBy,OpeningPaise)
                VALUES($b,$l,'MAIN','Open',$utc,$actor,$opening);
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
            cmd.Parameters.AddWithValue("$opening", opening);
            cmd.ExecuteNonQuery();
            return CashRegisterPosting.Read(db, tx, scope, true)!;
        });

    internal CashRegisterState CloseCashRegister(OwnerBusinessPreview expected, long id, long expectedCash, long counted)
        => CashOperation(expected, true, (db, tx, scope) =>
        {
            if (counted is < 0 or > CashRegisterPosting.Maximum) throw new ArgumentException("Invalid counted cash.");
            var state = CashRegisterPosting.Read(db, tx, scope, true);
            if (state is null || state.Id != id || state.Expected != expectedCash)
                throw new InvalidOperationException("Cash register changed. Refresh and count again.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE CashRegisterSessions SET State='Closed',ClosedUtc=$utc,ClosedBy=$actor,ExpectedPaise=$expected,PhysicalPaise=$counted
                WHERE BusinessId=$b AND LocationId=$l AND Id=$id AND State='Open';
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
            cmd.Parameters.AddWithValue("$expected", expectedCash);
            cmd.Parameters.AddWithValue("$counted", counted);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Cash register changed.");
            return state with { IsOpen = false, Counted = counted };
        });

    internal CashRegisterState MoveCash(OwnerBusinessPreview expected, long id, long expectedCash,
        string key, long amount, bool cashIn, string reason)
        => CashOperation(expected, true, (db, tx, scope) =>
        {
            reason = reason.Trim();
            if (!Guid.TryParseExact(key, "N", out _) || amount is <= 0 or > CashRegisterPosting.Maximum ||
                reason.Length is < 1 or > 200)
                throw new ArgumentException("Enter a positive cash amount and a reason (maximum 200 characters).");
            long delta = cashIn ? amount : -amount;
            string requestKey = "manual:" + key;
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$key", requestKey);
            cmd.CommandText = """
                SELECT LocationId,SessionId,DeltaPaise,Kind,Reason,ActorUserId
                FROM CashRegisterMovements WHERE BusinessId=$b AND RequestKey=$key;
                """;
            bool replay;
            using (var row = cmd.ExecuteReader())
            {
                replay = row.Read();
                if (replay && (row.GetInt64(0) != scope.LocationId || row.GetInt64(1) != id ||
                    row.GetInt64(2) != delta || row.GetString(3) != (cashIn ? "CashIn" : "CashOut") ||
                    row.GetString(4) != reason || row.GetInt64(5) != scope.OwnerId))
                    throw new InvalidOperationException("Request belongs to another cash movement.");
            }
            var state = CashRegisterPosting.Read(db, tx, scope, true);
            if (state is null || state.Id != id)
                throw new InvalidOperationException("Register session changed. Refresh before moving cash.");
            if (replay) return state;
            if (state.Expected != expectedCash)
                throw new InvalidOperationException("Cash balance changed. Refresh before moving cash.");
            if (checked(state.Expected + delta) is < 0 or > CashRegisterPosting.Maximum)
                throw new InvalidOperationException("Insufficient drawer cash or cash limit exceeded.");
            cmd.CommandText = """
                INSERT INTO CashRegisterMovements(BusinessId,LocationId,SessionId,DeltaPaise,Kind,Reason,CreatedUtc,ActorUserId,RequestKey)
                VALUES($b,$l,$id,$delta,$kind,$reason,$utc,$actor,$key);
                """;
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$delta", delta);
            cmd.Parameters.AddWithValue("$kind", cashIn ? "CashIn" : "CashOut");
            cmd.Parameters.AddWithValue("$reason", reason);
            cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
            cmd.ExecuteNonQuery();
            return CashRegisterPosting.Read(db, tx, scope, true)!;
        });

    private T CashOperation<T>(OwnerBusinessPreview expected, bool write,
        Func<SqliteConnection, SqliteTransaction, OwnerBusinessPreview, T> action)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.CashRegister);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: !write);
            var current = OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
                installationId, securityRevision).SingleOrDefault() ?? throw new UnauthorizedAccessException("Cash register access denied.");
            if (!current.InstallationSetupComplete || !current.BusinessSetupComplete ||
                !current.Modules.HasFlag(ShopModules.CashRegister) || current.SettingsRevision != scope.SettingsRevision)
                throw new InvalidOperationException("Cash register settings changed.");
            var result = action(db, tx, current);
            tx.Commit();
            return result;
        }
    }
}
