using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

internal sealed record RestoreSequenceChange(long BusinessId, string Type, string Series, long BackupNext, long PreparedNext);

internal sealed record RestorePreparationInfo(long CurrentPostedDocuments, long CurrentPayments,
    IReadOnlyList<RestoreSequenceChange> SequenceChanges, BackupInfo? Backup = null);

// Internal dry-run on a private decrypted candidate. Never opens live DB for writing.
// A later offline restore must repeat all checks under installation maintenance
// exclusivity, then retain the original before any replacement.
internal static class RestorePreparation
{
    private static readonly string[] SecurityQueries =
    [
        "SELECT * FROM InstallationSettings ORDER BY Id;",
        "SELECT * FROM Users ORDER BY Id;",
        "SELECT * FROM Businesses ORDER BY Id;",
        "SELECT * FROM Locations ORDER BY Id;",
        "SELECT * FROM BusinessUsers ORDER BY BusinessId,UserId;",
        "SELECT * FROM UserLocations ORDER BY BusinessId,UserId,LocationId;"
    ];

    internal static RestorePreparationInfo Prepare(string livePath, string candidatePath)
    {
        if (string.Equals(Path.GetFullPath(livePath), Path.GetFullPath(candidatePath), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Restore candidate must be separate from live database.");
        using var live = LocalDatabase.Open(livePath);
        using var current = live.BeginTransaction(deferred: true);
        using var candidate = LocalDatabase.Open(candidatePath);
        using var staged = candidate.BeginTransaction(deferred: false);
        // An authenticated V9 backup is upgraded only in private staging if the
        // current installation already uses V10. No live downgrade or backfill.
        if (DocumentPayable.HasRoundOff(live, current) && !DocumentPayable.HasRoundOff(candidate, staged))
            RoundOffSchemaMigration.Apply(candidate, staged);
        if (MasterImageSchemaMigration.IsAvailable(live, current) && !MasterImageSchemaMigration.IsAvailable(candidate, staged))
            MasterImageSchemaMigration.Apply(candidate, staged);

        // Conservative first release: never resurrect old users, grants, credentials,
        // lockout state, or business/location configuration. Changed identities require
        // a separately reviewed recovery workflow rather than silently merging them.
        foreach (string query in SecurityQueries)
            RequireSameRows(live, current, candidate, staged, query);

        var liveSequences = ReadSequences(live, current);
        var backupSequences = ReadSequences(candidate, staged);
        if (!liveSequences.Keys.ToHashSet().SetEquals(backupSequences.Keys))
            throw new InvalidOperationException("Invoice series changed. Manual recovery review required.");
        var changes = new List<RestoreSequenceChange>();
        using var update = candidate.CreateCommand();
        update.Transaction = staged;
        update.CommandText = """
            UPDATE NumberSequences SET NextNumber=$next
            WHERE BusinessId=$business AND Type=$type AND Series=$series;
            """;
        update.Parameters.Add("$next", SqliteType.Integer);
        update.Parameters.Add("$business", SqliteType.Integer);
        update.Parameters.Add("$type", SqliteType.Text);
        update.Parameters.Add("$series", SqliteType.Text);
        foreach (var (key, backup) in backupSequences)
        {
            var existing = liveSequences[key];
            long next = Math.Max(Math.Max(existing.Next, backup.Next),
                checked(Math.Max(existing.HighestPosted, backup.HighestPosted) + 1));
            if (next >= 1_000_000_000_000L)
                throw new InvalidOperationException("Invoice sequence exhausted. Manual recovery review required.");
            if (next == backup.Next) continue;
            update.Parameters["$next"].Value = next;
            update.Parameters["$business"].Value = key.Business;
            update.Parameters["$type"].Value = key.Type;
            update.Parameters["$series"].Value = key.Series;
            if (update.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Restore sequence preparation failed.");
            changes.Add(new(key.Business, key.Type, key.Series, backup.Next, next));
        }
        using var count = live.CreateCommand();
        count.Transaction = current;
        count.CommandText = "SELECT (SELECT COUNT(*) FROM Documents WHERE State='Posted'),(SELECT COUNT(*) FROM Payments);";
        long documents, payments;
        using (var reader = count.ExecuteReader())
        {
            if (!reader.Read()) throw new InvalidOperationException("Current database unavailable.");
            documents = reader.GetInt64(0);
            payments = reader.GetInt64(1);
        }
        staged.Commit();
        current.Commit();
        return new(documents, payments, changes.AsReadOnly());
    }

    private static void RequireSameRows(SqliteConnection live, SqliteTransaction current,
        SqliteConnection candidate, SqliteTransaction staged, string query)
    {
        using var a = live.CreateCommand();
        using var b = candidate.CreateCommand();
        a.Transaction = current;
        b.Transaction = staged;
        a.CommandText = b.CommandText = query;
        using var left = a.ExecuteReader();
        using var right = b.ExecuteReader();
        while (left.Read())
        {
            if (!right.Read()) throw SecurityMismatch();
            for (int i = 0; i < left.FieldCount; i++)
                if (!Equals(left.GetValue(i), right.GetValue(i))) throw SecurityMismatch();
        }
        if (right.Read()) throw SecurityMismatch();
    }

    private static InvalidOperationException SecurityMismatch() =>
        new("Backup security or business configuration differs from current installation. Manual recovery review required.");

    private static Dictionary<(long Business, string Type, string Series), (long Next, long HighestPosted)>
        ReadSequences(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            WITH posted AS (
                SELECT BusinessId,Type,Series,MAX(Number) AS Highest
                FROM Documents WHERE State='Posted' GROUP BY BusinessId,Type,Series
            )
            SELECT s.BusinessId,s.Type,s.Series,s.NextNumber,COALESCE(p.Highest,0)
            FROM NumberSequences s LEFT JOIN posted p
                ON p.BusinessId=s.BusinessId AND p.Type=s.Type AND p.Series=s.Series
            UNION ALL
            SELECT p.BusinessId,p.Type,p.Series,0,p.Highest FROM posted p
            WHERE NOT EXISTS(SELECT 1 FROM NumberSequences s
                WHERE s.BusinessId=p.BusinessId AND s.Type=p.Type AND s.Series=p.Series);
            """;
        var result = new Dictionary<(long, string, string), (long, long)>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long next = reader.GetInt64(3);
            if (next <= 0) throw new InvalidOperationException("Posted document series has no sequence.");
            result.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)), (next, reader.GetInt64(4)));
        }
        return result;
    }
}
